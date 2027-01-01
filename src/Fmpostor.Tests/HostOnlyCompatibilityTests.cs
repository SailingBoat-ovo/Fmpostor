#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Fmpostor.Api.Config;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Events.Player;
using Fmpostor.Api.Games;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Innersloth.Customization;
using Fmpostor.Api.Innersloth.GameOptions;
using Fmpostor.Api.Innersloth.Maps;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Custom;
using Fmpostor.Api.Net.Inner;
using Fmpostor.Api.Net.Messages;
using Fmpostor.Server.Events.Player;
using Fmpostor.Server.Net;
using Fmpostor.Server.Net.Custom;
using Fmpostor.Server.Net.Hazel;
using Fmpostor.Server.Net.Inner;
using Fmpostor.Server.Net.Inner.Objects;
using Fmpostor.Server.Net.Inner.Objects.GameManager;
using Fmpostor.Server.Net.State;
using Fmpostor.Server.WebAdmin;
using Impostor.Hazel;
using Impostor.Hazel.Abstractions;
using Impostor.Hazel.Extensions;
using Impostor.Hazel.Udp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.ObjectPool;
using Microsoft.Extensions.Options;
using Xunit;

namespace Fmpostor.Tests;

public class HostOnlyCompatibilityTests
{
    private static readonly ObjectPool<MessageReader> ReaderPool = CreateReaderPool();

    private static ObjectPool<MessageReader> CreateReaderPool()
    {
        var services = new ServiceCollection();
        services.AddHazel();
        return services.BuildServiceProvider().GetRequiredService<ObjectPool<MessageReader>>();
    }

    [Theory]
    [InlineData("XHSFNB")]
    [InlineData("WCXHNB")]
    [InlineData("WXFGRU")]
    [InlineData("HBDPIG")]
    [InlineData("XXBZNB")]
    [InlineData("ZXYZXY")]
    [InlineData("FRANCE")]
    [InlineData("ABCD")]
    public void TryConsumePackedOrFixedGameCode_AcceptsPackedAndFixedV2AndV1Codes(string roomCode)
    {
        var code = GameCode.From(roomCode);

        // 1) Packed GameId (EHR / TONE / TOHE standard format for tag 26).
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(MessageFlags.PackedGameDataTo);
            writer.WritePacked(code.Value);
            writer.StartMessage(MessageFlags.GameDataTo);
            writer.Write(code.Value);
            writer.WritePacked(14);
            writer.EndMessage();
            writer.EndMessage();

            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();

            Assert.Equal(MessageFlags.PackedGameDataTo, msg.Tag);
            Assert.True(Client.TryConsumePackedOrFixedGameCode(msg, code.Value));

            using var inner = msg.ReadMessage();
            Assert.Equal(MessageFlags.GameDataTo, inner.Tag);
            Assert.Equal(code.Value, inner.ReadInt32());
            Assert.Equal(14, inner.ReadPackedInt32());
        }

        // 2) Legacy fixed 4-byte GameId fallback.
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(MessageFlags.PackedGameDataTo);
            writer.Write(code.Value);
            writer.StartMessage(MessageFlags.GameDataTo);
            writer.Write(code.Value);
            writer.WritePacked(15);
            writer.EndMessage();
            writer.EndMessage();

            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();

            Assert.True(Client.TryConsumePackedOrFixedGameCode(msg, code.Value));

            using var inner = msg.ReadMessage();
            Assert.Equal(MessageFlags.GameDataTo, inner.Tag);
            Assert.Equal(code.Value, inner.ReadInt32());
            Assert.Equal(15, inner.ReadPackedInt32());
        }
    }

    [Fact]
    public void TryConsumePackedOrFixedGameCode_RejectsWrongOrTruncatedWithoutThrowing()
    {
        var expected = GameCode.From("XHSFNB").Value;
        var wrong = GameCode.From("WXFGRU").Value;

        // Wrong packed code
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(MessageFlags.PackedGameDataTo);
            writer.WritePacked(wrong);
            writer.EndMessage();

            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();
            var startPos = msg.Position;

            Assert.False(Client.TryConsumePackedOrFixedGameCode(msg, expected));
            Assert.Equal(startPos, msg.Position);
        }

        // Truncated varint with high bits set (must never throw IndexOutOfRangeException)
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(MessageFlags.PackedGameDataTo);
            writer.Write((byte)0xFF);
            writer.Write((byte)0xFF);
            writer.EndMessage();

            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();
            var startPos = msg.Position;

            Assert.False(Client.TryConsumePackedOrFixedGameCode(msg, expected));
            Assert.Equal(startPos, msg.Position);
        }

        // Overlong 6-byte varint
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(MessageFlags.PackedGameDataTo);
            for (var i = 0; i < 5; i++)
            {
                writer.Write((byte)0x80);
            }

            writer.Write((byte)0x01);
            writer.EndMessage();

            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();
            var startPos = msg.Position;

            Assert.False(Client.TryConsumePackedOrFixedGameCode(msg, expected));
            Assert.Equal(startPos, msg.Position);
        }
    }

    [Fact]
    public async Task Client_HandleMessageAsync_PackedGameDataTo_ForwardsValidAndSkipsMissingTargetWithoutCrashing()
    {
        var code = GameCode.From("XHSFNB"); // Exact code that previously threw IndexOutOfRangeException in IntToGameNameV2
        var hostConn = new RecordingConnection(11111);
        var guestConn = new RecordingConnection(11112);

        var (game, host, guest) = CreateTwoPlayerGame(code, hostConn, guestConn, disableServerAuthority: true);

        // Send PackedGameDataTo containing 2 GameDataTo submessages:
        // #1 to unknown target 999 (already left), #2 to live guest (ready flag).
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(MessageFlags.PackedGameDataTo);
            writer.WritePacked(code.Value);

            writer.StartMessage(MessageFlags.GameDataTo);
            writer.Write(code.Value);
            writer.WritePacked(999);
            writer.StartMessage(GameDataTag.ReadyFlag);
            writer.WritePacked(host.Id);
            writer.EndMessage();
            writer.EndMessage();

            writer.StartMessage(MessageFlags.GameDataTo);
            writer.Write(code.Value);
            writer.WritePacked(guest.Id);
            writer.StartMessage(GameDataTag.ReadyFlag);
            writer.WritePacked(host.Id);
            writer.EndMessage();
            writer.EndMessage();

            writer.EndMessage();

            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();

            await host.HandleMessageAsync(msg, MessageType.Reliable);
        }

        // Submessage #1 was skipped without aborting submessage #2; guest received a valid GameDataTo packet.
        var forwarded = Assert.Single(guestConn.SentPayloads);
        using (var fwdRoot = ReaderPool.Get())
        {
            fwdRoot.Update(forwarded, 3);
            using var fwdMsg = fwdRoot.ReadMessage();
            Assert.Equal(MessageFlags.GameDataTo, fwdMsg.Tag);
            Assert.Equal(code.Value, fwdMsg.ReadInt32());
            Assert.Equal(guest.Id, fwdMsg.ReadPackedInt32());
            using var readyMsg = fwdMsg.ReadMessage();
            Assert.Equal(GameDataTag.ReadyFlag, readyMsg.Tag);
            Assert.Equal(host.Id, readyMsg.ReadPackedInt32());
        }

        Assert.False(hostConn.Disconnected);

        // Malformed GameData whose 4-byte GameId equals the packed bytes of XHSFNB (previously crashed IntToGameNameV2).
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(MessageFlags.GameData);
            writer.WritePacked(code.Value); // First 4 bytes are invalid v2 GameCode when read as fixed int32
            writer.EndMessage();

            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();

            await host.HandleMessageAsync(msg, MessageType.Reliable);
        }

        Assert.False(hostConn.Disconnected);
    }

    [Fact]
    public void HazelRttProbe_InitializeAndCancelUnackedProbe_RemovesPacketFromReliableSentDictionary()
    {
        HazelRttProbe.Initialize(NullLogger.Instance);
        Assert.True(HazelRttProbe.Available);

        var conn = (UdpClientConnection)RuntimeHelpers.GetUninitializedObject(typeof(UdpClientConnection));
        var field = typeof(UdpConnection).GetField("reliableDataPacketsSent", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);

        var sent = new ConcurrentDictionary<ushort, UdpConnection.Packet>();
        field!.SetValue(conn, sent);

        // Passive read (startIfMissing: false) must never start a probe loop.
        Assert.Null(HazelRttProbe.TryGetRttMs(conn, startIfMissing: false));

        // Insert a probe packet using Hazel's internal Packet.GetObject() + Set(...)
        var getObject = typeof(UdpConnection.Packet).GetMethod("GetObject", BindingFlags.Static | BindingFlags.NonPublic);
        var setMethod = typeof(UdpConnection.Packet).GetMethod("Set", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(getObject);
        Assert.NotNull(setMethod);

        Action probeCallback = () => { };
        Action otherCallback = () => { };

        var probePacket = (UdpConnection.Packet)getObject!.Invoke(null, null)!;
        setMethod!.Invoke(probePacket, new object?[] { (ushort)42, conn, new byte[3], 3, 200, probeCallback });
        sent.TryAdd(42, probePacket);

        var otherPacket = (UdpConnection.Packet)getObject.Invoke(null, null)!;
        setMethod.Invoke(otherPacket, new object?[] { (ushort)43, conn, new byte[10], 10, 200, otherCallback });
        sent.TryAdd(43, otherPacket);

        Assert.True(HazelRttProbe.CancelUnackedProbe(conn, probeCallback));
        Assert.False(sent.ContainsKey(42));
        Assert.True(probePacket.Acknowledged);
        Assert.Null(probePacket.AckCallback);

        // Unrelated reliable game packets must stay untouched.
        Assert.True(sent.ContainsKey(43));
        Assert.False(otherPacket.Acknowledged);

        // Clean up pooled packet.
        if (sent.TryRemove(43, out var remaining))
        {
            remaining.Recycle();
        }
    }

    [Fact]
    public async Task InnerPlayerInfo_DeserializeAsync_ConsumesAllWireTasksAndPreservesMetadataAndIdentifiers()
    {
        var eventManager = new RecordingEventManager();
        var info = new InnerPlayerInfo(
            new CustomMessageManager<ICustomRpc>(),
            eventManager,
            null!,
            NullLogger<InnerPlayerInfo>.Instance);

        var knownTaskData = MapData.Maps[MapTypes.Skeld].Tasks.Values.First();
        info.Tasks = new List<TaskInfo>
        {
            new TaskInfo(info, eventManager, id: 10, task: knownTaskData),
        };

        using var writer = MessageWriter.Get(MessageType.Reliable);
        writer.StartMessage(1);
        writer.Write((byte)2);          // PlayerId
        writer.WritePacked(13);         // ClientId
        writer.Write((byte)1);          // Outfit count
        writer.Write((byte)PlayerOutfitType.Default);
        new PlayerOutfit().Serialize(writer);
        writer.WritePacked(42u);        // PlayerLevel
        writer.Write((byte)0);          // Flags
        writer.Write((ushort)0);        // RoleType
        writer.Write(false);            // HasRoleWhenAlive
        writer.Write((byte)3);          // Wire taskCount (larger than existing Tasks.Count == 1!)
        writer.WritePacked(10u);
        writer.Write(false);
        writer.WritePacked(11u);
        writer.Write(true);
        writer.WritePacked(12u);
        writer.Write(false);
        writer.Write("azurenil#8169");  // FriendCode
        writer.Write("00023d94c2814f868cf0d5870244578b"); // Puid
        writer.EndMessage();

        using var root = WrapPacket(writer);
        using var msg = root.ReadMessage();

        await info.DeserializeAsync(null!, null, msg, initialState: false);

        Assert.Equal(msg.Length, msg.Position);
        Assert.Equal(3, info.Tasks.Count);
        Assert.Equal(10u, info.Tasks[0].Id);
        Assert.Same(knownTaskData, info.Tasks[0].Task);
        Assert.Equal(11u, info.Tasks[1].Id);
        Assert.True(info.Tasks[1].Complete);
        Assert.Equal(12u, info.Tasks[2].Id);
        Assert.Equal("azurenil#8169", info.FriendCode);
        Assert.Equal("00023d94c2814f868cf0d5870244578b", info.Puid);
    }

    [Fact]
    public async Task InnerLobbyBehaviour_SerializeDeserializeAndTimerRpcs_DoNotThrow()
    {
        var code = GameCode.From("WXFGRU");
        var (_, host, _) = CreateTwoPlayerGame(code, new RecordingConnection(12001), new RecordingConnection(12002), disableServerAuthority: true);
        var lobby = new InnerLobbyBehaviour(new CustomMessageManager<ICustomRpc>(), host.Player!.Game);

        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            Assert.False(await lobby.SerializeAsync(writer, true));
        }

        // Deserialize must not throw NotImplementedException
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(1);
            writer.EndMessage();
            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();
            await lobby.DeserializeAsync(host.Player, null, msg, false);
        }

        // RpcCalls.LobbyTimeExpiring (60)
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(1);
            writer.WritePacked(300);
            writer.Write(true);
            writer.EndMessage();
            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();
            Assert.True(await lobby.HandleRpcAsync(host.Player, null, RpcCalls.LobbyTimeExpiring, msg));
            Assert.Equal(msg.Length, msg.Position);
        }

        // RpcCalls.ExtendLobbyTimer (61) with empty payload
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(1);
            writer.EndMessage();
            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();
            Assert.True(await lobby.HandleRpcAsync(host.Player, null, RpcCalls.ExtendLobbyTimer, msg));
        }

        // RpcCalls.ExtendLobbyTimer (61) with bool payload
        using (var writer = MessageWriter.Get(MessageType.Reliable))
        {
            writer.StartMessage(1);
            writer.Write(true);
            writer.EndMessage();
            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();
            Assert.True(await lobby.HandleRpcAsync(host.Player, null, RpcCalls.ExtendLobbyTimer, msg));
            Assert.Equal(msg.Length, msg.Position);
        }
    }

    [Fact]
    public async Task InnerGameManager_DeserializeAsync_TagEqualToLogicComponentCount_DoesNotThrow()
    {
        var code = GameCode.From("HBDPIG");
        var (game, host, _) = CreateTwoPlayerGame(code, new RecordingConnection(12003), new RecordingConnection(12004), disableServerAuthority: true);
        var manager = new InnerNormalGameManager(
            new CustomMessageManager<ICustomRpc>(),
            game,
            NullLogger<InnerGameManager>.Instance,
            new RecordingEventManager());

        using var writer = MessageWriter.Get(MessageType.Reliable);
        writer.StartMessage(1);
        writer.StartMessage(5); // InnerNormalGameManager registers 5 logic components (valid tags: 0..4; 5 == Count)
        writer.Write((byte)0x01);
        writer.EndMessage();
        writer.EndMessage();

        using var root = WrapPacket(writer);
        using var msg = root.ReadMessage();

        await manager.DeserializeAsync(host.Player!, null, msg, false);
        Assert.Equal(msg.Length, msg.Position);
    }

    [Fact]
    public async Task InnerMeetingHud_CancelTimer_AndReplayNullClientGuard_DoNotThrow()
    {
        var eventManager = new RecordingEventManager();
        var code = GameCode.From("ZXYZXY");
        var (game, _, _) = CreateTwoPlayerGame(code, new RecordingConnection(12005), new RecordingConnection(12006), disableServerAuthority: true, eventManager: eventManager);

        var hud = new InnerMeetingHud(
            new CustomMessageManager<ICustomRpc>(),
            game,
            NullLogger<InnerMeetingHud>.Instance,
            eventManager);

        hud.CancelTimer();
        hud.CancelTimer(); // Must be idempotent

        // Even if HandleVotingCompleteAsync is invoked after the room is destroyed, it must exit cleanly without firing events or throwing.
        typeof(Game).GetProperty(nameof(Game.GameState))!.SetValue(game, GameStates.Destroyed);
        var completeMethod = typeof(InnerMeetingHud).GetMethod("HandleVotingCompleteAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (ValueTask)completeMethod.Invoke(hud, null)!;
        Assert.Empty(eventManager.Events);

        // Even if a listener ever receives a PlayerVotedEvent with a null ClientPlayer, it must not throw NRE.
        var settings = (WebAdminSettingsService)RuntimeHelpers.GetUninitializedObject(typeof(WebAdminSettingsService));
        typeof(WebAdminSettingsService).GetField("_lock", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(settings, new object());
        typeof(WebAdminSettingsService).GetField("_filePath", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(settings, string.Empty);
        typeof(WebAdminSettingsService).GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(settings, new WebAdminSettings { Replays = new ReplaySettings { Enabled = true } });
        var replay = new GameReplayService(NullLogger<GameReplayService>.Instance, settings);
        var activeField = typeof(GameReplayService).GetField("_active", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var active = (ConcurrentDictionary<GameCode, GameReplay>)activeField.GetValue(replay)!;
        active[game.Code] = new GameReplay { GameCode = game.Code.Code, StartedAt = DateTime.UtcNow };
        replay.OnPlayerVoted(new PlayerVotedEvent(game, null!, null!, VoteType.Missed, null));
        replay.OnPlayerExile(new PlayerExileEvent(game, null!, null!));
        Assert.Empty(active[game.Code].Events);
    }

    [Fact]
    public async Task SceneChangeFlag_BackfillsHostOwnedPlayerInfoOnlyDuringActiveGame()
    {
        var code = GameCode.From("WXFGRU");
        var hostConn = new RecordingConnection(12007);
        var guestConn = new RecordingConnection(12008);
        var (game, host, guest) = CreateTwoPlayerGame(code, hostConn, guestConn, disableServerAuthority: true);

        // Register a host-owned InnerPlayerInfo (NetId 3, OwnerId = -2, matching host-authority rooms).
        var hostInfo = new InnerPlayerInfo(
            new CustomMessageManager<ICustomRpc>(),
            new RecordingEventManager(),
            game,
            NullLogger<InnerPlayerInfo>.Instance)
        {
            NetId = 3,
            OwnerId = -2,
            PlayerId = 0,
            ClientId = host.Id,
        };

        var allObjectsField = typeof(Game).GetField("_allObjects", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var allObjects = (ConcurrentDictionary<uint, Fmpostor.Server.Net.Inner.InnerNetObject>)allObjectsField.GetValue(game)!;
        allObjects[hostInfo.NetId] = hostInfo;

        async Task SendSceneChangeAsync()
        {
            using var writer = MessageWriter.Get(MessageType.Reliable);
            writer.StartMessage(MessageFlags.GameData);
            writer.Write(code.Value);
            writer.StartMessage(GameDataTag.SceneChangeFlag);
            writer.WritePacked(guest.Id);
            writer.Write("OnlineGame");
            writer.EndMessage();
            writer.EndMessage();

            using var root = WrapPacket(writer);
            using var msg = root.ReadMessage();
            await guest.HandleMessageAsync(msg, MessageType.Reliable);
        }

        // 1) In Lobby (NotStarted): server must NOT prematurely backfill host-owned InnerPlayerInfo.
        Assert.Equal(GameStates.NotStarted, game.GameState);
        await SendSceneChangeAsync();
        Assert.Empty(guestConn.SentPayloads);

        // 2) Mid-game (Started): server MUST backfill host-owned InnerPlayerInfo for reconnecting/joining clients.
        typeof(Game).GetProperty(nameof(Game.GameState))!.SetValue(game, GameStates.Started);
        await SendSceneChangeAsync();
        Assert.Single(guestConn.SentPayloads);
    }

    private static MessageReader WrapPacket(MessageWriter writer)
    {
        var bytes = writer.Buffer.AsSpan(0, writer.Length).ToArray();
        var root = ReaderPool.Get();
        // Reliable MessageWriter starts with a 3-byte header ([SendOption][IdHi][IdLo]).
        root.Update(bytes, 3);
        return root;
    }

    private static (Game Game, Client Host, Client Guest) CreateTwoPlayerGame(
        GameCode code,
        RecordingConnection hostConn,
        RecordingConnection guestConn,
        bool disableServerAuthority,
        IEventManager? eventManager = null)
    {
        var events = eventManager ?? new RecordingEventManager();
        var services = new ServiceCollection().BuildServiceProvider();
        var reconnectConfig = Options.Create(new ReconnectConfig());
        var reconnectLogs = new ReconnectLogService(reconnectConfig, NullLogger<ReconnectLogService>.Instance);
        var game = new Game(
            NullLogger<Game>.Instance,
            services,
            null!,
            new IPEndPoint(IPAddress.Loopback, 22023),
            code,
            new NormalGameOptions { DiscussionTime = 15, VotingTime = 30 },
            GameFilterOptions.CreateDefault(),
            null!,
            events,
            null!,
            Options.Create(new CompatibilityConfig()),
            Options.Create(new TimeoutConfig()),
            reconnectConfig,
            reconnectLogs);

        var version = new GameVersion(2025, 11, 18, disableServerAuthority ? 25 : 0);

        var antiCheat = Options.Create(new AntiCheatConfig());
        var rootMsgs = new CustomMessageManager<ICustomRootMessage>();

        var host = new Client(
            NullLogger<Client>.Instance,
            antiCheat,
            null!,
            null!,
            rootMsgs,
            "HostPlayer",
            version,
            Language.English,
            QuickChatModes.FreeChatOrQuickChat,
            new PlatformSpecificData(Platforms.StandaloneSteamPC, "Steam"),
            hostConn)
        {
            Id = 13,
        };

        var guest = new Client(
            NullLogger<Client>.Instance,
            antiCheat,
            null!,
            null!,
            rootMsgs,
            "GuestPlayer",
            new GameVersion(2025, 11, 18),
            Language.English,
            QuickChatModes.FreeChatOrQuickChat,
            new PlatformSpecificData(Platforms.StandaloneSteamPC, "Steam"),
            guestConn)
        {
            Id = 14,
        };

        var hostPlayer = new ClientPlayer(NullLogger<ClientPlayer>.Instance, host, game, 15_000);
        var guestPlayer = new ClientPlayer(NullLogger<ClientPlayer>.Instance, guest, game, 15_000);

        host.Player = hostPlayer;
        guest.Player = guestPlayer;

        var playersField = typeof(Game).GetField("_players", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var players = (ConcurrentDictionary<int, ClientPlayer>)playersField.GetValue(game)!;
        players[host.Id] = hostPlayer;
        players[guest.Id] = guestPlayer;

        var hostIdProp = typeof(Game).GetProperty(nameof(Game.HostId))!;
        hostIdProp.SetValue(game, host.Id);

        return (game, host, guest);
    }

    private sealed class RecordingConnection : IHazelConnection
    {
        public RecordingConnection(int port)
        {
            EndPoint = new IPEndPoint(IPAddress.Loopback, port);
        }

        public IPEndPoint EndPoint { get; }

        public bool IsConnected => !Disconnected;

        public bool Disconnected { get; private set; }

        public IClient? Client { get; set; }

        public float AveragePing => 20f;

        public List<byte[]> SentPayloads { get; } = new();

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

    private sealed class RecordingEventManager : IEventManager
    {
        public List<IEvent> Events { get; } = new();

        public IDisposable RegisterListener<TListener>(TListener listener, Func<Func<Task>, Task>? invoker = null)
            where TListener : IEventListener => DummyDisposable.Instance;

        public bool IsRegistered<TEvent>()
            where TEvent : IEvent => false;

        public ValueTask CallAsync<TEvent>(TEvent @event)
            where TEvent : IEvent
        {
            Events.Add(@event);
            return ValueTask.CompletedTask;
        }

        private sealed class DummyDisposable : IDisposable
        {
            public static readonly DummyDisposable Instance = new();

            public void Dispose()
            {
            }
        }
    }
}
