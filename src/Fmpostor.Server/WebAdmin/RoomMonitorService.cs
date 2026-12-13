using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Events.Player;
using Fmpostor.Api.Games;
using Fmpostor.Api.Games.Managers;
using Fmpostor.Api.Innersloth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fmpostor.Server.WebAdmin;

public class RoomMonitorSettings
{
    public bool Enabled { get; set; }

    /// <summary>AstrBot 地址, 例如 http://127.0.0.1:6185。</summary>
    public string AstrBotUrl { get; set; } = "";

    /// <summary>AstrBot 的 OpenAPI 密钥(abk_ 开头, 需要 im 权限)。</summary>
    public string AstrBotApiKey { get; set; } = "";

    /// <summary>
    ///     房间报告、/m、定时公告要推送到的会话(AstrBot 的 UMO,
    ///     例如 "qq_official:GroupMessage:xxxx")。
    /// </summary>
    public List<string> TargetSessions { get; set; } = new();

    /// <summary>
    ///     桥接口令: AstrBot 插件转发群命令到本服务端时要带的口令。
    ///     第一次用到时自动生成, 面板里可以查看和重新生成。
    /// </summary>
    public string BridgeToken { get; set; } = "";

    public string ServerName { get; set; } = "帆船 AmongUs 服务器";

    // QQ 消息模板（空 = 使用内置默认；面板编辑框未修改时即显示内置默认）
    public string RoomReportTemplate { get; set; } = "";

    public string StatusReplyTemplate { get; set; } = "";

    // {rooms} 里每个房间一行（可多行）的模板，以及没有房间时 {rooms} 显示的文字（空 = 内置默认）
    public string RoomLineTemplate { get; set; } = "";

    public string EmptyRoomsText { get; set; } = "";

    // 群内激活房间汇报的状态命令（默认 #在线状态，可配置多个，空 = 默认）
    public List<string> StatusTriggers { get; set; } = new();

    // 其余群命令同样可自定义（每组可配置多个，空 = 内置默认）
    public List<string> HelpCommands { get; set; } = new();

    public List<string> SubscribeCommands { get; set; } = new();

    public List<string> UnsubscribeCommands { get; set; } = new();

    public List<string> SessionIdCommands { get; set; } = new();

    /// <summary>
    ///     QQ 消息排版: "markdown"(默认, QQ 官方机器人会渲染 Markdown) 或 "plain"(不渲染 Markdown 的平台)。
    /// </summary>
    public string MessageFormat { get; set; } = QqMessages.FormatMarkdown;
}

public class RoomMonitorStore
{
    public RoomMonitorSettings Settings { get; set; } = new();
}

/// <summary>One "#订阅" entry: where the user subscribed and who they are.</summary>
public class RoomSubscription
{
    /// <summary>订阅时所在的会话(UMO), 游戏结束的提醒发回这里。</summary>
    public string Session { get; set; } = "";

    public string SenderId { get; set; } = "";

    public string SenderName { get; set; } = "";
}

/// <summary>
///     Room monitor / QQ broadcast through AstrBot.
/// </summary>
/// <remarks>
///     发送: 房间报告(/m)、定时公告、订阅提醒都通过 AstrBot 的 OpenAPI
///     (POST /api/v1/im/messages, X-API-Key) 发到指定会话。AstrBot 可以接 QQ 官方机器人,
///     也可以接其它平台, 服务端不关心是哪个平台。
///
///     接收: AstrBot 的 OpenAPI 不会把群消息转给外部程序, 所以群命令
///     (#在线状态 / #订阅 / #退订 / #帮助) 由配套的 AstrBot 插件转发到本服务端的桥接接口,
///     本服务只负责生成回复文本, 由插件在原会话里回复(被动回复, 不受主动消息额度限制)。
///
///     游戏内: 房主 /m 推送房间报告、/m &lt;内容&gt; 附一次性备注、/m on|off 开关本房间广播。
///     设置保存在 webadmin_monitor.json。
/// </remarks>
public class RoomMonitorService : IEventListener, IDisposable
{
    public static readonly object BroadcastEnabledKey = new();

    /// <summary>Per-room one-time remark (set by /m &lt;内容&gt;, rendered once in the next room report, then removed).</summary>
    public static readonly object RoomRemarkKey = new();

    private readonly ILogger<RoomMonitorService> _logger;
    private readonly IEventManager _eventManager;
    private readonly IGameManager _gameManager;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly AdminStatsService _adminStats;
    private readonly string _filePath;
    private readonly string _subsFile;

    /// <summary>本服务端面板的路径前缀(如 /webadmin)和 HTTP 端口, 用来认出"AstrBot 地址填成了本服务端"。</summary>
    private readonly string _panelPrefix;
    private readonly int _httpPort;
    private readonly object _subsLock = new();
    private Dictionary<string, List<RoomSubscription>> _subs = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private RoomMonitorStore _store;
    private long _fileVersion = -1;
    private IDisposable? _eventRegistration;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    public RoomMonitorService(
        IOptions<WebAdminConfig> config,
        ILogger<RoomMonitorService> logger,
        IEventManager eventManager,
        IGameManager gameManager,
        IHttpClientFactory httpClientFactory,
        AdminStatsService adminStats,
        IOptions<Fmpostor.Api.Config.HttpServerConfig> httpConfig)
    {
        _logger = logger;
        _panelPrefix = "/" + (config.Value.PathPrefix ?? "").Trim('/');
        _httpPort = httpConfig.Value.ListenPort;
        _eventManager = eventManager;
        _gameManager = gameManager;
        _httpClientFactory = httpClientFactory;
        _adminStats = adminStats;
        _filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, config.Value.RoomMonitorFile);

        // 订阅改为按会话(UMO)记录, 与以前按 QQ 号记录的文件格式不同, 所以用新文件名。
        var subsDir = Path.GetDirectoryName(_filePath) ?? AppDomain.CurrentDomain.BaseDirectory;
        _subsFile = Path.Combine(subsDir, "webadmin_subscriptions.json");
        _store = new RoomMonitorStore();
        Load();
        LoadSubs();
    }

    public void Start()
    {
        PruneStaleSubscriptions();
        _eventRegistration ??= _eventManager.RegisterListener(this);
        _logger.LogInformation("[RoomMonitor] Started (enabled={Enabled}, sessions={Count}).",
            _store.Settings.Enabled, _store.Settings.TargetSessions.Count);
    }

    public void Stop()
    {
        _eventRegistration?.Dispose();
        _eventRegistration = null;
    }

    public void Dispose()
    {
        Stop();
    }

    // ========== settings ==========

    private void Load()
    {
        lock (_lock)
        {
            if (!File.Exists(_filePath))
            {
                Save();
                return;
            }

            try
            {
                var json = File.ReadAllText(_filePath);
                var data = JsonSerializer.Deserialize<RoomMonitorStore>(json, JsonOptions);
                if (data != null)
                {
                    _store = data;
                    _store.Settings ??= new RoomMonitorSettings();
                    _store.Settings.TargetSessions ??= new List<string>();
                    _fileVersion = GetFileVersion();
                    _logger.LogInformation("[RoomMonitor] Loaded config from {File} (enabled={Enabled}).",
                        _filePath, _store.Settings.Enabled);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[RoomMonitor] Failed to load {File}.", _filePath);
            }
        }
    }

    private void TryReload()
    {
        if (!File.Exists(_filePath))
        {
            return;
        }

        var version = GetFileVersion();
        if (version == _fileVersion)
        {
            return;
        }

        _fileVersion = version;
        Load();
    }

    private long GetFileVersion()
    {
        var fi = new FileInfo(_filePath);
        return (fi.LastWriteTimeUtc.Ticks << 8) ^ fi.Length;
    }

    private void Save()
    {
        lock (_lock)
        {
            try
            {
                var json = JsonSerializer.Serialize(_store, JsonOptions);
                File.WriteAllText(_filePath, json);
                _fileVersion = GetFileVersion();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[RoomMonitor] Failed to save {File}.", _filePath);
            }
        }
    }

    public RoomMonitorSettings GetSettings()
    {
        lock (_lock)
        {
            TryReload();
            EnsureBridgeToken();
            return new RoomMonitorSettings
            {
                Enabled = _store.Settings.Enabled,
                AstrBotUrl = _store.Settings.AstrBotUrl ?? "",
                AstrBotApiKey = _store.Settings.AstrBotApiKey ?? "",
                TargetSessions = _store.Settings.TargetSessions.ToList(),
                BridgeToken = _store.Settings.BridgeToken,
                ServerName = _store.Settings.ServerName,
                RoomReportTemplate = _store.Settings.RoomReportTemplate ?? "",
                StatusReplyTemplate = _store.Settings.StatusReplyTemplate ?? "",
                RoomLineTemplate = _store.Settings.RoomLineTemplate ?? "",
                EmptyRoomsText = _store.Settings.EmptyRoomsText ?? "",
                StatusTriggers = _store.Settings.StatusTriggers?.ToList() ?? new List<string>(),
                HelpCommands = _store.Settings.HelpCommands?.ToList() ?? new List<string>(),
                SubscribeCommands = _store.Settings.SubscribeCommands?.ToList() ?? new List<string>(),
                UnsubscribeCommands = _store.Settings.UnsubscribeCommands?.ToList() ?? new List<string>(),
                SessionIdCommands = _store.Settings.SessionIdCommands?.ToList() ?? new List<string>(),
                MessageFormat = QqMessages.NormalizeFormat(_store.Settings.MessageFormat),
            };
        }
    }

    /// <summary>桥接口令为空时生成一个(32 位十六进制)。调用方需持有 _lock。</summary>
    private void EnsureBridgeToken()
    {
        if (!string.IsNullOrWhiteSpace(_store.Settings.BridgeToken))
        {
            return;
        }

        _store.Settings.BridgeToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Save();
    }

    /// <summary>Generates a new bridge token (the AstrBot plugin must be updated with it).</summary>
    public string RegenerateBridgeToken()
    {
        lock (_lock)
        {
            TryReload();
            _store.Settings.BridgeToken = string.Empty;
            EnsureBridgeToken();
            return _store.Settings.BridgeToken;
        }
    }

    /// <summary>Constant-time check of the token sent by the AstrBot plugin.</summary>
    public bool CheckBridgeToken(string? token)
    {
        string expected;
        lock (_lock)
        {
            TryReload();
            EnsureBridgeToken();
            expected = _store.Settings.BridgeToken;
        }

        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        var a = Encoding.UTF8.GetBytes(token);
        var b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    /// <summary>状态命令的内置默认（面板"恢复默认"与未配置时的回退值）。</summary>
    public static readonly List<string> DefaultStatusTriggers = QqMessages.DefaultStatusCommands;

    /// <summary>当前生效的全部群命令(各组未配置时为内置默认)。</summary>
    public static QqCommandSet CommandSet(RoomMonitorSettings s) => new()
    {
        Status = QqMessages.Effective(s.StatusTriggers, QqMessages.DefaultStatusCommands),
        Help = QqMessages.Effective(s.HelpCommands, QqMessages.DefaultHelpCommands),
        Subscribe = QqMessages.Effective(s.SubscribeCommands, QqMessages.DefaultSubscribeCommands),
        Unsubscribe = QqMessages.Effective(s.UnsubscribeCommands, QqMessages.DefaultUnsubscribeCommands),
        SessionId = QqMessages.Effective(s.SessionIdCommands, QqMessages.DefaultSessionIdCommands),
    };

    /// <summary>保存前检查提交的命令(未提交的组按当前设置算); 有冲突返回说明。</summary>
    public string? ValidateCommands(List<string>? status, List<string>? help, List<string>? subscribe, List<string>? unsubscribe, List<string>? sessionId)
    {
        var cur = GetSettings();
        var set = new QqCommandSet
        {
            Status = QqMessages.Effective(status ?? cur.StatusTriggers, QqMessages.DefaultStatusCommands),
            Help = QqMessages.Effective(help ?? cur.HelpCommands, QqMessages.DefaultHelpCommands),
            Subscribe = QqMessages.Effective(subscribe ?? cur.SubscribeCommands, QqMessages.DefaultSubscribeCommands),
            Unsubscribe = QqMessages.Effective(unsubscribe ?? cur.UnsubscribeCommands, QqMessages.DefaultUnsubscribeCommands),
            SessionId = QqMessages.Effective(sessionId ?? cur.SessionIdCommands, QqMessages.DefaultSessionIdCommands),
        };
        return QqMessages.Validate(set);
    }

    /// <summary>归一化状态命令：去空白、去重、去掉空项，最多 10 条。</summary>
    internal static List<string> NormalizeTriggers(IEnumerable<string>? triggers)
    {
        return (triggers ?? Enumerable.Empty<string>())
            .Select(t => (t ?? "").Trim())
            .Where(t => t.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Take(10)
            .ToList();
    }

    /// <summary>当前生效的状态命令列表（未配置 = 内置默认）。</summary>
    internal static List<string> StatusTriggerList(RoomMonitorSettings settings)
    {
        var list = NormalizeTriggers(settings.StatusTriggers);
        return list.Count > 0 ? list : DefaultStatusTriggers.ToList();
    }

    /// <summary>会话(UMO)的归一化: 去空白、去重、去空, 最多 50 个。</summary>
    internal static List<string> NormalizeSessions(IEnumerable<string>? sessions)
    {
        return (sessions ?? Enumerable.Empty<string>())
            .Select(s => (s ?? "").Trim())
            .Where(s => s.Length > 0 && s.Length <= 300)
            .Distinct(StringComparer.Ordinal)
            .Take(50)
            .ToList();
    }

    public void UpdateSettings(bool? enabled, string? astrBotUrl, string? astrBotApiKey, List<string>? targetSessions, string? serverName,
        string? roomReportTemplate = null, string? statusReplyTemplate = null, List<string>? statusTriggers = null,
        List<string>? helpCommands = null, List<string>? subscribeCommands = null, List<string>? unsubscribeCommands = null,
        List<string>? sessionIdCommands = null, string? messageFormat = null)
    {
        lock (_lock)
        {
            TryReload();
            if (enabled.HasValue)
            {
                _store.Settings.Enabled = enabled.Value;
            }

            if (astrBotUrl != null)
            {
                _store.Settings.AstrBotUrl = NormalizeAstrBotUrl(astrBotUrl);
            }

            if (astrBotApiKey != null)
            {
                _store.Settings.AstrBotApiKey = astrBotApiKey.Trim();
            }

            if (targetSessions != null)
            {
                _store.Settings.TargetSessions = NormalizeSessions(targetSessions);
            }

            if (serverName != null)
            {
                _store.Settings.ServerName = serverName.Trim();
            }

            // 模板与内置默认(任一种排版的)一致时存空串：默认格式以后演进时仍自动生效。
            if (roomReportTemplate != null)
            {
                _store.Settings.RoomReportTemplate = QqMessages.IsDefaultTemplate(roomReportTemplate, true) ? "" : roomReportTemplate;
            }

            if (statusReplyTemplate != null)
            {
                _store.Settings.StatusReplyTemplate = QqMessages.IsDefaultTemplate(statusReplyTemplate, false) ? "" : statusReplyTemplate;
            }

            // 群命令：与内置默认完全一致时存空列表（= 未自定义），空提交同样回到默认。
            if (statusTriggers != null)
            {
                _store.Settings.StatusTriggers = QqMessages.ForStorage(statusTriggers, QqMessages.DefaultStatusCommands);
            }

            if (helpCommands != null)
            {
                _store.Settings.HelpCommands = QqMessages.ForStorage(helpCommands, QqMessages.DefaultHelpCommands);
            }

            if (subscribeCommands != null)
            {
                _store.Settings.SubscribeCommands = QqMessages.ForStorage(subscribeCommands, QqMessages.DefaultSubscribeCommands);
            }

            if (unsubscribeCommands != null)
            {
                _store.Settings.UnsubscribeCommands = QqMessages.ForStorage(unsubscribeCommands, QqMessages.DefaultUnsubscribeCommands);
            }

            if (sessionIdCommands != null)
            {
                _store.Settings.SessionIdCommands = QqMessages.ForStorage(sessionIdCommands, QqMessages.DefaultSessionIdCommands);
            }

            if (messageFormat != null)
            {
                _store.Settings.MessageFormat = QqMessages.NormalizeFormat(messageFormat);
            }

            EnsureBridgeToken();
            Save();
            _logger.LogInformation("[RoomMonitor] Settings updated (enabled={Enabled}, sessions={Count}).",
                _store.Settings.Enabled, _store.Settings.TargetSessions.Count);
        }
    }

    // ========== AstrBot bridge (群命令) ==========

    /// <summary>最近通过桥接收到过命令的会话(只在内存里, 给面板"一键添加"用)。</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime At, string Sender)> _seenSessions = new();

    private void NoteSession(string session, string senderName)
    {
        if (string.IsNullOrWhiteSpace(session))
        {
            return;
        }

        _seenSessions[session.Trim()] = (DateTime.UtcNow, senderName ?? "");
        if (_seenSessions.Count > 50)
        {
            foreach (var old in _seenSessions.OrderBy(kv => kv.Value.At).Take(_seenSessions.Count - 50).ToList())
            {
                _seenSessions.TryRemove(old.Key, out _);
            }
        }
    }

    /// <summary>最近收到过命令的会话, 新的在前。</summary>
    public List<object> SeenSessions() => _seenSessions
        .OrderByDescending(kv => kv.Value.At)
        .Select(kv => (object)new { session = kv.Key, lastSeen = kv.Value.At, sender = kv.Value.Sender })
        .ToList();

    /// <summary>Commands the AstrBot plugin should forward exactly (it only forwards these).</summary>
    public List<string> BridgeCommands()
    {
        return CommandSet(GetSettings()).All.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>Commands followed by an argument (room code); the plugin forwards any message starting with one.</summary>
    public List<string> BridgePrefixCommands()
    {
        return CommandSet(GetSettings()).PrefixCommands.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    ///     Handles a chat command forwarded by the AstrBot plugin and returns the reply text,
    ///     or null when the message is not one of our commands.
    /// </summary>
    /// <remarks>
    ///     所有命令都可在面板自定义; 匹配不区分英文大小写。整句命令要整条消息相同,
    ///     订阅 / 退订是前缀命令(后面跟房间号, 可以不加空格)。
    /// </remarks>
    public string? HandleBridgeCommand(string session, string senderId, string senderName, string messageText)
    {
        var settings = GetSettings();
        var format = settings.MessageFormat;
        var cmds = CommandSet(settings);
        messageText = (messageText ?? "").Trim();
        NoteSession(session, senderName);

        if (messageText.Length == 0)
        {
            return null;
        }

        static bool Is(List<string> list, string text) => list.Contains(text, StringComparer.OrdinalIgnoreCase);

        // 查会话 ID 在"未启用"时也回复: 这一步本来就是开启推送之前的配置环节。
        if (Is(cmds.SessionId, messageText))
        {
            _logger.LogInformation("[RoomMonitor] Session id requested in {Session} ({Sender}).", session, senderName);
            return QqMessages.SessionIdReply(format, session);
        }

        if (!settings.Enabled)
        {
            return null;
        }

        if (Is(cmds.Help, messageText))
        {
            return QqMessages.Help(format, settings.ServerName ?? "", cmds);
        }

        if (Is(cmds.Status, messageText))
        {
            _logger.LogInformation("[RoomMonitor] Status command {Command} from {Session} ({Sender}).", messageText, session, senderName);
            _adminStats.RecordBroadcast("qq", 0, 0, "", senderName, messageText + " @ " + session);
            return BuildStatusReplyMessage(settings, _gameManager.Games);
        }

        // 前缀命令按长度从长到短匹配, 避免短前缀抢走长前缀的命令。
        var prefixes = cmds.Subscribe.Select(p => (Prefix: p, Sub: true))
            .Concat(cmds.Unsubscribe.Select(p => (Prefix: p, Sub: false)))
            .OrderByDescending(p => p.Prefix.Length);
        foreach (var (prefix, sub) in prefixes)
        {
            if (!messageText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var arg = messageText[prefix.Length..].Trim();
            return sub
                ? Subscribe(session, senderId, senderName, arg, format, cmds)
                : Unsubscribe(session, senderId, senderName, arg, format, cmds);
        }

        return null;
    }

    // ========== QQ 消息模板 ==========

    /// <summary>/m 房间报告的内置默认格式（按当前排版）。</summary>
    /// <summary>保存房间行模板和空列表文字；与内置默认一致时存空串（默认以后演进时仍自动生效）。</summary>
    public void UpdateRoomLineTemplates(string? roomLineTemplate, string? emptyRoomsText)
    {
        if (roomLineTemplate == null && emptyRoomsText == null)
        {
            return;
        }

        lock (_lock)
        {
            if (roomLineTemplate != null)
            {
                _store.Settings.RoomLineTemplate = QqMessages.IsDefaultRoomLineTemplate(roomLineTemplate) ? "" : roomLineTemplate;
            }

            if (emptyRoomsText != null)
            {
                var t = emptyRoomsText.Trim();
                _store.Settings.EmptyRoomsText = t is QqMessages.DefaultEmptyRoomsText or "当前没有在线房间。" ? "" : t;
            }

            Save();
        }
    }

    public static string DefaultRoomReportTemplateFor(RoomMonitorSettings s) => QqMessages.DefaultRoomReportTemplate(s.MessageFormat);

    /// <summary>状态命令回复的内置默认格式（按当前排版）。</summary>
    public static string DefaultStatusReplyTemplateFor(RoomMonitorSettings s) => QqMessages.DefaultStatusReplyTemplate(s.MessageFormat);

    /// <summary>收集参与报告的房间(房主 /m off 的不报), 顺手取走一次性备注。</summary>
    private static List<QqMessages.RoomLine> CollectRooms(IEnumerable<IGame> games, bool consumeRemarks = true)
    {
        var list = new List<QqMessages.RoomLine>();
        foreach (var game in games.Where(IsBroadcastEnabled))
        {
            string? remark = null;
            if (game.Items.TryGetValue(RoomRemarkKey, out var remarkObj) && remarkObj is string r && r.Length > 0)
            {
                remark = r;
            }

            // 一次性备注：/m <内容> 时由房主房间挂上，本次报告渲染后清除（面板预览不清除）
            if (consumeRemarks)
            {
                game.Items.Remove(RoomRemarkKey);
            }

            list.Add(new QqMessages.RoomLine(game.Code.ToString(), game.PlayerCount, game.Options.MaxPlayers,
                game.Host?.Client?.Name ?? "未知", game.IsPublic, game.GameState, remark,
                game.Options.Map, game.Options.NumImpostors));
        }

        return list;
    }

    private string BuildRoomStatusMessage(RoomMonitorSettings settings, IEnumerable<IGame> games)
    {
        return QqMessages.RenderRooms(settings.MessageFormat, settings.RoomReportTemplate, true, settings.ServerName ?? "", CollectRooms(games),
            settings.RoomLineTemplate, settings.EmptyRoomsText);
    }

    private string BuildStatusReplyMessage(RoomMonitorSettings settings, IEnumerable<IGame> games)
    {
        return QqMessages.RenderRooms(settings.MessageFormat, settings.StatusReplyTemplate, false, settings.ServerName ?? "", CollectRooms(games),
            settings.RoomLineTemplate, settings.EmptyRoomsText);
    }

    /// <summary>
    ///     面板模板编辑器的预览: 用和真正发送完全相同的渲染, 套在当前在线房间上;
    ///     没有房间时用两个示例房间。不会清掉房主的一次性备注。
    /// </summary>
    public (string Text, bool Sample) Preview(string? format, string? template, bool roomReport, string? serverName,
        string? roomLineTemplate = null, string? emptyRoomsText = null, bool roomsOnly = false)
    {
        var settings = GetSettings();
        var rooms = CollectRooms(_gameManager.Games, consumeRemarks: false);
        var sample = rooms.Count == 0;
        if (sample)
        {
            rooms = new List<QqMessages.RoomLine>
            {
                new("ABCDEF", 6, 15, "房主小明", true, GameStates.NotStarted, null, MapTypes.Skeld, 2),
                new("GHIJKL", 10, 15, "Alice", false, GameStates.Started, "新手局，欢迎来玩", MapTypes.Polus, 3),
            };
        }

        var fmt = QqMessages.NormalizeFormat(string.IsNullOrWhiteSpace(format) ? settings.MessageFormat : format);
        var name = string.IsNullOrWhiteSpace(serverName) ? settings.ServerName ?? "" : serverName;
        return (QqMessages.RenderRooms(fmt, roomsOnly ? "{rooms}" : template, roomReport, name, rooms,
            roomLineTemplate ?? settings.RoomLineTemplate, emptyRoomsText ?? settings.EmptyRoomsText), sample);
    }

    /// <summary>面板"发送测试消息"用的文字。</summary>
    public string BuildTestMessage()
    {
        var s = GetSettings();
        return QqMessages.TestMessage(s.MessageFormat, s.ServerName ?? "");
    }

    // ========== 发送 ==========

    /// <summary>
    ///     Sends a message to every target session (used by the panel's scheduled-task engine).
    ///     Returns how many sessions accepted it; 0 when disabled, no sessions, or all failed.
    /// </summary>
    public async Task<int> SendAnnouncementToGroupsAsync(string message)
    {
        var settings = GetSettings();
        if (!settings.Enabled)
        {
            return 0;
        }

        var delivered = 0;
        foreach (var session in settings.TargetSessions)
        {
            var (ok, _) = await SendToSessionAsync(settings, session, message);
            if (ok)
            {
                delivered++;
                _adminStats.RecordBroadcast("schedule", 0, 0, "", "", message);
            }
        }

        return delivered;
    }

    /// <summary>Panel "test" button: sends one message to one session and reports AstrBot's answer.</summary>
    public async Task<(bool Ok, string Detail)> SendTestAsync(string session, string message)
    {
        var settings = GetSettings();
        return await SendToSessionAsync(settings, session, message);
    }

    /// <summary>
    ///     Sends plain text to one AstrBot session (UMO).
    /// </summary>
    /// <remarks>
    ///     AstrBot 当前版本的路径是 /api/v1/im/messages; 早期(v4.18 前后)文档写的是
    ///     /api/v1/im/message。先用新的, 遇到 404/405 再试旧的。
    ///     成功的判断: HTTP 2xx 且返回的 status 不是 "error"。
    /// </remarks>
    private async Task<(bool Ok, string Detail)> SendToSessionAsync(RoomMonitorSettings settings, string session, string message)
    {
        if (string.IsNullOrWhiteSpace(settings.AstrBotUrl) || string.IsNullOrWhiteSpace(settings.AstrBotApiKey))
        {
            return (false, "AstrBot 地址或 API Key 未设置");
        }

        if (string.IsNullOrWhiteSpace(session))
        {
            return (false, "会话为空");
        }

        var badUrl = CheckAstrBotUrl(settings.AstrBotUrl);
        if (badUrl != null)
        {
            _logger.LogWarning("[RoomMonitor] {Problem}", badUrl);
            return (false, badUrl);
        }

        var baseUrl = settings.AstrBotUrl.TrimEnd('/');
        var payload = JsonSerializer.Serialize(new { umo = session.Trim(), message });

        foreach (var path in new[] { "/api/v1/im/messages", "/api/v1/im/message" })
        {
            try
            {
                var client = _httpClientFactory.CreateClient();
                client.Timeout = TimeSpan.FromSeconds(10);

                using var req = new HttpRequestMessage(HttpMethod.Post, baseUrl + path)
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json"),
                };
                req.Headers.TryAddWithoutValidation("X-API-Key", settings.AstrBotApiKey);

                using var response = await client.SendAsync(req);
                var body = await response.Content.ReadAsStringAsync();

                if ((int)response.StatusCode is 404 or 405)
                {
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("[RoomMonitor] AstrBot send to {Session} failed [{Status}]: {Body}", session, (int)response.StatusCode, Truncate(body));
                    return (false, ExplainAstrBotError((int)response.StatusCode, body, settings.AstrBotApiKey, baseUrl));
                }

                var (status, msg) = ReadEnvelope(body);
                if (string.Equals(status, "error", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning("[RoomMonitor] AstrBot rejected message to {Session}: {Message}", session, msg);
                    return (false, "AstrBot: " + msg);
                }

                return (true, "已发送");
            }
            catch (Exception ex)
            {
                _logger.LogWarning("[RoomMonitor] AstrBot send to {Session} failed: {Error}", session, ex.Message);
                return (false, ex.Message);
            }
        }

        _logger.LogWarning("[RoomMonitor] {Url} has no AstrBot message API (both paths returned 404/405).", baseUrl);
        return (false, "地址 " + baseUrl + " 上找不到 AstrBot 的消息接口。请确认填的是 AstrBot WebUI 的地址"
            + "（默认端口 6185，例如 http://127.0.0.1:6185），而且 AstrBot 是 v4.18 或更新的版本。");
    }

    /// <summary>AstrBot 的 API Key 是 "abk_" + 43 个字符, 共 47 个字符。</summary>
    internal const int AstrBotKeyLength = 47;

    /// <summary>
    ///     API Key 明显不完整时返回说明, 否则 null。AstrBot 的 Key 列表里只显示前 12 位,
    ///     完整的 Key 只在创建时显示一次, 很容易只复制到前缀。
    /// </summary>
    internal static string? CheckAstrBotKey(string? key)
    {
        var k = (key ?? "").Trim();
        if (k.StartsWith("abk_", StringComparison.Ordinal) && k.Length < AstrBotKeyLength)
        {
            return "API Key 只有 " + k.Length + " 位，不完整（完整的 AstrBot Key 是 abk_ 开头、共 " + AstrBotKeyLength
                + " 位）。AstrBot 的 Key 列表里只显示前 12 位，完整的 Key 只在创建时显示一次——请重新创建一个并复制完整内容。";
        }

        return null;
    }

    /// <summary>把 AstrBot 的鉴权失败翻译成管理员看得懂的说明。</summary>
    private static string ExplainAstrBotError(int status, string body, string? key, string baseUrl)
    {
        var (_, msg) = ReadEnvelope(body);
        var raw = $"HTTP {status}: {Truncate(body)}";

        if (status == 401 && msg.Contains("Missing", StringComparison.OrdinalIgnoreCase))
        {
            return "AstrBot 没收到 API Key，请在面板里填写。（" + raw + "）";
        }

        // 127.0.0.1 / localhost 指的是服务端所在的这台机器。AstrBot 装在别的机器上时,
        // 这里连到的是本机上别的(旧的)AstrBot, 拿那边的 Key 来当然对不上。
        var loopback = Uri.TryCreate(baseUrl, UriKind.Absolute, out var bu) && bu.IsLoopback;
        var hostHint = loopback
            ? "注意：地址 " + baseUrl + " 指的是服务端所在的这台机器本身。如果 AstrBot 装在另一台机器上，要填那台机器的 IP 或域名（如 http://AstrBot机器IP:6185），并放行它的 6185 端口；现在连到的是服务端这台机器上的另一个 AstrBot。"
            : "";

        if (status == 401)
        {
            var shape = CheckAstrBotKey(key);
            return "AstrBot 不认这个 API Key：" + (shape ?? "Key 填错了、不完整，或者已在 AstrBot 里被删除 / 过期。")
                + "请到 AstrBot WebUI 新建一个 API Key（勾选消息发送 im 权限），把创建时弹出的完整 Key 复制过来，"
                + "在面板里先清空 API Key 输入框再粘贴、保存。" + hostHint + "（" + raw + "）";
        }

        const string SidHint = "最省事的办法：在要推送的群里 @机器人 发送 #会话ID，把机器人回复的会话 ID 整段复制到「推送会话」里（一行一个），或在面板「推送会话」下方直接点「添加」。";

        if (status == 400 && msg.StartsWith("Invalid umo", StringComparison.OrdinalIgnoreCase))
        {
            return "推送会话格式不对：要填 AstrBot 的会话 ID（UMO），格式是「机器人ID:GroupMessage:群ID」三段，不能只填群号。" + SidHint + "（" + raw + "）";
        }

        if (status == 400 && msg.StartsWith("Bot not found", StringComparison.OrdinalIgnoreCase))
        {
            return "AstrBot 里没有这个机器人：会话 ID 的第一段要和 AstrBot「机器人」页面里那个机器人的 ID 一模一样（不一定是 qq_official），而且机器人要处于运行状态。"
                + "另外 QQ 官方机器人的群 ID 不是 QQ 群号，而是一串字母数字。" + SidHint + "（" + raw + "）";
        }

        if (status == 403)
        {
            return "这个 API Key 没有发消息的权限。请在 AstrBot 里给它勾选 im（消息发送）权限，或新建一个带该权限的 Key。（" + raw + "）";
        }

        return raw;
    }

    /// <summary>推送会话里格式明显不对(不是三段 UMO)的条目, 没有则 null。</summary>
    internal static string? CheckSessions(IEnumerable<string>? sessions)
    {
        var bad = (sessions ?? Enumerable.Empty<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s) && s.Trim().Split(':').Length < 3)
            .Select(s => s.Trim())
            .ToList();
        if (bad.Count == 0)
        {
            return null;
        }

        return "推送会话 " + string.Join("、", bad) + " 不是 AstrBot 的会话 ID（应为「机器人ID:GroupMessage:群ID」三段，不能只填群号）。"
            + "在要推送的群里 @机器人 发送 #会话ID，把回复的会话 ID 整段复制过来（面板「推送会话」下方也会列出发过命令的群）。";
    }

    /// <summary>
    ///     去掉误粘贴进来的接口路径(…/api/v1/im/messages 等), 只留 AstrBot 的根地址。
    /// </summary>
    internal static string NormalizeAstrBotUrl(string url)
    {
        var u = (url ?? "").Trim().TrimEnd('/');
        foreach (var tail in new[] { "/api/v1/im/messages", "/api/v1/im/message", "/api/v1" })
        {
            if (u.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
            {
                u = u[..^tail.Length].TrimEnd('/');
                break;
            }
        }

        return u;
    }

    /// <summary>
    ///     检查 AstrBot 地址有没有明显填错; 没问题返回 null, 否则返回给管理员看的说明。
    /// </summary>
    /// <remarks>
    ///     最常见的错误是把 AstrBot 插件里的 server_url(本服务端面板地址, 如 http://127.0.0.1:22023/webadmin)
    ///     填到了这里 —— 那样服务端是在给自己发请求, 只会得到 404。
    /// </remarks>
    internal string? CheckAstrBotUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "AstrBot 地址格式不对，应类似 http://127.0.0.1:6185（要带 http:// 或 https://）。";
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        var isPanelPath = _panelPrefix.Length > 1
            && (path.Equals(_panelPrefix, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(_panelPrefix + "/", StringComparison.OrdinalIgnoreCase));
        var host = uri.Host.Trim('[', ']');
        var isLocalHost = uri.IsLoopback || host == "0.0.0.0" || host == "::";
        var isOwnPort = isLocalHost && uri.Port == _httpPort;

        if (isPanelPath || isOwnPort)
        {
            return "AstrBot 地址填成了本服务端（Fmpostor）的地址 " + url.Trim() + "。这里要填 AstrBot WebUI 的地址"
                + "（默认端口 6185，例如 http://127.0.0.1:6185）；带 " + _panelPrefix + " 的本服务端地址是填在 AstrBot 插件的 server_url 里的。";
        }

        return null;
    }

    private static (string? Status, string Message) ReadEnvelope(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            var msg = root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? "" : "";
            return (status, msg);
        }
        catch (JsonException)
        {
            return (null, "");
        }
    }

    private static string Truncate(string s, int max = 200) => s.Length <= max ? s : s[..max] + "...";

    // ========== In-game ==========

    [EventListener]
    public ValueTask OnGameCreated(IGameCreatedEvent e)
    {
        e.Game.Items[BroadcastEnabledKey] = true;
        return default;
    }

    [EventListener]
    public async ValueTask OnPlayerChat(IPlayerChatEvent e)
    {
        // 命令以 # 开头：#m / #m 备注 / #m on / #m off。/cdj send [备注] 与 #m [备注] 相同。
        var message = ChatCommands.Canonical(e.Message);
        if (message == null)
        {
            return;
        }

        if (ChatCommands.IsCdj(message))
        {
            var rest = message[4..].Trim();
            if (rest.Equals("send", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("send ", StringComparison.OrdinalIgnoreCase))
            {
                message = ("/m " + rest[4..].Trim()).TrimEnd();
            }
            else
            {
                e.IsCancelled = true;
                if (e.PlayerControl != null)
                {
                    await e.PlayerControl.SendChatToPlayerAsync("用法：/cdj send [备注]（房主把房间推送到 QQ 群）", e.PlayerControl);
                }

                return;
            }
        }

        // /m：推送房间报告；/m <内容>：推送房间报告，并在本房间条目下附带一次性备注（发送后清除）。
        if (message == "/m" || (message.StartsWith("/m ", StringComparison.Ordinal) && message != "/m on" && message != "/m off"))
        {
            if (!e.ClientPlayer.IsHost)
            {
                return;
            }

            e.IsCancelled = true;
            var senderName = e.ClientPlayer.Client.Name ?? "未知";
            var remark = message == "/m" ? "" : message[3..].Trim();
            if (remark.Length > 0)
            {
                e.Game.Items[RoomRemarkKey] = remark;
            }

            var monitorSettings = GetSettings();
            var delivered = 0;
            if (monitorSettings.Enabled)
            {
                var push = BuildRoomStatusMessage(monitorSettings, _gameManager.Games);
                var statContent = remark.Length > 0 ? "备注：" + remark : "房间报告";
                foreach (var session in monitorSettings.TargetSessions)
                {
                    var (ok, _) = await SendToSessionAsync(monitorSettings, session, push);
                    if (ok)
                    {
                        delivered++;
                        _adminStats.RecordBroadcast("game", 0, 0, e.ClientPlayer.Client.FriendCode ?? "", senderName, statContent);
                    }
                }
            }

            if (e.PlayerControl != null)
            {
                await e.PlayerControl.SendChatToPlayerAsync(
                    delivered > 0 ? $"已推送到 {delivered} 个QQ群。" : "推送失败：QQ 广播未启用或没有可用的群。",
                    e.PlayerControl);
            }

            _logger.LogInformation("[RoomMonitor] Host {Host} pushed /m to {Count} sessions in {Code}.",
                senderName, delivered, e.Game.Code);
            return;
        }

        if (message != "/m off" && message != "/m on")
        {
            return;
        }

        if (!e.ClientPlayer.IsHost)
        {
            return;
        }

        var game = e.Game;
        var isOn = message == "/m on";
        game.Items[BroadcastEnabledKey] = isOn;
        e.IsCancelled = true;

        if (e.PlayerControl != null)
        {
            await e.PlayerControl.SendChatToPlayerAsync(
                isOn
                    ? "您已开启广播，您的房间将会被BOT公开到QQ群。如需关闭请输入 #m off"
                    : "您已关闭广播，您的房间不会被BOT公开到QQ群。如需重新开启请输入 #m on",
                e.PlayerControl);
        }

        _logger.LogInformation("[RoomMonitor] Host {Host} {Action} broadcast in {Code}.",
            e.ClientPlayer.Client.Name, isOn ? "enabled" : "disabled", game.Code);
    }

    public static bool IsBroadcastEnabled(IGame game)
    {
        return game.Items.TryGetValue(BroadcastEnabledKey, out var val) ? val is true : true;
    }

    // ========== 订阅功能 ==========

    private void LoadSubs()
    {
        try
        {
            if (File.Exists(_subsFile))
            {
                var data = JsonSerializer.Deserialize<Dictionary<string, List<RoomSubscription>>>(File.ReadAllText(_subsFile), JsonOptions);
                if (data != null)
                {
                    var normalized = new Dictionary<string, List<RoomSubscription>>(StringComparer.OrdinalIgnoreCase);
                    foreach (var (key, list) in data)
                    {
                        var code = (key ?? "").Trim().ToUpperInvariant();
                        if (code.Length == 0 || list == null || list.Count == 0)
                        {
                            continue;
                        }

                        if (!normalized.TryGetValue(code, out var target))
                        {
                            target = new List<RoomSubscription>();
                            normalized[code] = target;
                        }

                        foreach (var sub in list)
                        {
                            if (sub == null)
                            {
                                continue;
                            }

                            var sess = (sub.Session ?? "").Trim();
                            var sid = (sub.SenderId ?? "").Trim();
                            if (sess.Length == 0)
                            {
                                continue;
                            }

                            if (!target.Any(s => s.Session == sess && s.SenderId == sid))
                            {
                                target.Add(new RoomSubscription
                                {
                                    Session = sess,
                                    SenderId = sid,
                                    SenderName = (sub.SenderName ?? "").Trim(),
                                });
                            }
                        }

                        if (target.Count == 0)
                        {
                            normalized.Remove(code);
                        }
                    }

                    lock (_subsLock)
                    {
                        _subs = normalized;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[RoomMonitor] Failed to load subscriptions.");
        }
    }

    private void SaveSubs()
    {
        try
        {
            File.WriteAllText(_subsFile, JsonSerializer.Serialize(_subs, JsonOptions));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[RoomMonitor] Failed to save subscriptions.");
        }
    }

    private void PruneStaleSubscriptions()
    {
        var activeCodes = _gameManager.Games
            .Where(g => g.GameState != GameStates.Destroyed)
            .Select(g => g.Code.ToString())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        lock (_subsLock)
        {
            var stale = _subs.Keys.Where(k => !activeCodes.Contains(k)).ToList();
            if (stale.Count == 0)
            {
                return;
            }

            foreach (var code in stale)
            {
                _subs.Remove(code);
            }

            SaveSubs();
            _logger.LogInformation("[RoomMonitor] Pruned {Count} stale room subscription(s).", stale.Count);
        }
    }

    private static bool IsRoomCode(string roomCode) => System.Text.RegularExpressions.Regex.IsMatch(roomCode, "^[A-Z]{4,10}$");

    private string Subscribe(string session, string senderId, string senderName, string roomCode, string format, QqCommandSet cmds)
    {
        roomCode = (roomCode ?? "").Trim().ToUpperInvariant();
        session = (session ?? "").Trim();
        senderId = (senderId ?? "").Trim();
        senderName = (senderName ?? "").Trim();

        if (!IsRoomCode(roomCode))
        {
            return QqMessages.SubscribeBadCode(format, cmds.Subscribe[0]);
        }

        if (string.IsNullOrWhiteSpace(session))
        {
            return QqMessages.SubscribeNoSession(format);
        }

        var game = _gameManager.Games.FirstOrDefault(g =>
            g.GameState != GameStates.Destroyed
            && string.Equals(g.Code.ToString(), roomCode, StringComparison.OrdinalIgnoreCase));
        if (game == null)
        {
            return QqMessages.SubscribeRoomNotFound(format, roomCode, cmds.Status[0]);
        }

        roomCode = game.Code.ToString();
        var already = false;

        lock (_subsLock)
        {
            if (!_subs.TryGetValue(roomCode, out var list))
            {
                list = new List<RoomSubscription>();
                _subs[roomCode] = list;
            }

            if (!list.Any(s => s.Session == session && s.SenderId == senderId))
            {
                list.Add(new RoomSubscription { Session = session, SenderId = senderId, SenderName = senderName });
                SaveSubs();
            }
            else
            {
                already = true;
            }
        }

        _adminStats.RecordBroadcast("qq", 0, 0, "", senderName, "订阅 " + roomCode);
        _logger.LogInformation("[RoomMonitor] {Sender} subscribed to {Code} from {Session}.", senderName, roomCode, session);
        return QqMessages.Subscribed(format, roomCode, already, cmds.Unsubscribe[0]);
    }

    private string Unsubscribe(string session, string senderId, string senderName, string roomCode, string format, QqCommandSet cmds)
    {
        roomCode = (roomCode ?? "").Trim().ToUpperInvariant();
        session = (session ?? "").Trim();
        senderId = (senderId ?? "").Trim();
        senderName = (senderName ?? "").Trim();

        if (!IsRoomCode(roomCode))
        {
            return QqMessages.UnsubscribeBadCode(format, cmds.Unsubscribe[0]);
        }

        bool removed;
        lock (_subsLock)
        {
            removed = _subs.TryGetValue(roomCode, out var list)
                      && list.RemoveAll(s => s.Session == session && s.SenderId == senderId) > 0;
            if (removed)
            {
                if (list!.Count == 0)
                {
                    _subs.Remove(roomCode);
                }

                SaveSubs();
            }
        }

        _adminStats.RecordBroadcast("qq", 0, 0, "", senderName, "退订 " + roomCode);
        return QqMessages.Unsubscribed(format, roomCode, removed);
    }

    [EventListener]
    public void OnGameDestroyed(IGameDestroyedEvent e)
    {
        var code = e.Game.Code.ToString();
        lock (_subsLock)
        {
            if (_subs.Remove(code))
            {
                SaveSubs();
                _logger.LogInformation("[RoomMonitor] Cleared subscriptions for destroyed room {Code}.", code);
            }
        }
    }

    /// <remarks>
    ///     游戏结束时, 把提醒发回每个订阅者订阅时所在的会话(同一会话的多人合并成一条)。
    ///     这是主动消息: QQ 官方机器人需要群主在群设置里打开"机器人主动在群聊内发言"才能收到。
    /// </remarks>
    [EventListener]
    public async ValueTask OnGameEnded(IGameEndedEvent e)
    {
        var code = e.Game.Code.ToString();
        List<RoomSubscription> targets;
        lock (_subsLock)
        {
            if (!_subs.TryGetValue(code, out var list) || list.Count == 0)
            {
                return;
            }

            targets = list.ToList();
        }

        var settings = GetSettings();
        if (!settings.Enabled)
        {
            return;
        }

        var ok = 0;
        foreach (var group in targets.GroupBy(t => t.Session))
        {
            var names = group
                .Select(t => !string.IsNullOrWhiteSpace(t.SenderName) ? t.SenderName
                    : !string.IsNullOrWhiteSpace(t.SenderId) ? t.SenderId
                    : "订阅者")
                .Distinct();
            var message = QqMessages.GameEnded(settings.MessageFormat, code, names);
            var (sent, _) = await SendToSessionAsync(settings, group.Key, message);
            if (sent)
            {
                ok += group.Count();
            }
        }

        _logger.LogInformation("[RoomMonitor] Game {Code} ended; notified {Ok}/{Count} subscribers.", code, ok, targets.Count);
    }
}
