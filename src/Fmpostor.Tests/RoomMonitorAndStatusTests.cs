#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fmpostor.Api;
using Fmpostor.Api.Config;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Games;
using Fmpostor.Api.Games.Managers;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Innersloth.GameOptions;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Inner;
using Fmpostor.Api.Net.Inner.Objects;
using Fmpostor.Api.Net.Manager;
using Fmpostor.Server.Events;
using Fmpostor.Server.Http;
using Fmpostor.Server.WebAdmin;
using Impostor.Hazel;
using Impostor.Hazel.Abstractions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Fmpostor.Tests;

public sealed class RoomMonitorAndStatusTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FakeEventManager _eventManager = new();
    private readonly FakeGameManager _gameManager = new();
    private readonly FakeClientManager _clientManager = new();
    private readonly CapturingHttpClientFactory _httpFactory = new();
    private readonly SystemMonitorService _systemMonitor;
    private readonly ServerStatsService _statsService;
    private readonly RoomMonitorService _monitorService;

    public RoomMonitorAndStatusTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "fmpostor_status_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _systemMonitor = new SystemMonitorService(NullLogger<SystemMonitorService>.Instance);
        _statsService = new ServerStatsService(_gameManager, _clientManager, _systemMonitor, NullLogger<ServerStatsService>.Instance);
        _monitorService = CreateMonitorService();
        _monitorService.Start();
    }

    private RoomMonitorService CreateMonitorService()
    {
        var webConfig = Options.Create(new WebAdminConfig
        {
            RoomMonitorFile = Path.Combine(_tempDir, "webadmin_monitor.json"),
            FilterStatsFile = Path.Combine(_tempDir, "webadmin_filterstats.json"),
            BroadcastStatsFile = Path.Combine(_tempDir, "webadmin_broadcaststats.json"),
        });
        var httpConfig = Options.Create(new HttpServerConfig { ListenPort = 22023 });
        var adminStats = new AdminStatsService(webConfig, NullLogger<AdminStatsService>.Instance);

        var svc = new RoomMonitorService(
            webConfig,
            NullLogger<RoomMonitorService>.Instance,
            _eventManager,
            _gameManager,
            _httpFactory,
            adminStats,
            httpConfig);
        svc.UpdateSettings(
            enabled: true,
            astrBotUrl: "http://127.0.0.1:6185",
            astrBotApiKey: "abk_testkey1234567890123456789012345678901234567",
            targetSessions: new List<string> { "qq_official:GroupMessage:g1" },
            serverName: "TestServer");
        return svc;
    }

    public void Dispose()
    {
        _monitorService.Dispose();
        _statsService.Dispose();
        _systemMonitor.Dispose();
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
            // Ignore transient cleanup locks in temp dir.
        }
    }

    // ========== QQ Bridge (subscription removed) ==========

    [Fact]
    public void BridgeCommands_NoLongerIncludeSubscribeOrUnsubscribe()
    {
        var commands = _monitorService.BridgeCommands();
        var prefixes = _monitorService.BridgePrefixCommands();

        Assert.Empty(prefixes);
        Assert.Contains("#在线状态", commands);
        Assert.Contains("#帮助", commands);
        Assert.Contains("#会话ID", commands);
        Assert.DoesNotContain("#订阅", commands);
        Assert.DoesNotContain("#退订", commands);
    }

    [Theory]
    [InlineData("#订阅 ABCDEF")]
    [InlineData("#退订 ABCDEF")]
    [InlineData("#订阅")]
    [InlineData("#退订")]
    public void HandleBridgeCommand_IgnoresLegacySubscriptionCommands(string text)
    {
        _gameManager.Add(new FakeGame("ABCDEF", GameStates.NotStarted, isPublic: true, hostName: "Alice"));

        var reply = _monitorService.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", text);

        Assert.Null(reply);
    }

    [Fact]
    public void HandleBridgeCommand_HelpStatusAndSessionIdStillWork()
    {
        _gameManager.Add(new FakeGame("ABCDEF", GameStates.NotStarted, isPublic: false, hostName: "Alice"));

        var help = _monitorService.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#帮助");
        Assert.NotNull(help);
        Assert.Contains("#在线状态", help);
        Assert.Contains("#会话ID", help);
        Assert.DoesNotContain("订阅", help);
        Assert.DoesNotContain("退订", help);

        var status = _monitorService.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#在线状态");
        Assert.NotNull(status);
        Assert.Contains("ABCDEF", status);

        _monitorService.UpdateSettings(enabled: false, astrBotUrl: null, astrBotApiKey: null, targetSessions: null, serverName: null);
        Assert.Null(_monitorService.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#在线状态"));

        var sid = _monitorService.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#会话ID");
        Assert.NotNull(sid);
        Assert.Contains("qq_official:GroupMessage:g1", sid);
    }

    [Fact]
    public void LoadSettings_IgnoresLegacySubscribeKeysInJson()
    {
        var file = Path.Combine(_tempDir, "webadmin_monitor.json");
        File.WriteAllText(file, """
        {
          "settings": {
            "enabled": true,
            "serverName": "LegacyServer",
            "subscribeCommands": ["#订阅"],
            "unsubscribeCommands": ["#退订"],
            "statusTriggers": ["#查房"]
          }
        }
        """);

        using var reloaded = CreateMonitorService();
        // Reset file after CreateMonitorService's UpdateSettings to verify raw load directly.
        File.WriteAllText(file, """
        {
          "settings": {
            "enabled": true,
            "serverName": "LegacyServer",
            "subscribeCommands": ["#订阅"],
            "unsubscribeCommands": ["#退订"],
            "statusTriggers": ["#查房"]
          }
        }
        """);
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(2));

        var settings = reloaded.GetSettings();
        Assert.Equal("LegacyServer", settings.ServerName);
        Assert.Equal(new[] { "#查房" }, settings.StatusTriggers);
        Assert.Empty(reloaded.BridgePrefixCommands());
    }

    [Fact]
    public void ValidateCommands_DetectsDuplicatesAcrossGroups()
    {
        Assert.Null(_monitorService.ValidateCommands(new() { "#状态" }, new() { "#帮助" }, new() { "#sid" }));

        var conflict = _monitorService.ValidateCommands(new() { "#帮助" }, new() { "#帮助" }, new() { "#sid" });
        Assert.NotNull(conflict);
        Assert.Contains("#帮助", conflict);
    }

    // ========== /api/status visibility, room id, lastEndedAt ==========

    [Fact]
    public void Rooms_VisibilityFollowsBroadcastOnlyNotPublicPrivacy()
    {
        var privateOn = new FakeGame("PRVTON", GameStates.NotStarted, isPublic: false, hostName: "HostPrivateOn");
        privateOn.Items[RoomMonitorService.BroadcastEnabledKey] = true;
        privateOn.Items[RoomMonitorService.RoomRemarkKey] = "私密但开广播";

        var publicOff = new FakeGame("PUBOFF", GameStates.Started, isPublic: true, hostName: "HostPublicOff");
        publicOff.Items[RoomMonitorService.BroadcastEnabledKey] = false;
        publicOff.Items[RoomMonitorService.RoomRemarkKey] = "不应泄露";

        var privateOff = new FakeGame("PRVOFF", GameStates.NotStarted, isPublic: false, hostName: "HostPrivateOff");
        privateOff.Items[RoomMonitorService.BroadcastEnabledKey] = false;

        var rooms = _statsService.Rooms(new IGame[] { publicOff, privateOn, privateOff });

        var rPrivateOn = rooms.Single(r => r.Code == "PRVTON");
        Assert.False(rPrivateOn.Hidden);
        Assert.False(rPrivateOn.Public);
        Assert.True(rPrivateOn.Broadcast);
        Assert.Equal("HostPrivateOn", rPrivateOn.Host);
        Assert.Equal("私密但开广播", rPrivateOn.Remark);
        Assert.Equal("waiting", rPrivateOn.State);

        var hiddenRooms = rooms.Where(r => r.Hidden).ToList();
        Assert.Equal(2, hiddenRooms.Count);
        Assert.All(hiddenRooms, r =>
        {
            Assert.False(r.Broadcast);
            Assert.Equal("", r.Code);
            Assert.Equal("", r.Host);
            Assert.Equal("", r.Remark);
            Assert.NotEmpty(r.Id);
        });

        var rPublicOff = hiddenRooms.Single(r => r.Public);
        Assert.Equal("playing", rPublicOff.State);
    }

    [Fact]
    public void Rooms_IdIsOpaqueStableAndUniqueAcrossCodeReuse()
    {
        var first = new FakeGame("ABCDEF", GameStates.NotStarted, isPublic: false, hostName: "Alice");
        first.Items[RoomMonitorService.BroadcastEnabledKey] = false;
        _statsService.OnGameCreated(new GameCreatedEvent(first, first.Host?.Client));

        var snap1 = _statsService.Rooms(new IGame[] { first }).Single();
        var snap2 = _statsService.Rooms(new IGame[] { first }).Single();

        Assert.Equal(12, snap1.Id.Length);
        Assert.Equal(snap1.Id, snap2.Id);
        Assert.DoesNotContain("ABCDEF", snap1.Id, StringComparison.OrdinalIgnoreCase);

        var recreated = new FakeGame("ABCDEF", GameStates.NotStarted, isPublic: true, hostName: "Bob");
        _statsService.OnGameCreated(new GameCreatedEvent(recreated, recreated.Host?.Client));
        var snapRecreated = _statsService.Rooms(new IGame[] { recreated }).Single();

        Assert.NotEqual(snap1.Id, snapRecreated.Id);
    }

    [Fact]
    public void Rooms_LastEndedAtUpdatesOnGameEnded()
    {
        var game1 = new FakeGame("AAAAAA", GameStates.Started, isPublic: false, hostName: "Alice");
        var game2 = new FakeGame("BBBBBB", GameStates.Started, isPublic: true, hostName: "Bob");
        _statsService.OnGameCreated(new GameCreatedEvent(game1, game1.Host?.Client));
        _statsService.OnGameCreated(new GameCreatedEvent(game2, game2.Host?.Client));

        var initial = _statsService.Rooms(new IGame[] { game1, game2 });
        Assert.All(initial, r => Assert.Equal(0, r.LastEndedAt));

        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _statsService.OnGameEnded(new GameEndedEvent(game1, GameOverReason.CrewmatesByVote));
        var after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var updated = _statsService.Rooms(new IGame[] { game1, game2 });
        var r1 = updated.Single(r => r.Code == "AAAAAA");
        var r2 = updated.Single(r => r.Code == "BBBBBB");

        Assert.InRange(r1.LastEndedAt, before, after);
        Assert.Equal(0, r2.LastEndedAt);
    }

    [Fact]
    public void StatusController_SerializesNewRoomFieldsAndRespectsHistoryFlag()
    {
        var privateOn = new FakeGame("PRVTON", GameStates.Started, isPublic: false, hostName: "Host1");
        privateOn.Items[RoomMonitorService.BroadcastEnabledKey] = true;
        var publicOff = new FakeGame("PUBOFF", GameStates.NotStarted, isPublic: true, hostName: "Host2");
        publicOff.Items[RoomMonitorService.BroadcastEnabledKey] = false;

        _gameManager.Add(privateOn);
        _gameManager.Add(publicOff);
        _statsService.OnGameCreated(new GameCreatedEvent(privateOn, privateOn.Host?.Client));
        _statsService.OnGameCreated(new GameCreatedEvent(publicOff, publicOff.Host?.Client));
        _statsService.OnGameEnded(new GameEndedEvent(privateOn, GameOverReason.ImpostorsByKill));

        var controller = new StatusController(_statsService)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

        var result = Assert.IsType<OkObjectResult>(controller.Status(history: false));
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result.Value));
        var root = doc.RootElement;

        Assert.Equal(JsonValueKind.Null, root.GetProperty("history").ValueKind);

        var current = root.GetProperty("current");
        Assert.Equal(2, current.GetProperty("rooms").GetInt32());
        Assert.Equal(1, current.GetProperty("publicRooms").GetInt32());
        Assert.Equal(1, current.GetProperty("broadcastOffRooms").GetInt32());
        Assert.Equal(1, current.GetProperty("listedRooms").GetInt32());

        var rooms = root.GetProperty("rooms").EnumerateArray().ToList();
        Assert.Equal(2, rooms.Count);

        var listed = rooms.Single(r => !r.GetProperty("hidden").GetBoolean());
        Assert.Equal("PRVTON", listed.GetProperty("code").GetString());
        Assert.Equal("Host1", listed.GetProperty("host").GetString());
        Assert.False(listed.GetProperty("public").GetBoolean());
        Assert.True(listed.GetProperty("broadcast").GetBoolean());
        Assert.False(string.IsNullOrEmpty(listed.GetProperty("id").GetString()));
        Assert.True(listed.GetProperty("lastEndedAt").GetInt64() > 0);

        var hidden = rooms.Single(r => r.GetProperty("hidden").GetBoolean());
        Assert.Equal("", hidden.GetProperty("code").GetString());
        Assert.Equal("", hidden.GetProperty("host").GetString());
        Assert.True(hidden.GetProperty("public").GetBoolean());
        Assert.False(hidden.GetProperty("broadcast").GetBoolean());
        Assert.False(string.IsNullOrEmpty(hidden.GetProperty("id").GetString()));
        Assert.Equal(0, hidden.GetProperty("lastEndedAt").GetInt64());
    }

    // ========== Test doubles ==========

    private sealed class FakeEventManager : IEventManager
    {
        public IDisposable RegisterListener<TListener>(TListener listener, Func<Func<Task>, Task>? invoker = null)
            where TListener : IEventListener => NoopDisposable.Instance;

        public bool IsRegistered<TEvent>()
            where TEvent : IEvent => false;

        public ValueTask CallAsync<TEvent>(TEvent @event)
            where TEvent : IEvent => default;

        private sealed class NoopDisposable : IDisposable
        {
            public static readonly NoopDisposable Instance = new();

            public void Dispose()
            {
            }
        }
    }

    private sealed class FakeClientManager : IClientManager
    {
        public IEnumerable<IClient> Clients => Array.Empty<IClient>();
    }

    private sealed class FakeGameManager : IGameManager
    {
        private readonly List<IGame> _games = new();

        public IEnumerable<IGame> Games => _games;

        public void Add(IGame game) => _games.Add(game);

        public IGame? Find(GameCode code) => _games.FirstOrDefault(g => g.Code == code);

        public ValueTask<IGame?> CreateAsync(IGameOptions options, GameFilterOptions filterOptions) => ValueTask.FromResult<IGame?>(null);

        public ValueTask RemoveAsync(GameCode code) => default;
    }

    private sealed class FakeClient : IClient
    {
        public FakeClient(string name) => Name = name;

        public int Id { get; set; }

        public string Name { get; }

        public Language Language => Language.English;

        public QuickChatModes ChatMode => QuickChatModes.FreeChatOrQuickChat;

        public IHazelConnection? Connection => null;

        public IDictionary<object, object> Items { get; } = new Dictionary<object, object>();

        public IClientPlayer? Player => null;

        public GameVersion GameVersion => new(2025, 4, 15);

        public PlatformSpecificData PlatformSpecificData => new(Platforms.StandaloneSteamPC, "PC");

        public string FriendCode { get; set; } = "";

        public string ProductUserId { get; set; } = "";

        public string Puid { get; set; } = "";

        public bool Equals(IClient? other) => ReferenceEquals(this, other);

        public ValueTask<bool> ReportCheatAsync(CheatContext context, CheatCategory category, string message) => ValueTask.FromResult(false);

        public ValueTask<bool> ReportCheatAsync(CheatContext context, string message) => ValueTask.FromResult(false);

        public ValueTask HandleMessageAsync(IMessageReader message, MessageType messageType) => default;

        public ValueTask HandleDisconnectAsync(string reason) => default;

        public ValueTask DisconnectAsync(DisconnectReason reason, string? message = null) => default;
    }

    private sealed class FakeClientPlayer : IClientPlayer
    {
        public FakeClientPlayer(IGame game, string name, bool isHost)
        {
            Game = game;
            Client = new FakeClient(name);
            IsHost = isHost;
        }

        public IClient Client { get; }

        public IGame Game { get; }

        public LimboStates Limbo { get; set; } = LimboStates.NotLimbo;

        public IInnerPlayerControl? Character => null;

        public bool IsHost { get; }

        public bool IsAwaitingReconnect => false;

        public DateTimeOffset? ReconnectExpiresAt => null;

        public bool IsOwner(IInnerNetObject netObject) => false;

        public ValueTask KickAsync() => default;

        public ValueTask BanAsync() => default;
    }

    private sealed class FakeGame : IGame
    {
        public FakeGame(string code, GameStates state, bool isPublic = true, string? hostName = null)
        {
            Code = GameCode.From(code);
            GameState = state;
            IsPublic = isPublic;
            Options = new NormalGameOptions { MaxPlayers = 15, Map = MapTypes.Skeld, NumImpostors = 2 };
            Host = hostName != null ? new FakeClientPlayer(this, hostName, isHost: true) : null;
        }

        public IGameOptions Options { get; }

        public GameFilterOptions FilterOptions => new();

        public GameCode Code { get; }

        public GameStates GameState { get; set; }

        public IGameNet GameNet => null!;

        public IEnumerable<IClientPlayer> Players => Host != null ? new[] { Host } : Array.Empty<IClientPlayer>();

        public IPEndPoint PublicIp => new(IPAddress.Loopback, 22023);

        public int PlayerCount => Host != null ? 1 : 0;

        public IClientPlayer? Host { get; }

        public bool IsPublic { get; }

        public string? DisplayName { get; set; }

        public IDictionary<object, object> Items { get; } = new Dictionary<object, object>();

        public int HostId => 0;

        public bool IsHostAuthoritive => false;

        public Guid? ModGuid => null;

        public bool IsReconnectArmed => false;

        public int ReconnectReservedSlots => 0;

        public IClientPlayer? GetClientPlayer(int clientId) => null;

        public T? FindObjectByNetId<T>(uint netId)
            where T : IInnerNetObject => default;

        public void BanIp(IPAddress ipAddress)
        {
        }

        public ValueTask SyncSettingsAsync() => default;

        public ValueTask SetPrivacyAsync(bool isPublic) => default;

        public ValueTask SendToAllAsync(IMessageWriter writer, LimboStates states = LimboStates.NotLimbo) => default;

        public ValueTask SendToAllExceptAsync(IMessageWriter writer, int senderId, LimboStates states = LimboStates.NotLimbo) => default;

        public ValueTask SendToAsync(IMessageWriter writer, int id) => default;

        public IMessageWriter StartGameData(int? targetClientId = null, MessageType type = MessageType.Reliable) =>
            throw new NotImplementedException();

        public ValueTask FinishGameDataAsync(IMessageWriter writer, int? targetClientId = null) => default;

        public IMessageWriter StartRpc(uint targetNetId, RpcCalls callId, int? targetClientId = null, MessageType type = MessageType.Reliable) =>
            throw new NotImplementedException();

        public ValueTask FinishRpcAsync(IMessageWriter writer, int? targetClientId = null) => default;
    }

    private sealed class CapturingHttpClientFactory : IHttpClientFactory
    {
        public List<(Uri Uri, string Payload)> Requests { get; } = new();

        public HttpClient CreateClient(string name) => new(new Handler(Requests), disposeHandler: true);

        private sealed class Handler : HttpMessageHandler
        {
            private readonly List<(Uri Uri, string Payload)> _requests;

            public Handler(List<(Uri Uri, string Payload)> requests)
            {
                _requests = requests;
            }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                var payload = request.Content != null
                    ? await request.Content.ReadAsStringAsync(cancellationToken)
                    : "";
                _requests.Add((request.RequestUri!, payload));

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("{\"status\":\"ok\"}", Encoding.UTF8, "application/json"),
                };
            }
        }
    }
}
