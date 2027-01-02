#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Fmpostor.Api.Config;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Client;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Games;
using Fmpostor.Api.Games.Managers;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Innersloth.Customization;
using Fmpostor.Api.Innersloth.GameOptions;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Custom;
using Fmpostor.Api.Net.Inner;
using Fmpostor.Api.Net.Messages;
using Fmpostor.Api.Net.Messages.Rpcs;
using Fmpostor.Server.Net;
using Fmpostor.Server.Net.Custom;
using Fmpostor.Server.Net.Inner.Objects;
using Fmpostor.Server.Net.State;
using Fmpostor.Server.WebAdmin;
using Impostor.Hazel;
using Impostor.Hazel.Abstractions;
using Impostor.Hazel.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.ObjectPool;
using Microsoft.Extensions.Options;
using Xunit;

namespace Fmpostor.Tests;

public class RiskControlAndLargeRoomTests
{
    private static readonly ObjectPool<MessageReader> ReaderPool = CreateReaderPool();

    private static ObjectPool<MessageReader> CreateReaderPool()
    {
        var services = new ServiceCollection();
        services.AddHazel();
        return services.BuildServiceProvider().GetRequiredService<ObjectPool<MessageReader>>();
    }

    [Fact]
    public void RiskControl_DuplicateIp_ExactMessageAndCrossRoomBlockingRules()
    {
        Assert.Equal("C01", RiskControlService.ErrorCodeDuplicateIp);
        Assert.Equal(
            "[Fmpostor]风控系统\n当前网络环境经风控系统检测后被禁止加入游戏，请更换网络环境重试\n错误码：C01",
            RiskControlService.DuplicateIpJoinBlockedMessage);

        var settings = CreateInMemorySettings(blockDuplicateIp: false);
        var gameA = CreateGame(GameCode.From("WXFGRU"), maxPlayers: 15);
        var gameB = CreateGame(GameCode.From("HBDPIG"), maxPlayers: 15);
        var gameManager = new FakeGameManager(new IGame[] { gameA, gameB });
        var risk = new RiskControlService(gameManager, settings);

        // Online player 1 in gameA on IP 203.0.113.10
        var c1 = CreateClient(1, "PlayerOne", IPAddress.Parse("203.0.113.10"), disableServerAuthority: false);
        var p1 = AttachPlayer(gameA, c1, isHost: true);

        // Player 2 (different account/name, same IPv4)
        var c2 = CreateClient(2, "AltAccount", IPAddress.Parse("203.0.113.10"), disableServerAuthority: false);

        // Player 3 (IPv4-mapped IPv6 of same IP)
        var c3 = CreateClient(3, "MappedV6", IPAddress.Parse("::ffff:203.0.113.10"), disableServerAuthority: false);

        // Player 4 (different IP)
        var c4 = CreateClient(4, "OtherNet", IPAddress.Parse("198.51.100.77"), disableServerAuthority: false);

        // 1) Toggle OFF -> allowed
        Assert.Null(risk.CheckDuplicateIpJoin(c2));
        Assert.Null(risk.CheckDuplicateIpJoin(c3));

        // 2) Toggle ON -> same IP blocked regardless of account or room, including IPv4-mapped IPv6
        settings.UpdateRiskControl(blockDuplicateIp: true);

        var conflict2 = risk.CheckDuplicateIpJoin(c2);
        Assert.NotNull(conflict2);
        Assert.Equal("203.0.113.10", conflict2!.Ip);
        Assert.Equal("WXFGRU", conflict2.ExistingGameCode);
        Assert.Equal(1, conflict2.ExistingClientId);
        Assert.Equal("PlayerOne", conflict2.ExistingPlayerName);

        var conflict3 = risk.CheckDuplicateIpJoin(c3);
        Assert.NotNull(conflict3);
        Assert.Equal("203.0.113.10", conflict3!.Ip);

        // 3) Same Client.Id never blocks itself; different IP is allowed
        Assert.Null(risk.CheckDuplicateIpJoin(c1));
        Assert.Null(risk.CheckDuplicateIpJoin(c4));

        // 4) Reserved reconnect slot (IsAwaitingReconnect == true) must NOT block
        p1.Disconnected = true;
        Assert.Null(risk.CheckDuplicateIpJoin(c2));
        p1.Disconnected = false;

        // 5) Closed connection must NOT block
        ((RecordingConnection)c1.Connection).ForceDisconnect();
        Assert.Null(risk.CheckDuplicateIpJoin(c2));
    }

    [Fact]
    public async Task LargeRoom_SendJoinedGameMessages_100Players_ChunksUnderMtuAndDeliversAll99Players()
    {
        var code = GameCode.From("XHSFNB");
        var game = CreateGame(code, maxPlayers: 100);

        // Seed 99 existing players (ClientIds 1..99, Host = 1) with realistic PUID & FriendCode lengths.
        for (var i = 1; i <= 99; i++)
        {
            var c = CreateClient(i, $"P{i:D3}_User", IPAddress.Loopback, disableServerAuthority: false);
            c.Puid = $"00023d94c2814f868cf0d5870244{i:x4}";
            c.FriendCode = $"player{i:D3}#1234";
            AttachPlayer(game, c, isHost: i == 1);
        }

        // Player #100 joins.
        var joinerConn = new RecordingConnection(IPAddress.Loopback, 15100);
        var joiner = CreateClient(100, "Joiner100", joinerConn, disableServerAuthority: false);
        var joinerPlayer = AttachPlayer(game, joiner, isHost: false);

        await game.SendJoinedGameMessagesAsync(joinerPlayer);

        // Must be split across multiple MTU-safe UDP packets.
        Assert.True(joinerConn.SentPayloads.Count > 1, "Expected 100-player join to chunk into multiple UDP packets.");

        var receivedClientIds = new List<int>();
        var sawJoinedGame = false;
        var sawAlterGame = false;
        var hostInFirstPacket = false;

        for (var pktIdx = 0; pktIdx < joinerConn.SentPayloads.Count; pktIdx++)
        {
            var bytes = joinerConn.SentPayloads[pktIdx];
            Assert.True(bytes.Length <= 1200, $"Packet #{pktIdx} exceeded 1200 bytes ({bytes.Length} bytes).");

            using var root = ReaderPool.Get();
            root.Update(bytes.AsSpan(3).ToArray(), 0); // strip 3-byte reliable header

            while (root.Position < root.Length)
            {
                using var msg = root.ReadMessage();
                if (msg.Tag == MessageFlags.JoinedGame)
                {
                    Assert.Equal(0, pktIdx);
                    sawJoinedGame = true;
                    Assert.Equal(code.Value, msg.ReadInt32());
                    Assert.Equal(100, msg.ReadInt32()); // playerId
                    Assert.Equal(1, msg.ReadInt32());   // hostId
                    var count = msg.ReadPackedInt32();
                    for (var k = 0; k < count; k++)
                    {
                        var cid = msg.ReadPackedInt32();
                        _ = msg.ReadString(); // name
                        using var plat = msg.ReadMessage(); // PlatformSpecificData
                        _ = msg.ReadPackedUInt32(); // level
                        _ = msg.ReadString(); // puid
                        _ = msg.ReadString(); // friendCode
                        receivedClientIds.Add(cid);
                        if (cid == 1)
                        {
                            hostInFirstPacket = true;
                        }
                    }
                }
                else if (msg.Tag == MessageFlags.AlterGame)
                {
                    sawAlterGame = true;
                    Assert.Equal(code.Value, msg.ReadInt32());
                    _ = msg.ReadByte();
                    _ = msg.ReadBoolean();
                }
                else if (msg.Tag == MessageFlags.JoinGame)
                {
                    Assert.True(pktIdx > 0, "JoinGame overflow chunks must follow the initial JoinedGame packet.");
                    Assert.Equal(code.Value, msg.ReadInt32());
                    var cid = msg.ReadInt32();
                    Assert.Equal(1, msg.ReadInt32()); // hostId
                    _ = msg.ReadString(); // name
                    using var plat = msg.ReadMessage(); // PlatformSpecificData
                    _ = msg.ReadPackedUInt32(); // level
                    _ = msg.ReadString(); // puid
                    _ = msg.ReadString(); // friendCode
                    receivedClientIds.Add(cid);
                }
                else
                {
                    Assert.Fail($"Unexpected message tag {msg.Tag} in join sequence.");
                }
            }
        }

        Assert.True(sawJoinedGame);
        Assert.True(sawAlterGame);
        Assert.True(hostInFirstPacket, "Host (ClientId 1) must be delivered in the initial JoinedGame packet.");
        Assert.Equal(99, receivedClientIds.Count);
        Assert.Equal(Enumerable.Range(1, 99), receivedClientIds.OrderBy(x => x));
    }

    [Fact]
    public async Task LargeRoom_ReactorHandshake_AndModValidation_AndRpc255PassThrough()
    {
        var settings = CreateInMemorySettings(blockDuplicateIp: false);
        var reactor = new ReactorModService(NullLogger<ReactorModService>.Instance, settings);

        // Build an AU + Reactor V3 handshake declaring CrowdedMod (RequireOnAllClients = true).
        using var hsWriter = MessageWriter.Get(MessageType.Reliable);
        WriteAuHandshakeWithReactorV3(hsWriter, new (string, string, ushort, string?)[]
        {
            ("xyz.crowdedmods.crowdedmod", "2.10.0", (ushort)0x01, "CrowdedMod"),
        });

        var crowdedHostConn = new RecordingConnection(IPAddress.Loopback, 15201);
        var crowdedHost = CreateClient(10, "CrowdedHost", crowdedHostConn, disableServerAuthority: false);

        using (var hsReader = ReaderPool.Get())
        {
            hsReader.Update(hsWriter.Buffer.AsSpan(0, hsWriter.Length).ToArray(), 3);
            reactor.ParseAndStore(new FakeClientConnectionEvent(crowdedHostConn, hsReader));
        }

        reactor.AttachToClient(crowdedHost);
        await reactor.SendHandshakeResponseAsync(crowdedHost);

        // Verify ModdedHandshakeS2C reply packet.
        var reply = Assert.Single(crowdedHostConn.SentPayloads);
        using (var root = ReaderPool.Get())
        {
            root.Update(reply, 3);
            using var msg = root.ReadMessage();
            Assert.Equal(byte.MaxValue, msg.Tag);
            Assert.Equal(0, msg.ReadByte()); // ReactorMessageFlags.Handshake
            Assert.Equal("Fmpostor", msg.ReadString());
            Assert.Equal(WebAdminController.PluginVersion, msg.ReadString());
            Assert.Equal(0, msg.ReadPackedInt32());
        }

        // Vanilla client joining CrowdedMod host -> rejected with friendly missing-mod message.
        var vanillaClient = CreateClient(11, "Vanilla", IPAddress.Loopback, disableServerAuthority: false);
        Assert.False(reactor.ValidateJoinMods(vanillaClient, crowdedHost, out var err));
        Assert.NotNull(err);
        Assert.Contains("CrowdedMod (2.10.0)", err);

        // CrowdedMod client joining CrowdedMod host -> allowed.
        var crowdedGuest = CreateClient(12, "CrowdedGuest", IPAddress.Loopback, disableServerAuthority: false);
        crowdedGuest.Items["ReactorMods"] = new ReactorModInfo(
            "v2",
            ReactorModService.ReactorProtocolV3,
            new[] { new ClientMod("xyz.crowdedmods.crowdedmod", "2.10.0", true, "CrowdedMod") });
        Assert.True(reactor.ValidateJoinMods(crowdedGuest, crowdedHost, out _));

        // Vanilla client joining EHR host (RequireOnAllClients = false) -> allowed!
        var ehrHost = CreateClient(13, "EhrHost", IPAddress.Loopback, disableServerAuthority: true);
        ehrHost.Items["ReactorMods"] = new ReactorModInfo(
            "v2",
            ReactorModService.ReactorProtocolV3,
            new[] { new ClientMod("com.gurge44.endlesshostroles", "8.2.0", false) });
        Assert.True(reactor.ValidateJoinMods(vanillaClient, ehrHost, out _));

        // Reactor custom RPC 255 (e.g., CrowdedMod SetColorRpc) passes through even with strict AntiCheat enabled!
        var game = CreateGame(GameCode.From("WXFGRU"), maxPlayers: 100);
        var hostPlayer = AttachPlayer(game, crowdedHost, isHost: true);
        var lobby = new InnerLobbyBehaviour(new CustomMessageManager<ICustomRpc>(), game);

        using var rpcWriter = MessageWriter.Get(MessageType.Reliable);
        rpcWriter.StartMessage(1);
        rpcWriter.Write((byte)0);
        rpcWriter.EndMessage();
        using var rpcRoot = ReaderPool.Get();
        rpcRoot.Update(rpcWriter.Buffer.AsSpan(0, rpcWriter.Length).ToArray(), 3);
        using var rpcMsg = rpcRoot.ReadMessage();

        Assert.True(await lobby.HandleRpcAsync(hostPlayer, null, (RpcCalls)byte.MaxValue, rpcMsg));
        Assert.False(crowdedHostConn.Disconnected);
    }

    [Fact]
    public async Task LargeRoom_CheckColorAndSetColor_AllowsDuplicateAndExtendedColorsAbove15Players()
    {
        var game = CreateGame(GameCode.From("HBDPIG"), maxPlayers: 100);
        var hostConn = new RecordingConnection(IPAddress.Loopback, 15301);
        var guestConn = new RecordingConnection(IPAddress.Loopback, 15302);
        var host = CreateClient(20, "Host", hostConn, disableServerAuthority: false);
        var guest = CreateClient(21, "Guest", guestConn, disableServerAuthority: false);
        var hostPlayer = AttachPlayer(game, host, isHost: true);
        var guestPlayer = AttachPlayer(game, guest, isHost: false);

        var rpcMgr = new CustomMessageManager<ICustomRpc>();
        var events = new DummyEventManager();
        var hostInfo = new InnerPlayerInfo(rpcMgr, events, game, NullLogger<InnerPlayerInfo>.Instance) { PlayerId = 0, ClientId = host.Id };
        typeof(PlayerOutfit).GetProperty(nameof(PlayerOutfit.Color))!.SetValue(hostInfo.CurrentOutfit, ColorType.Red);
        var guestInfo = new InnerPlayerInfo(rpcMgr, events, game, NullLogger<InnerPlayerInfo>.Instance) { PlayerId = 1, ClientId = guest.Id };

        var hostControl = CreatePlayerControl(game, host.Id, hostInfo);
        var guestControl = CreatePlayerControl(game, guest.Id, guestInfo);
        hostPlayer.Character = hostControl;
        guestPlayer.Character = guestControl;

        // 1) Duplicate color (Red, already used by host) -> allowed in 100-player room!
        await SendColorRpcAsync(guestControl, guestPlayer, hostPlayer, RpcCalls.CheckColor, ColorType.Red);
        await SendColorRpcAsync(guestControl, hostPlayer, null, RpcCalls.SetColor, ColorType.Red);
        Assert.Equal(ColorType.Red, guestInfo.CurrentOutfit.Color);
        Assert.False(guestConn.Disconnected);
        Assert.False(hostConn.Disconnected);

        // 2) Extended color ID (25 >= 18 vanilla colors) -> allowed in 100-player room!
        await SendColorRpcAsync(guestControl, guestPlayer, hostPlayer, RpcCalls.CheckColor, (ColorType)25);
        await SendColorRpcAsync(guestControl, hostPlayer, null, RpcCalls.SetColor, (ColorType)25);
        Assert.Equal((ColorType)25, guestInfo.CurrentOutfit.Color);
        Assert.False(guestConn.Disconnected);
        Assert.False(hostConn.Disconnected);
    }

    [Fact]
    public void WebAdminSettings_RiskControlAndLargeRoom_ClampAndEffectiveCap()
    {
        var settings = CreateInMemorySettings(blockDuplicateIp: false);

        Assert.False(settings.GetRiskControl().BlockDuplicateIp);
        Assert.True(settings.GetLargeRoom().Enabled);
        Assert.Equal(100, settings.GetLargeRoom().MaxPlayersLimit);
        Assert.Equal(100, settings.GetEffectiveMaxPlayersCap());

        // Clamp upper & lower bounds
        var updated = settings.UpdateLargeRoom(enabled: true, maxPlayersLimit: 250, packetSizeLimit: 999999);
        Assert.Equal(127, updated.MaxPlayersLimit);
        Assert.Equal(65535, updated.PacketSizeLimit);
        Assert.Equal(127, settings.GetEffectiveMaxPlayersCap());

        // Disabling large-room mode caps MaxPlayers back to 15
        settings.UpdateLargeRoom(enabled: false, maxPlayersLimit: 100);
        Assert.Equal(15, settings.GetEffectiveMaxPlayersCap());

        // RiskControl toggle round-trip
        Assert.True(settings.UpdateRiskControl(blockDuplicateIp: true).BlockDuplicateIp);
        Assert.True(settings.GetRiskControl().BlockDuplicateIp);
    }

    private static async Task SendColorRpcAsync(
        InnerPlayerControl targetControl,
        ClientPlayer sender,
        ClientPlayer? target,
        RpcCalls call,
        ColorType color)
    {
        using var writer = MessageWriter.Get(MessageType.Reliable);
        writer.StartMessage(1);
        if (call == RpcCalls.SetColor)
        {
            Rpc08SetColor.Serialize(writer, targetControl.NetId, color);
        }
        else
        {
            Rpc07CheckColor.Serialize(writer, color);
        }

        writer.EndMessage();

        using var root = ReaderPool.Get();
        root.Update(writer.Buffer.AsSpan(0, writer.Length).ToArray(), 3);
        using var msg = root.ReadMessage();

        var ok = await targetControl.HandleRpcAsync(sender, target, call, msg);
        Assert.True(ok);
    }

    private static InnerPlayerControl CreatePlayerControl(Game game, int ownerId, InnerPlayerInfo info)
    {
        var ctrl = (InnerPlayerControl)RuntimeHelpers.GetUninitializedObject(typeof(InnerPlayerControl));
        typeof(InnerPlayerControl).BaseType!.GetField("_customMessageManager", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(ctrl, new CustomMessageManager<ICustomRpc>());
        typeof(InnerPlayerControl).BaseType!.GetField("<Game>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(ctrl, game);
        ctrl.OwnerId = ownerId;
        ctrl.SetPlayerIdForResume(info.PlayerId);
        ctrl.PlayerInfo = info;
        typeof(InnerPlayerControl).GetField("<RequestedColorId>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(ctrl, new Queue<ColorType>());
        typeof(InnerPlayerControl).GetField("_logger", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(ctrl, NullLogger<InnerPlayerControl>.Instance);
        return ctrl;
    }

    private static void WriteAuHandshakeWithReactorV3(
        MessageWriter writer,
        (string Id, string Version, ushort Flags, string? DisplayName)[] mods)
    {
        writer.Write(new GameVersion(2025, 11, 18).Value);
        writer.Write("ModPlayer");
        writer.Write(1u); // LastNonce
        writer.Write((uint)Language.English);
        writer.Write((byte)QuickChatModes.FreeChatOrQuickChat);
        new PlatformSpecificData(Platforms.StandaloneSteamPC, "Steam").Serialize(writer);
        writer.Write("puid123");
        writer.Write(0u); // CrossplayFlags

        // Reactor header: ("reactor" << 8) | protocolVersion(2)
        const ulong reactorMagic = 0x72656163746f72;
        writer.Write((reactorMagic << 8) | 2UL);
        writer.WritePacked(mods.Length);
        foreach (var (id, ver, flags, displayName) in mods)
        {
            writer.Write(id);
            writer.Write(ver);
            writer.Write(flags);
            if ((flags & 0x01) != 0)
            {
                writer.Write(displayName ?? id);
            }
        }
    }

    private static WebAdminSettingsService CreateInMemorySettings(bool blockDuplicateIp)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"fmp_settings_test_{Guid.NewGuid():N}.json");
        var svc = (WebAdminSettingsService)RuntimeHelpers.GetUninitializedObject(typeof(WebAdminSettingsService));
        typeof(WebAdminSettingsService).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(svc, new object());
        typeof(WebAdminSettingsService).GetField("_logger", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(svc, NullLogger<WebAdminSettingsService>.Instance);
        typeof(WebAdminSettingsService).GetField("_filePath", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(svc, tempFile);
        typeof(WebAdminSettingsService).GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(svc, new WebAdminSettings
            {
                RiskControl = new RiskControlSettings { BlockDuplicateIp = blockDuplicateIp },
                LargeRoom = new LargeRoomSettings(),
            });
        typeof(WebAdminSettingsService).GetField("_largeRoomSnapshot", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(svc, new LargeRoomSettings());
        typeof(WebAdminSettingsService).GetField("_fileVersion", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(svc, -1L);
        return svc;
    }

    private static Game CreateGame(GameCode code, byte maxPlayers)
    {
        var reconnectConfig = Options.Create(new ReconnectConfig());
        return new Game(
            NullLogger<Game>.Instance,
            new ServiceCollection().BuildServiceProvider(),
            null!,
            new IPEndPoint(IPAddress.Loopback, 22023),
            code,
            new NormalGameOptions { MaxPlayers = maxPlayers, NumImpostors = 2 },
            GameFilterOptions.CreateDefault(),
            null!,
            new DummyEventManager(),
            null!,
            Options.Create(new CompatibilityConfig()),
            Options.Create(new TimeoutConfig()),
            reconnectConfig,
            new ReconnectLogService(reconnectConfig, NullLogger<ReconnectLogService>.Instance));
    }

    private static Client CreateClient(int id, string name, IPAddress ip, bool disableServerAuthority)
        => CreateClient(id, name, new RecordingConnection(ip, 15000 + id), disableServerAuthority);

    private static Client CreateClient(int id, string name, RecordingConnection conn, bool disableServerAuthority)
    {
        var version = new GameVersion(2025, 11, 18, disableServerAuthority ? 25 : 0);
        return new Client(
            NullLogger<Client>.Instance,
            Options.Create(new AntiCheatConfig { Enabled = true, EnableColorLimitChecks = true, ForbidProtocolExtensions = true }),
            null!,
            null!,
            new CustomMessageManager<ICustomRootMessage>(),
            name,
            version,
            Language.English,
            QuickChatModes.FreeChatOrQuickChat,
            new PlatformSpecificData(Platforms.StandaloneSteamPC, "Steam"),
            conn)
        {
            Id = id,
        };
    }

    private static ClientPlayer AttachPlayer(Game game, Client client, bool isHost)
    {
        var player = new ClientPlayer(NullLogger<ClientPlayer>.Instance, client, game, 15_000)
        {
            Limbo = LimboStates.NotLimbo,
        };
        client.Player = player;
        var playersField = typeof(Game).GetField("_players", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var players = (ConcurrentDictionary<int, ClientPlayer>)playersField.GetValue(game)!;
        players[client.Id] = player;
        if (isHost)
        {
            typeof(Game).GetProperty(nameof(Game.HostId))!.SetValue(game, client.Id);
        }

        return player;
    }

    private sealed class FakeGameManager : IGameManager
    {
        public FakeGameManager(IEnumerable<IGame> games) => Games = games;

        public IEnumerable<IGame> Games { get; }

        public IGame? Find(GameCode code) => Games.FirstOrDefault(g => g.Code == code);

        public ValueTask<IGame?> CreateAsync(IClient? owner, IGameOptions options, GameFilterOptions filterOptions, Guid? modGuid = null)
            => throw new NotImplementedException();

        public ValueTask<IGame?> CreateAsync(IGameOptions options, GameFilterOptions filterOptions)
            => throw new NotImplementedException();

        public ValueTask RemoveAsync(GameCode gameCode) => ValueTask.CompletedTask;
    }

    private sealed class FakeClientConnectionEvent : IClientConnectionEvent
    {
        public FakeClientConnectionEvent(IHazelConnection connection, IMessageReader handshakeData)
        {
            Connection = connection;
            HandshakeData = handshakeData;
        }

        public IHazelConnection Connection { get; }

        public IMessageReader HandshakeData { get; }
    }

    private sealed class RecordingConnection : IHazelConnection
    {
        public RecordingConnection(IPAddress ip, int port)
        {
            EndPoint = new IPEndPoint(ip, port);
        }

        public IPEndPoint EndPoint { get; }

        public bool IsConnected => !Disconnected;

        public bool Disconnected { get; private set; }

        public IClient? Client { get; set; }

        public float AveragePing => 20f;

        public List<byte[]> SentPayloads { get; } = new();

        public void ForceDisconnect() => Disconnected = true;

        public ValueTask SendAsync(IMessageWriter writer)
        {
            SentPayloads.Add(writer.Buffer.AsSpan(0, writer.Length).ToArray());
            return ValueTask.CompletedTask;
        }

        public ValueTask DisconnectAsync(string? reason, IMessageWriter? writer = null)
        {
            Disconnected = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class DummyEventManager : IEventManager
    {
        public IDisposable RegisterListener<TListener>(TListener listener, Func<Func<Task>, Task>? invoker = null)
            where TListener : IEventListener => DummyDisposable.Instance;

        public bool IsRegistered<TEvent>()
            where TEvent : IEvent => false;

        public ValueTask CallAsync<TEvent>(TEvent @event)
            where TEvent : IEvent => ValueTask.CompletedTask;

        private sealed class DummyDisposable : IDisposable
        {
            public static readonly DummyDisposable Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
