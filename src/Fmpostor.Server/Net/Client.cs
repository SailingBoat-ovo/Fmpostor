using System;
using System.Linq;
using System.Threading.Tasks;
using Fmpostor.Api;
using Fmpostor.Api.Config;
using Fmpostor.Api.Games;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Innersloth.GameOptions;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Custom;
using Fmpostor.Api.Net.Messages;
using Fmpostor.Api.Net.Messages.C2S;
using Fmpostor.Api.Net.Messages.S2C;
using Impostor.Hazel;
using Fmpostor.Server.Net.Manager;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fmpostor.Server.Net
{
    internal class Client : ClientBase
    {
        private readonly ILogger<Client> _logger;
        private readonly AntiCheatConfig _antiCheatConfig;
        private readonly ClientManager _clientManager;
        private readonly GameManager _gameManager;
        private readonly ICustomMessageManager<ICustomRootMessage> _customMessageManager;

        public Client(ILogger<Client> logger, IOptions<AntiCheatConfig> antiCheatOptions, ClientManager clientManager, GameManager gameManager, ICustomMessageManager<ICustomRootMessage> customMessageManager, string name, GameVersion gameVersion, Language language, QuickChatModes chatMode, PlatformSpecificData platformSpecificData, IHazelConnection connection)
            : base(name, gameVersion, language, chatMode, platformSpecificData, connection)
        {
            _logger = logger;
            _antiCheatConfig = antiCheatOptions.Value;
            _clientManager = clientManager;
            _gameManager = gameManager;
            _customMessageManager = customMessageManager;
        }

        public override async ValueTask<bool> ReportCheatAsync(CheatContext context, CheatCategory category, string message)
        {
            if (!_antiCheatConfig.Enabled)
            {
                return false;
            }

            // Rooms hosted with a registered mod GUID are exempt from anti-cheat: every client runs the same mod.
            if (Player?.Game.ModGuid != null)
            {
                return false;
            }

            if (Player != null && Player.IsHost)
            {
                var isHostCheatingAllowed = _antiCheatConfig.AllowCheatingHosts switch {
                    CheatingHostMode.Always => true,
                    CheatingHostMode.IfRequested => GameVersion.HasDisableServerAuthorityFlag,
                    CheatingHostMode.Never => false,
                    _ => false,
                };

                if (isHostCheatingAllowed)
                {
                    return false;
                }
            }

            bool LogUnknownCategory(CheatCategory category)
            {
                _logger.LogWarning("Unknown cheat category {Category} was used when reporting", category);
                return true;
            }

            var isCategoryEnabled = category switch
            {
                CheatCategory.ProtocolExtension => _antiCheatConfig.ForbidProtocolExtensions,
                CheatCategory.GameFlow => _antiCheatConfig.EnableGameFlowChecks,
                CheatCategory.InvalidObject => _antiCheatConfig.EnableInvalidObjectChecks,
                CheatCategory.MustBeHost => _antiCheatConfig.EnableMustBeHostChecks,
                CheatCategory.ColorLimits => _antiCheatConfig.EnableColorLimitChecks,
                CheatCategory.NameLimits => _antiCheatConfig.EnableNameLimitChecks,
                CheatCategory.ItemLimits => _antiCheatConfig.EnableItemLimitChecks,
                CheatCategory.Identifiers => _antiCheatConfig.EnableIdentifierChecks,
                CheatCategory.Ownership => _antiCheatConfig.EnableOwnershipChecks,
                CheatCategory.Role => _antiCheatConfig.EnableRoleChecks,
                CheatCategory.Target => _antiCheatConfig.EnableTargetChecks,
                CheatCategory.HostOnlyExtension => _antiCheatConfig.AllowHostOnlyExtensions switch {
                    CheatingHostMode.Always => false,
                    CheatingHostMode.IfRequested => !GameVersion.HasDisableServerAuthorityFlag,
                    CheatingHostMode.Never => true,
                    _ => true,
                },
                CheatCategory.PacketSize => _antiCheatConfig.EnablePacketSizeChecks,
                CheatCategory.Other => true,
                _ => LogUnknownCategory(category),
            };

            if (!isCategoryEnabled)
            {
                return false;
            }

            var supportCode = Random.Shared.Next(0, 999_999).ToString("000-000");

            _logger.LogWarning("Client {Name} ({Id}) was caught cheating: [{SupportCode}] [{Context}-{Category}] {Message}", Name, Id, supportCode, context.Name, category, message);

            if (Player is { } player)
            {
                if (_antiCheatConfig.BanIpFromGame)
                {
                    player.Game.BanIp(Connection.EndPoint.Address);
                }

                await player.Game.HandleRemovePlayer(Id, DisconnectReason.Hacking, serverInitiated: true);
            }

            var disconnectMessage =
                $"""
                 You have been caught cheating and were {(_antiCheatConfig.BanIpFromGame ? "banned" : "kicked")} from the lobby.
                 For questions, contact your server admin and share the following code: {supportCode}.
                 """;

            await DisconnectAsync(DisconnectReason.Custom, disconnectMessage);

            return true;
        }

        public override async ValueTask HandleMessageAsync(IMessageReader reader, MessageType messageType)
        {
            var flag = reader.Tag;

            _logger.LogTrace("[{0}] Server got {1}.", Id, MessageFlags.FlagToString(flag));

            switch (flag)
            {
                case MessageFlags.HostGame:
                case MessageFlags.HostModdedGame:
                {
                    // Read game settings. Mods that register a mod GUID host with HostModdedGame,
                    // which carries the same body plus the 16-byte GUID; without a reply the client
                    // gives up after a while with "failed to create game session".
                    IGameOptions gameOptions;
                    GameFilterOptions gameFilterOptions;
                    Guid? modGuid = null;

                    if (flag == MessageFlags.HostModdedGame)
                    {
                        Message00HostGameC2S.DeserializeModded(reader, out gameOptions, out _, out gameFilterOptions, out var registeredGuid);
                        modGuid = registeredGuid;
                    }
                    else
                    {
                        Message00HostGameC2S.Deserialize(reader, out gameOptions, out _, out gameFilterOptions);
                    }

                    // Create game.
                    var game = await _gameManager.CreateAsync(this, gameOptions, gameFilterOptions, modGuid);

                    if (game == null)
                    {
                        await DisconnectAsync(DisconnectReason.GameNotFound);
                        return;
                    }

                    if (modGuid != null)
                    {
                        _logger.LogInformation("[开房] {Name} ({Id}) 创建了模组房间 {Code}，模组 GUID {ModGuid}", Name, Id, game.Code, modGuid);
                    }

                    // Code in the packet below will be used in JoinGame.
                    using (var writer = MessageWriter.Get(MessageType.Reliable))
                    {
                        Message00HostGameS2C.Serialize(writer, game.Code);
                        await Connection.SendAsync(writer);
                    }

                    break;
                }

                case MessageFlags.JoinGame:
                {
                    Message01JoinGameC2S.Deserialize(reader, out var gameCode, out var productUserId, out var friendCode);

                    // Values the client claims here only fill gaps: the identity from the login
                    // (token exchange) is authoritative and must not be replaced or blanked.
                    productUserId = WebAdmin.PlayerIdentityService.SanitizeId(productUserId);
                    if (!string.IsNullOrEmpty(productUserId) && string.IsNullOrWhiteSpace(ProductUserId))
                    {
                        ProductUserId = productUserId;
                        Items["ProductUserId"] = productUserId;
                    }

                    friendCode = WebAdmin.PlayerIdentityService.SanitizeId(friendCode);
                    if (!string.IsNullOrEmpty(friendCode) && !FriendCodeFilter.IsPlaceholder(friendCode)
                        && (string.IsNullOrWhiteSpace(FriendCode) || FriendCodeFilter.IsPlaceholder(FriendCode)))
                    {
                        FriendCode = friendCode;
                        Items["FriendCode"] = friendCode;
                    }

                    var game = _gameManager.Find(gameCode);
                    if (game == null)
                    {
                        await DisconnectAsync(DisconnectReason.GameNotFound);
                        return;
                    }

                    var result = await game.AddClientAsync(this);

                    switch (result.Error)
                    {
                        case GameJoinError.None:
                            break;
                        case GameJoinError.InvalidClient:
                            await DisconnectAsync(DisconnectReason.Custom, "Client is in an invalid state.");
                            break;
                        case GameJoinError.Banned:
                            await DisconnectAsync(DisconnectReason.Banned);
                            break;
                        case GameJoinError.GameFull:
                            await DisconnectAsync(DisconnectReason.GameFull);
                            break;
                        case GameJoinError.InvalidLimbo:
                            await DisconnectAsync(DisconnectReason.Custom, "Invalid limbo state while joining.");
                            break;
                        case GameJoinError.GameStarted:
                            await DisconnectAsync(DisconnectReason.GameStarted);
                            break;
                        case GameJoinError.GameDestroyed:
                            await DisconnectAsync(DisconnectReason.Custom, DisconnectMessages.Destroyed);
                            break;
                        case GameJoinError.ClientOutdated:
                            await DisconnectAsync(DisconnectReason.Custom, DisconnectMessages.ClientOutdated);
                            break;
                        case GameJoinError.ClientTooNew:
                            await DisconnectAsync(DisconnectReason.Custom, DisconnectMessages.ClientTooNew);
                            break;
                        case GameJoinError.Custom:
                            await DisconnectAsync(DisconnectReason.Custom, result.Message);
                            break;
                        default:
                            await DisconnectAsync(DisconnectReason.Custom, "Unknown error.");
                            break;
                    }

                    break;
                }

                case MessageFlags.StartGame:
                {
                    if (!IsPacketAllowed(reader, true, flag))
                    {
                        return;
                    }

                    await Player!.Game.HandleStartGame(reader);
                    break;
                }

                // No idea how this flag is triggered.
                case MessageFlags.RemoveGame:
                    break;

                case MessageFlags.RemovePlayer:
                {
                    if (!IsPacketAllowed(reader, true, flag))
                    {
                        return;
                    }

                    Message04RemovePlayerC2S.Deserialize(
                        reader,
                        out var playerId,
                        out var reason);

                    // 房主要求移除某个玩家: 这是有意的移除, 不是掉线, 不保留重连位置。
                    await Player!.Game.HandleRemovePlayer(playerId, (DisconnectReason)reason, serverInitiated: true);
                    break;
                }

                case MessageFlags.GameData:
                case MessageFlags.GameDataTo:
                {
                    if (!IsPacketAllowed(reader, false, flag))
                    {
                        return;
                    }

                    var toPlayer = flag == MessageFlags.GameDataTo;

                    var position = reader.Position;
                    var verified = await Player!.Game.HandleGameDataAsync(reader, Player, toPlayer);
                    reader.Seek(position);

                    if (verified && Player != null)
                    {
                        // Broadcast packet to all other players.
                        using (var writer = MessageWriter.Get(messageType))
                        {
                            if (toPlayer)
                            {
                                var target = reader.ReadPackedInt32();
                                reader.CopyTo(writer);
                                await Player.Game.SendToAsync(writer, target);
                            }
                            else
                            {
                                reader.CopyTo(writer);
                                await Player.Game.SendToAllExceptAsync(writer, Id);
                            }
                        }
                    }

                    break;
                }

                case MessageFlags.PackedGameDataTo:
                {
                    if (Player == null)
                    {
                        return;
                    }

                    var game = Player.Game;

                    // PackedGameDataTo encodes GameId as a packed int32 (unlike GameData/GameDataTo's fixed int32).
                    // Accept packed GameId first and fall back safely to fixed int32 for older senders.
                    if (!TryConsumePackedOrFixedGameCode(reader, game.Code.Value))
                    {
                        _logger.LogWarning("PackedGameDataTo contained wrong game code.");
                        return;
                    }

                    // We're limiting this to hosts right now. If you have a use case for this for
                    // players to use this feature, we're open to changing this.
                    if (game.HostId != Id)
                    {
                        _logger.LogWarning(
                            "[{0}] Client sent packet {1} only allowed by the host ({2}).",
                            Id,
                            MessageFlags.FlagToString(flag),
                            game.HostId);
                        return;
                    }

                    if (await ReportCheatAsync(
                        new CheatContext(MessageFlags.FlagToString(flag)),
                        CheatCategory.HostOnlyExtension,
                        "Client sent a PackedGameDataTo message"))
                    {
                        return;
                    }

                    while (reader.Position < reader.Length)
                    {
                        using var packed = reader.ReadMessage();

                        if (packed.Tag != MessageFlags.GameDataTo)
                        {
                            _logger.LogWarning("PackedGameDataTo contained non-GameDataTo flag {0}.", packed.Tag);
                            return;
                        }

                        if (packed.Length - packed.Position < sizeof(int) || packed.ReadInt32() != game.Code.Value)
                        {
                            _logger.LogWarning("PackedGameDataTo contained GameDataTo for the wrong game.");
                            return;
                        }

                        var position = packed.Position;
                        var verified = await game.HandleGameDataAsync(packed, Player, true);
                        packed.Seek(position);

                        if (Player == null)
                        {
                            return;
                        }

                        if (!verified)
                        {
                            continue;
                        }

                        using var writer = MessageWriter.Get(messageType);
                        var target = packed.ReadPackedInt32();
                        packed.CopyTo(writer);
                        await game.SendToAsync(writer, target);
                    }

                    break;
                }

                case MessageFlags.EndGame:
                {
                    if (!IsPacketAllowed(reader, true, flag))
                    {
                        return;
                    }

                    Message08EndGameC2S.Deserialize(
                        reader,
                        out var gameOverReason);

                    await Player!.Game.HandleEndGame(reader, gameOverReason);
                    break;
                }

                case MessageFlags.AlterGame:
                {
                    if (!IsPacketAllowed(reader, true, flag))
                    {
                        return;
                    }

                    Message10AlterGameC2S.Deserialize(
                        reader,
                        out var gameTag,
                        out var value);

                    if (gameTag != AlterGameTags.ChangePrivacy)
                    {
                        return;
                    }

                    await Player!.Game.HandleAlterGame(reader, Player, value);
                    break;
                }

                case MessageFlags.KickPlayer:
                {
                    if (!IsPacketAllowed(reader, true, flag))
                    {
                        return;
                    }

                    Message11KickPlayerC2S.Deserialize(
                        reader,
                        out var playerId,
                        out var isBan);

                    await Player!.Game.HandleKickPlayer(playerId, isBan);
                    break;
                }

                case MessageFlags.ReportPlayer:
                {
                    // 游戏自带的举报菜单(聊天框旁的按钮)。只要人在房间里就可以举报, 不限房主。
                    if (!IsPacketAllowed(reader, false, flag))
                    {
                        return;
                    }

                    Message17ReportPlayerC2S.Deserialize(reader, out var targetClientId, out var reason);
                    await Player!.Game.HandleReportPlayerAsync(Player, targetClientId, reason);
                    break;
                }

                case MessageFlags.GetGameListV2:
                {
                    await DisconnectAsync(DisconnectReason.Custom, DisconnectMessages.UdpMatchmakingUnsupported);
                    return;
                }

                case MessageFlags.SetActivePodType:
                {
                    Message21SetActivePodType.Deserialize(reader, out _);
                    break;
                }

                case MessageFlags.QueryPlatformIds:
                {
                    Message22QueryPlatformIdsC2S.Deserialize(reader, out var gameCode);
                    await OnQueryPlatformIds(gameCode);
                    break;
                }

                default:
                    if (_customMessageManager.TryGet(flag, out var customRootMessage))
                    {
                        await customRootMessage.HandleMessageAsync(this, reader, messageType);
                        break;
                    }

                    _logger.LogWarning("Server received unknown flag {0}.", flag);
                    break;
            }

#if DEBUG
            if (flag != MessageFlags.GameData &&
                flag != MessageFlags.GameDataTo &&
                flag != MessageFlags.PackedGameDataTo &&
                flag != MessageFlags.EndGame &&
                reader.Position < reader.Length)
            {
                _logger.LogWarning(
                    "Server did not consume all bytes from {0} ({1} < {2}).",
                    flag,
                    reader.Position,
                    reader.Length);
            }
#endif
        }

        public override async ValueTask HandleDisconnectAsync(string reason)
        {
            // 断开分三类, 只有第三类才是"掉线", 才会保留重连位置:
            //   1. 客户端发来断开请求(点了"离开游戏"等)      → 主动退出
            //   2. 服务器自己断开的(踢出、封禁、反作弊、带原因的面板踢出) → 被服务器断开
            //   3. 其余: Hazel 超时(ping 没回应 / 可靠包没 ack)、套接字错误 → 网络掉线
            var isRemote = reason == "The remote sent a disconnect request";
            var hazel = Connection as Fmpostor.Server.Net.Hazel.HazelConnection;
            var serverInitiated = !isRemote && hazel?.ServerInitiatedDisconnect == true;

            try
            {
                if (Player != null)
                {
                    // The client never sends over the real disconnect reason so we always assume ExitGame
                    await Player.Game.HandleRemovePlayer(
                        Id,
                        isRemote ? DisconnectReason.ExitGame : DisconnectReason.Error,
                        voluntaryLeave: isRemote,
                        serverInitiated: serverInitiated);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Exception caught in client disconnection.");
            }

            _logger.LogInformation("Client {0} disconnecting, reason: {1}", Id, reason);
            _clientManager.Remove(this);
            await _gameManager.OnClientDisconnectAsync(this);
        }

        private bool IsPacketAllowed(IMessageReader message, bool hostOnly, byte flag)
        {
            if (Player == null)
            {
                return false;
            }

            var game = Player.Game;

            // GameCode must match code of the current game assigned to the player.
            // Compare raw Int32 values instead of converting via GameCode, which can
            // throw IndexOutOfRangeException on malformed bytes inside IntToGameNameV2.
            if (message.Length - message.Position < sizeof(int) || message.ReadInt32() != game.Code.Value)
            {
                return false;
            }

            // Some packets should only be sent by the host of the game.
            if (hostOnly)
            {
                if (game.HostId == Id)
                {
                    return true;
                }

                _logger.LogWarning(
                    "[{0}] Client sent packet {1} only allowed by the host ({2}).",
                    Id,
                    MessageFlags.FlagToString(flag),
                    game.HostId);
                return false;
            }

            return true;
        }

        internal static bool TryConsumePackedOrFixedGameCode(IMessageReader reader, int expectedGameCode)
        {
            var startPosition = reader.Position;

            if (TryReadPackedInt32(reader, out var packedCode) && packedCode == expectedGameCode)
            {
                return true;
            }

            reader.Seek(startPosition);

            if (reader.Length - reader.Position >= sizeof(int) && reader.ReadInt32() == expectedGameCode)
            {
                return true;
            }

            reader.Seek(startPosition);
            return false;
        }

        private static bool TryReadPackedInt32(IMessageReader reader, out int value)
        {
            uint output = 0;
            var shift = 0;

            while (reader.Position < reader.Length && shift < 35)
            {
                var b = reader.ReadByte();
                output |= (uint)(b & 0x7F) << shift;

                if ((b & 0x80) == 0)
                {
                    value = (int)output;
                    return true;
                }

                shift += 7;
            }

            value = 0;
            return false;
        }

        /// <summary>
        ///     Triggered when the connected client requests the PlatformSpecificData.
        ///     Chunks large rooms (15+ players) so individual UDP datagrams stay safely below MTU.
        /// </summary>
        /// <param name="code">
        ///     The GameCode of the game whose platform id's are checked.
        /// </param>
        private async ValueTask OnQueryPlatformIds(GameCode code)
        {
            var game = _gameManager.Find(code);
            var list = game?.Players.Select(p => p.Client.PlatformSpecificData).ToList()
                       ?? new System.Collections.Generic.List<PlatformSpecificData>();

            const int chunkSize = 15;
            if (list.Count <= chunkSize)
            {
                using var message = MessageWriter.Get(MessageType.Reliable);
                Message22QueryPlatformIdsS2C.Serialize(message, code, list);
                await Connection.SendAsync(message);
                return;
            }

            for (var i = 0; i < list.Count; i += chunkSize)
            {
                using var message = MessageWriter.Get(MessageType.Reliable);
                Message22QueryPlatformIdsS2C.Serialize(message, code, list.Skip(i).Take(chunkSize));
                await Connection.SendAsync(message);
            }
        }
    }
}
