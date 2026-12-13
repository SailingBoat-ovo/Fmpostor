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
using Fmpostor.Api.Config;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Games;
using Fmpostor.Api.Games.Managers;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Innersloth.GameOptions;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Inner;
using Fmpostor.Server.Events;
using Fmpostor.Server.WebAdmin;
using Impostor.Hazel;
using Impostor.Hazel.Abstractions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace Fmpostor.Tests;

public sealed class RoomMonitorSubscriptionTests : IDisposable
{
    private readonly string _tempDir;
    private readonly FakeEventManager _eventManager = new();
    private readonly FakeGameManager _gameManager = new();
    private readonly CapturingHttpClientFactory _httpFactory = new();
    private readonly RoomMonitorService _service;

    public RoomMonitorSubscriptionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "fmpostor_sub_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);

        _service = CreateService();
        _service.Start();
    }

    private RoomMonitorService CreateService()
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
        _service.Dispose();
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

    [Fact]
    public async Task Subscribe_WhenRoomDoesNotExist_ReturnsNotFoundAndDoesNotSave()
    {
        var reply = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#订阅 ABCDEF");

        Assert.NotNull(reply);
        Assert.Contains("不存在或已关闭", reply);
        Assert.Contains("#在线状态", reply);
        Assert.DoesNotContain("已订阅", reply);

        var game = new FakeGame("ABCDEF", GameStates.Started);
        _gameManager.Add(game);
        await _service.OnGameEnded(new GameEndedEvent(game, GameOverReason.CrewmatesByVote));

        Assert.Empty(_httpFactory.Requests);
    }

    [Fact]
    public void Subscribe_WhenRoomIsDestroyed_ReturnsNotFound()
    {
        _gameManager.Add(new FakeGame("ABCDEF", GameStates.Destroyed));

        var reply = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#订阅 ABCDEF");

        Assert.NotNull(reply);
        Assert.Contains("不存在或已关闭", reply);
        Assert.DoesNotContain("已订阅", reply);
    }

    [Theory]
    [InlineData("#订阅")]
    [InlineData("#订阅 123456")]
    [InlineData("#订阅 AB")]
    public void Subscribe_WhenCodeFormatInvalid_ReturnsBadCode(string command)
    {
        var reply = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", command);

        Assert.NotNull(reply);
        Assert.Contains("房间号格式不对", reply);
    }

    [Fact]
    public void Subscribe_WhenRoomExists_SucceedsAndDetectsDuplicate()
    {
        _gameManager.Add(new FakeGame("ABCDEF", GameStates.NotStarted));

        var first = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#订阅 abcdef");
        Assert.NotNull(first);
        Assert.Contains("已订阅房间", first);
        Assert.Contains("ABCDEF", first);

        var second = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#订阅 ABCDEF");
        Assert.NotNull(second);
        Assert.Contains("你已经订阅了房间", second);
        Assert.Contains("ABCDEF", second);
    }

    [Fact]
    public async Task Unsubscribe_RemovesSubscriptionAndPreventsNotification()
    {
        var game = new FakeGame("ABCDEF", GameStates.Started);
        _gameManager.Add(game);

        var sub = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#订阅 ABCDEF");
        Assert.Contains("已订阅房间", sub);

        var unsub = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#退订 ABCDEF");
        Assert.Contains("已退订房间", unsub);

        var unsubAgain = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#退订 ABCDEF");
        Assert.Contains("没有订阅房间", unsubAgain);

        await _service.OnGameEnded(new GameEndedEvent(game, GameOverReason.ImpostorsByKill));

        Assert.Empty(_httpFactory.Requests);
    }

    [Fact]
    public async Task OnGameEnded_NotifiesSubscribersMergedPerSession()
    {
        var game = new FakeGame("ABCDEF", GameStates.Started);
        _gameManager.Add(game);

        _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#订阅 ABCDEF");
        _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u2", "Bob", "#订阅 ABCDEF");
        _service.HandleBridgeCommand("qq_official:GroupMessage:g2", "u3", "Charlie", "#订阅 ABCDEF");

        await _service.OnGameEnded(new GameEndedEvent(game, GameOverReason.CrewmatesByTask));

        Assert.Equal(2, _httpFactory.Requests.Count);
        Assert.All(_httpFactory.Requests, r => Assert.Equal("/api/v1/im/messages", r.Uri.AbsolutePath));

        var req1 = _httpFactory.Requests.Single(r => r.Payload.Contains("qq_official:GroupMessage:g1", StringComparison.Ordinal));
        Assert.Contains("ABCDEF", req1.Payload);
        Assert.Contains("Alice", req1.Payload);
        Assert.Contains("Bob", req1.Payload);

        var req2 = _httpFactory.Requests.Single(r => r.Payload.Contains("qq_official:GroupMessage:g2", StringComparison.Ordinal));
        Assert.Contains("Charlie", req2.Payload);

        _httpFactory.Requests.Clear();
        _service.UpdateSettings(enabled: false, astrBotUrl: null, astrBotApiKey: null, targetSessions: null, serverName: null);
        await _service.OnGameEnded(new GameEndedEvent(game, GameOverReason.CrewmatesByTask));

        Assert.Empty(_httpFactory.Requests);
    }

    [Fact]
    public async Task OnGameDestroyed_ClearsSubscriptions()
    {
        var game = new FakeGame("ABCDEF", GameStates.Started);
        _gameManager.Add(game);

        var reply = _service.HandleBridgeCommand("qq_official:GroupMessage:g1", "u1", "Alice", "#订阅 ABCDEF");
        Assert.Contains("已订阅房间", reply);

        _service.OnGameDestroyed(new GameDestroyedEvent(game));

        var reusedGame = new FakeGame("ABCDEF", GameStates.Started);
        await _service.OnGameEnded(new GameEndedEvent(reusedGame, GameOverReason.CrewmatesByVote));

        Assert.Empty(_httpFactory.Requests);
    }

    [Fact]
    public async Task Start_PrunesStalePersistedSubscriptions()
    {
        var subsFile = Path.Combine(_tempDir, "webadmin_subscriptions.json");
        var seeded = new Dictionary<string, List<RoomSubscription>>
        {
            ["OLDOLD"] = new()
            {
                new RoomSubscription { Session = "qq_official:GroupMessage:g1", SenderId = "u1", SenderName = "Alice" },
            },
            ["GHIJKL"] = new()
            {
                new RoomSubscription { Session = "qq_official:GroupMessage:g1", SenderId = "u2", SenderName = "Bob" },
            },
        };
        File.WriteAllText(subsFile, JsonSerializer.Serialize(seeded, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        }));

        var activeGame = new FakeGame("GHIJKL", GameStates.Started);
        _gameManager.Add(activeGame);

        using var restarted = CreateService();
        restarted.Start();

        var oldGame = new FakeGame("OLDOLD", GameStates.Started);
        await restarted.OnGameEnded(new GameEndedEvent(oldGame, GameOverReason.CrewmatesByVote));
        Assert.Empty(_httpFactory.Requests);

        await restarted.OnGameEnded(new GameEndedEvent(activeGame, GameOverReason.CrewmatesByVote));
        Assert.Single(_httpFactory.Requests);
        Assert.Contains("Bob", _httpFactory.Requests[0].Payload);
    }

    [Fact]
    public async Task Subscribe_WhenSessionEmpty_RejectsSafely()
    {
        var game = new FakeGame("ABCDEF", GameStates.Started);
        _gameManager.Add(game);

        var reply = _service.HandleBridgeCommand("   ", "u1", "Alice", "#订阅 ABCDEF");

        Assert.NotNull(reply);
        Assert.Contains("没拿到本群的会话 ID", reply);
        Assert.DoesNotContain("已订阅", reply);

        await _service.OnGameEnded(new GameEndedEvent(game, GameOverReason.CrewmatesByVote));
        Assert.Empty(_httpFactory.Requests);
    }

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

    private sealed class FakeGameManager : IGameManager
    {
        private readonly List<IGame> _games = new();

        public IEnumerable<IGame> Games => _games;

        public void Add(IGame game) => _games.Add(game);

        public IGame? Find(GameCode code) => _games.FirstOrDefault(g => g.Code == code);

        public ValueTask<IGame?> CreateAsync(IGameOptions options, GameFilterOptions filterOptions) => ValueTask.FromResult<IGame?>(null);

        public ValueTask RemoveAsync(GameCode code) => default;
    }

    private sealed class FakeGame : IGame
    {
        public FakeGame(string code, GameStates state)
        {
            Code = GameCode.From(code);
            GameState = state;
        }

        public IGameOptions Options => null!;

        public GameFilterOptions FilterOptions => null!;

        public GameCode Code { get; }

        public GameStates GameState { get; set; }

        public IGameNet GameNet => null!;

        public IEnumerable<IClientPlayer> Players => Array.Empty<IClientPlayer>();

        public IPEndPoint PublicIp => new(IPAddress.Loopback, 22023);

        public int PlayerCount => 0;

        public IClientPlayer? Host => null;

        public bool IsPublic => true;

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
