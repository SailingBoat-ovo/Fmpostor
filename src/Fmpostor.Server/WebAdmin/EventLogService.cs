using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Player;
using Fmpostor.Api.Games;
using Fmpostor.Api.Innersloth.Customization;
using Fmpostor.Api.Net;
using Microsoft.Extensions.Logging;

namespace Fmpostor.Server.WebAdmin;

/// <summary>
///     The three panel logs, each stored as daily JSONL files in its own folder:
///     <c>logs/players</c> (join / leave), <c>logs/rooms</c> (created / started /
///     ended / closed) and <c>logs/chat</c> (every chat line, including commands and
///     blocked messages). Every record carries a full snapshot of the players and
///     the room it involves, taken at the moment of the event.
/// </summary>
/// <remarks>
///     写入走内存缓冲, 每 2 秒批量追加到当天文件, 不在游戏包处理线程上做磁盘 I/O。
///     文件名按服务器本地日期(yyyy-MM-dd.jsonl), 每行一条, 可以直接用文本工具查看。
/// </remarks>
public sealed class EventLogService : IEventListener, IDisposable
{
    public const string PlayersKind = "players";
    public const string RoomsKind = "rooms";
    public const string ChatKind = "chat";

    public static readonly string[] Kinds = { PlayersKind, RoomsKind, ChatKind };

    internal const string LeaveReasonKey = "fmp.leaveReason";
    internal const string DisconnectRequestKey = "fmp.disconnectRequest";
    private const string RoomCreatedKey = "fmp.roomCreatedAt";
    private const string RoomStartedKey = "fmp.roomStartedAt";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly ILogger<EventLogService> _logger;
    private readonly GameTrackerService _tracker;
    private readonly string _root;
    private readonly ConcurrentQueue<(string Kind, DateTimeOffset Time, object Record)> _pending = new();
    private readonly ConcurrentDictionary<(string Code, int ClientId), Session> _sessions = new();
    private readonly ConditionalWeakTable<IPlayerChatEvent, ChatMark> _chatMarks = new();
    private readonly object _flushLock = new();
    private readonly Timer _flushTimer;

    private sealed class Session
    {
        public DateTimeOffset JoinedAt { get; init; }

        public IClientPlayer Player { get; init; } = null!;

        public PlayerSnapshot Last { get; set; } = new();
    }

    private sealed class ChatMark
    {
        public string Kind { get; init; } = "";

        public string? Detail { get; init; }
    }

    public EventLogService(ILogger<EventLogService> logger, GameTrackerService tracker)
    {
        _logger = logger;
        _tracker = tracker;
        _root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs");
        foreach (var kind in Kinds)
        {
            Directory.CreateDirectory(Path.Combine(_root, kind));
        }

        _flushTimer = new Timer(_ => Flush(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public string RootDirectory => _root;

    // ========== Player join / leave ==========

    [EventListener(EventPriority.Lowest)]
    public void OnPlayerJoined(IGamePlayerJoinedEvent e)
    {
        Safe(() =>
        {
            var now = DateTimeOffset.Now;
            var snapshot = SnapshotPlayer(e.Player);
            _sessions[(e.Game.Code.Code, e.Player.Client.Id)] = new Session { JoinedAt = now, Player = e.Player, Last = snapshot };
            Enqueue(PlayersKind, now, new PlayerRecord
            {
                Time = now,
                Event = "join",
                Room = SnapshotRoom(e.Game, false),
                Player = snapshot,
            });
        });
    }

    /// <summary>A banned player was refused at the door; recorded as a player event.</summary>
    public void LogJoinRefused(IGame game, IClientPlayer player, string reason)
    {
        Safe(() =>
        {
            var now = DateTimeOffset.Now;
            Enqueue(PlayersKind, now, new PlayerRecord
            {
                Time = now,
                Event = "refused",
                Reason = "banned",
                ReasonText = "封禁玩家被拒绝进入：" + reason,
                Room = SnapshotRoom(game, false),
                Player = SnapshotPlayer(player),
            });
        });
    }

    [EventListener(EventPriority.Monitor)]
    public void OnPlayerLeft(IGamePlayerLeftEvent e)
    {
        Safe(() =>
        {
            var key = (e.Game.Code.Code, e.Player.Client.Id);
            _sessions.TryRemove(key, out var session);
            WriteLeave(e.Game, e.Player, session, e.IsBan, null);
        });
    }

    private void WriteLeave(IGame game, IClientPlayer player, Session? session, bool isBan, string? fallbackReason)
    {
        var now = DateTimeOffset.Now;
        PlayerSnapshot snapshot;
        try
        {
            snapshot = SnapshotPlayer(player);
            if (session != null && string.IsNullOrEmpty(snapshot.Color) && !string.IsNullOrEmpty(session.Last.Color))
            {
                // The body can already be gone; keep the appearance seen earlier.
                snapshot = MergeAppearance(snapshot, session.Last);
            }
        }
        catch
        {
            snapshot = session?.Last ?? new PlayerSnapshot();
        }

        var (reason, reasonText) = DescribeLeave(player.Client, isBan, fallbackReason);
        Enqueue(PlayersKind, now, new PlayerRecord
        {
            Time = now,
            Event = "leave",
            Reason = reason,
            ReasonText = reasonText,
            SessionSeconds = session == null ? null : (int)Math.Max(0, (now - session.JoinedAt).TotalSeconds),
            JoinedAt = session?.JoinedAt,
            Room = SnapshotRoom(game, false),
            Player = snapshot,
        });
    }

    private static (string Reason, string Text) DescribeLeave(IClient client, bool isBan, string? fallback)
    {
        if (isBan)
        {
            return ("banned", "被封禁移出房间");
        }

        client.Items.TryGetValue(DisconnectRequestKey, out var request);
        client.Items.TryGetValue(LeaveReasonKey, out var leave);
        var requestText = request as string;
        var leaveText = leave as string ?? "";

        if (!string.IsNullOrEmpty(requestText))
        {
            return ("server", "服务器断开连接：" + requestText);
        }

        if (leaveText.Length == 0)
        {
            return fallback == null ? ("unknown", "离开") : ("room_closed", fallback);
        }

        var parts = leaveText.Split('|');
        var code = parts[0];
        var voluntary = parts.Contains("voluntary");
        var server = parts.Contains("server");
        return code switch
        {
            "ExitGame" when voluntary => ("exit", "主动退出"),
            "ExitGame" => ("exit", "退出（重连位置到期或被替换）"),
            "Error" => ("network", "网络断开（超时 / 丢包 / 客户端崩溃）"),
            "Hacking" => ("anticheat", "反作弊移出"),
            "Kicked" when server => ("kicked", "被踢出（房主 / 管理员）"),
            "Banned" when server => ("banned", "被封禁（房主 / 管理员）"),
            _ => (code.ToLowerInvariant(), code + (server ? "（服务器 / 房主发起）" : "")),
        };
    }

    // ========== Rooms ==========

    [EventListener(EventPriority.Lowest)]
    public void OnGameCreated(IGameCreatedEvent e)
    {
        Safe(() =>
        {
            var now = DateTimeOffset.Now;
            e.Game.Items[RoomCreatedKey] = now;
            Enqueue(RoomsKind, now, new RoomRecord { Time = now, Event = "created", Room = SnapshotRoom(e.Game, true) });
        });
    }

    [EventListener(EventPriority.Monitor)]
    public void OnGameStarted(IGameStartedEvent e)
    {
        Safe(() =>
        {
            var now = DateTimeOffset.Now;
            e.Game.Items[RoomStartedKey] = now;
            var room = SnapshotRoom(e.Game, true);
            RefreshSessions(e.Game, room);
            Enqueue(RoomsKind, now, new RoomRecord { Time = now, Event = "started", Room = room });
        });
    }

    [EventListener(EventPriority.Monitor)]
    public void OnGameEnded(IGameEndedEvent e)
    {
        Safe(() =>
        {
            var now = DateTimeOffset.Now;
            int? duration = e.Game.Items.TryGetValue(RoomStartedKey, out var started) && started is DateTimeOffset s
                ? (int)Math.Max(0, (now - s).TotalSeconds)
                : null;
            var reason = e.GameOverReason.ToString();
            var room = SnapshotRoom(e.Game, true);
            RefreshSessions(e.Game, room);
            Enqueue(RoomsKind, now, new RoomRecord
            {
                Time = now,
                Event = "ended",
                Reason = reason,
                ReasonText = DescribeGameOver(reason),
                Winner = reason.StartsWith("Crewmate", StringComparison.Ordinal) ? "crewmates"
                    : reason.StartsWith("Impostor", StringComparison.Ordinal) ? "impostors"
                    : null,
                DurationSeconds = duration,
                Room = room,
            });
        });
    }

    [EventListener(EventPriority.Lowest)]
    public void OnGameDestroyed(IGameDestroyedEvent e)
    {
        Safe(() =>
        {
            var now = DateTimeOffset.Now;
            var code = e.Game.Code.Code;

            // The last player of a room never gets a "left" event: the room is removed
            // first. Close those sessions here so every join has a matching leave.
            foreach (var key in _sessions.Keys.Where(k => k.Code == code).ToList())
            {
                if (_sessions.TryRemove(key, out var session))
                {
                    WriteLeave(e.Game, session.Player, session, false, "房间关闭（最后一名玩家离开）");
                }
            }

            int? lifetime = e.Game.Items.TryGetValue(RoomCreatedKey, out var created) && created is DateTimeOffset c
                ? (int)Math.Max(0, (now - c).TotalSeconds)
                : null;
            Enqueue(RoomsKind, now, new RoomRecord { Time = now, Event = "closed", DurationSeconds = lifetime, Room = SnapshotRoom(e.Game, true) });
        });
    }

    private static string DescribeGameOver(string reason) => reason switch
    {
        "CrewmatesByVote" => "船员投票获胜",
        "CrewmatesByTask" => "船员完成任务获胜",
        "ImpostorsByVote" => "内鬼投票获胜",
        "ImpostorsByKill" => "内鬼击杀获胜",
        "ImpostorsBySabotage" => "内鬼破坏获胜",
        "ImpostorDisconnect" => "内鬼断线，船员获胜",
        "CrewmateDisconnect" => "船员断线，内鬼获胜",
        "HideAndSeek_CrewmatesByTimer" => "躲猫猫：船员坚持到时间结束",
        "HideAndSeek_ImpostorsByKills" => "躲猫猫：内鬼抓完所有人",
        _ => reason,
    };

    // ========== Chat ==========

    /// <summary>Lets the chat handler label a message (server broadcast, blocked word, report input).</summary>
    public void MarkChat(IPlayerChatEvent e, string kind, string? detail = null)
    {
        try
        {
            _chatMarks.AddOrUpdate(e, new ChatMark { Kind = kind, Detail = detail });
        }
        catch
        {
            // Labelling is best effort.
        }
    }

    /// <summary>
    ///     Runs after every other chat handler, including the ones that cancel the
    ///     message, so commands and blocked messages are recorded too.
    /// </summary>
    [EventListener(EventPriority.Lowest, IgnoreCancelled = true)]
    public void OnPlayerChat(IPlayerChatEvent e)
    {
        Safe(() =>
        {
            var now = DateTimeOffset.Now;
            var message = e.Message ?? string.Empty;
            _chatMarks.TryGetValue(e, out var mark);

            string kind;
            if (mark != null)
            {
                kind = mark.Kind;
            }
            else if (ChatCommands.Canonical(message) != null)
            {
                kind = "command";
            }
            else if (e.IsCancelled)
            {
                kind = "intercepted";
            }
            else
            {
                kind = "player";
            }

            var sender = SnapshotPlayer(e.ClientPlayer);
            if (_sessions.TryGetValue((e.Game.Code.Code, e.ClientPlayer.Client.Id), out var session))
            {
                session.Last = sender;
            }

            Enqueue(ChatKind, now, new ChatRecord
            {
                Time = now,
                Kind = kind,
                Detail = mark?.Detail,
                Cancelled = e.IsCancelled,
                Message = message,
                SenderName = kind == "server" ? "[服务器]" : sender.Name,
                Room = SnapshotRoom(e.Game, false),
                Player = kind == "server" ? null : sender,
            });
        });
    }

    /// <summary>Messages sent from the panel (public to a room, or private to players).</summary>
    public void LogPanelChat(IGame game, string kind, string message, string senderName, IEnumerable<IClientPlayer>? targets)
    {
        Safe(() =>
        {
            var now = DateTimeOffset.Now;
            Enqueue(ChatKind, now, new ChatRecord
            {
                Time = now,
                Kind = kind,
                Message = message,
                SenderName = senderName,
                Room = SnapshotRoom(game, false),
                Targets = targets?.Select(SnapshotPlayer).ToList(),
            });
        });
    }

    /// <summary>Most recent chat lines, used as AI analysis context.</summary>
    public List<string> RecentChatLines(int limit)
    {
        Flush();
        var result = new List<string>();
        foreach (var date in ListDates(ChatKind).Take(2))
        {
            foreach (var line in ReadLinesBackward(FilePath(ChatKind, date)))
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    var time = root.TryGetProperty("time", out var t) && t.TryGetDateTimeOffset(out var dt) ? dt.ToString("MM-dd HH:mm:ss") : "";
                    var room = root.TryGetProperty("room", out var r) && r.TryGetProperty("code", out var rc) ? rc.GetString() : "";
                    var who = root.TryGetProperty("senderName", out var s) ? s.GetString() : "";
                    var msg = root.TryGetProperty("message", out var m) ? m.GetString() : "";
                    result.Add($"{time} [{room}] {who}: {msg}");
                }
                catch
                {
                    // Skip a torn line.
                }

                if (result.Count >= limit)
                {
                    break;
                }
            }

            if (result.Count >= limit)
            {
                break;
            }
        }

        result.Reverse();
        return result;
    }

    // ========== Query ==========

    public sealed class Query
    {
        public string Kind { get; set; } = PlayersKind;

        public string? Date { get; set; }

        public string? Room { get; set; }

        public string? Player { get; set; }

        public string? Text { get; set; }

        public string? Event { get; set; }

        public DateTimeOffset? After { get; set; }

        public int Limit { get; set; } = 200;
    }

    public List<string> ListDates(string kind)
    {
        var dir = Path.Combine(_root, kind);
        if (!Directory.Exists(dir))
        {
            return new List<string>();
        }

        return Directory.GetFiles(dir, "*.jsonl")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(n => n != null && DateOnly.TryParseExact(n, "yyyy-MM-dd", out _))
            .Select(n => n!)
            .OrderByDescending(n => n, StringComparer.Ordinal)
            .ToList();
    }

    public string? ResolveFile(string kind, string? date)
    {
        if (!Kinds.Contains(kind))
        {
            return null;
        }

        var day = string.IsNullOrWhiteSpace(date) ? DateTime.Now.ToString("yyyy-MM-dd") : date.Trim();
        if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", out _))
        {
            return null;
        }

        return FilePath(kind, day);
    }

    /// <summary>Newest first. Reads the day file backwards and stops once enough records matched.</summary>
    public List<JsonElement> Search(Query q)
    {
        Flush();
        var result = new List<JsonElement>();
        var path = ResolveFile(q.Kind, q.Date);
        if (path == null || !File.Exists(path))
        {
            return result;
        }

        var limit = Math.Clamp(q.Limit, 1, 2000);
        var room = q.Room?.Trim();
        var player = q.Player?.Trim();
        var text = q.Text?.Trim();
        var events = string.IsNullOrWhiteSpace(q.Event)
            ? null
            : q.Event.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var line in ReadLinesBackward(path))
        {
            // Cheap text pre-checks on the raw line before parsing.
            if (!string.IsNullOrEmpty(player) && line.IndexOf(player, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(text) && line.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(room) && line.IndexOf(room, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            JsonElement root;
            try
            {
                using var doc = JsonDocument.Parse(line);
                root = doc.RootElement.Clone();
            }
            catch
            {
                continue;
            }

            if (q.After is { } after
                && root.TryGetProperty("time", out var timeEl)
                && timeEl.TryGetDateTimeOffset(out var time)
                && time <= after)
            {
                // Lines are in time order: everything further back is older still.
                break;
            }

            if (events != null)
            {
                var ev = root.TryGetProperty("event", out var e1) ? e1.GetString()
                    : root.TryGetProperty("kind", out var k1) ? k1.GetString() : null;
                if (ev == null || !events.Contains(ev))
                {
                    continue;
                }
            }

            if (!string.IsNullOrEmpty(room)
                && !(root.TryGetProperty("room", out var r) && r.TryGetProperty("code", out var rc)
                     && string.Equals(rc.GetString(), room, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(player) && !MatchesPlayer(root, player))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(text) && q.Kind == ChatKind
                && !(root.TryGetProperty("message", out var m) && (m.GetString() ?? "").Contains(text, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            result.Add(root);
            if (result.Count >= limit)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>Room codes seen in a day's chat log, newest activity first (for the chat viewer).</summary>
    public List<object> ChatRooms(string? date)
    {
        Flush();
        var path = ResolveFile(ChatKind, date);
        var seen = new Dictionary<string, (DateTimeOffset Last, int Count)>(StringComparer.OrdinalIgnoreCase);
        if (path != null && File.Exists(path))
        {
            foreach (var line in ReadLinesBackward(path))
            {
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (!root.TryGetProperty("room", out var r) || !r.TryGetProperty("code", out var rc))
                    {
                        continue;
                    }

                    var code = rc.GetString() ?? "";
                    var time = root.TryGetProperty("time", out var t) && t.TryGetDateTimeOffset(out var dt) ? dt : DateTimeOffset.MinValue;
                    seen[code] = seen.TryGetValue(code, out var prev) ? (prev.Last > time ? prev.Last : time, prev.Count + 1) : (time, 1);
                }
                catch
                {
                    // Skip a torn line.
                }
            }
        }

        return seen.OrderByDescending(kv => kv.Value.Last)
            .Select(kv => (object)new { code = kv.Key, last = kv.Value.Last, count = kv.Value.Count })
            .ToList();
    }

    private static bool MatchesPlayer(JsonElement root, string key)
    {
        static bool Match(JsonElement p, string k)
        {
            if (p.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var field in new[] { "name", "clientName", "friendCode", "puid", "fid", "ip" })
            {
                if (p.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String
                    && (v.GetString() ?? "").Contains(k, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        if (root.TryGetProperty("player", out var player) && Match(player, key))
        {
            return true;
        }

        if (root.TryGetProperty("targets", out var targets) && targets.ValueKind == JsonValueKind.Array
            && targets.EnumerateArray().Any(t => Match(t, key)))
        {
            return true;
        }

        return root.TryGetProperty("room", out var room)
               && room.TryGetProperty("players", out var players)
               && players.ValueKind == JsonValueKind.Array
               && players.EnumerateArray().Any(t => Match(t, key));
    }

    // ========== Snapshots ==========

    public sealed class PlayerSnapshot
    {
        public int ClientId { get; set; }

        public string Name { get; set; } = "";

        public string ClientName { get; set; } = "";

        public string FriendCode { get; set; } = "";

        public string Puid { get; set; } = "";

        public string Fid { get; set; } = "";

        public string Ip { get; set; } = "";

        public int Port { get; set; }

        public int? DeltaPort { get; set; }

        public int ServerPort { get; set; }

        public string Platform { get; set; } = "";

        public string PlatformName { get; set; } = "";

        public string GameVersion { get; set; } = "";

        public string Language { get; set; } = "";

        public string ChatMode { get; set; } = "";

        public bool IsHost { get; set; }

        public string Limbo { get; set; } = "";

        public bool Connected { get; set; }

        public int PingMs { get; set; }

        public List<string>? Mods { get; set; }

        public string? Color { get; set; }

        public string? Hat { get; set; }

        public string? Skin { get; set; }

        public string? Visor { get; set; }

        public string? Pet { get; set; }

        public string? NamePlate { get; set; }

        public uint? Level { get; set; }

        public string? Role { get; set; }

        public bool? IsImpostor { get; set; }

        public bool? IsDead { get; set; }

        public int? Tasks { get; set; }

        public int? TasksDone { get; set; }
    }

    public sealed class RoomSnapshot
    {
        public string Code { get; set; } = "";

        public string State { get; set; } = "";

        public bool IsPublic { get; set; }

        public int HostClientId { get; set; }

        public string HostName { get; set; } = "";

        public string HostFriendCode { get; set; } = "";

        public int PlayerCount { get; set; }

        public int MaxPlayers { get; set; }

        public string Map { get; set; } = "";

        public int Impostors { get; set; }

        public string GameMode { get; set; } = "";

        public string Language { get; set; } = "";

        public bool HostAuthority { get; set; }

        public string? ModGuid { get; set; }

        public string? DisplayName { get; set; }

        public List<PlayerSnapshot>? Players { get; set; }
    }

    private sealed class PlayerRecord
    {
        public DateTimeOffset Time { get; set; }

        public string Event { get; set; } = "";

        public string? Reason { get; set; }

        public string? ReasonText { get; set; }

        public DateTimeOffset? JoinedAt { get; set; }

        public int? SessionSeconds { get; set; }

        public RoomSnapshot Room { get; set; } = new();

        public PlayerSnapshot Player { get; set; } = new();
    }

    private sealed class RoomRecord
    {
        public DateTimeOffset Time { get; set; }

        public string Event { get; set; } = "";

        public string? Reason { get; set; }

        public string? ReasonText { get; set; }

        public string? Winner { get; set; }

        public int? DurationSeconds { get; set; }

        public RoomSnapshot Room { get; set; } = new();
    }

    private sealed class ChatRecord
    {
        public DateTimeOffset Time { get; set; }

        public string Kind { get; set; } = "";

        public string? Detail { get; set; }

        public bool Cancelled { get; set; }

        public string SenderName { get; set; } = "";

        public string Message { get; set; } = "";

        public RoomSnapshot Room { get; set; } = new();

        public PlayerSnapshot? Player { get; set; }

        public List<PlayerSnapshot>? Targets { get; set; }
    }

    public PlayerSnapshot SnapshotPlayer(IClientPlayer p)
    {
        var client = p.Client;
        var endpoint = client.Connection?.EndPoint;
        var info = p.Character?.PlayerInfo;
        var snapshot = new PlayerSnapshot
        {
            ClientId = client.Id,
            Name = string.IsNullOrWhiteSpace(info?.PlayerName) ? client.Name ?? "" : info!.PlayerName,
            ClientName = client.Name ?? "",
            FriendCode = client.FriendCode ?? "",
            Puid = client.Puid ?? client.ProductUserId ?? "",
            Fid = client.Items.TryGetValue("Fid", out var fid) ? fid?.ToString() ?? "" : "",
            Ip = endpoint?.Address?.ToString() ?? "",
            Port = endpoint?.Port ?? 0,
            DeltaPort = GameTrackerService.DeltaPortOf(client) is var dp && dp > 0 ? dp : null,
            ServerPort = _tracker.ServerPortOf(client),
            Platform = GameTrackerService.FormatPlatform(client.PlatformSpecificData),
            PlatformName = client.PlatformSpecificData?.PlatformName ?? "",
            GameVersion = GameTrackerService.FormatGameVersion(client.GameVersion),
            Language = client.Language.ToString(),
            ChatMode = client.ChatMode.ToString(),
            IsHost = p.IsHost,
            Limbo = p.Limbo.ToString(),
            Connected = client.Connection?.IsConnected ?? false,
        };

        try
        {
            // 后台事件快照只读取已有延迟缓存, 不主动启动 Hazel RTT 探测循环。
            snapshot.PingMs = _tracker.ConnectionPing(p, startProbe: false);
        }
        catch
        {
            // Ping is optional.
        }

        try
        {
            var mods = ReactorModService.FormatMods(client);
            snapshot.Mods = mods.Count > 0 ? mods : null;
        }
        catch
        {
            // Mods are optional.
        }

        if (info != null)
        {
            try
            {
                PlayerOutfit? outfit = null;
                if (info.Outfits.TryGetValue(PlayerOutfitType.Default, out var o))
                {
                    outfit = o;
                }

                if (outfit != null)
                {
                    snapshot.Color = outfit.Color.ToString();
                    snapshot.Hat = outfit.HatId;
                    snapshot.Skin = outfit.SkinId;
                    snapshot.Visor = outfit.VisorId;
                    snapshot.Pet = outfit.PetId;
                    snapshot.NamePlate = outfit.NamePlateId;
                }

                snapshot.Level = info.PlayerLevel;
                snapshot.Role = info.RoleType?.ToString();
                snapshot.IsImpostor = info.IsImpostor;
                snapshot.IsDead = info.IsDead;
                var tasks = info.Tasks?.ToList();
                if (tasks is { Count: > 0 })
                {
                    snapshot.Tasks = tasks.Count;
                    snapshot.TasksDone = tasks.Count(t => t.Complete);
                }
            }
            catch
            {
                // Character data can change under us; keep what was read.
            }
        }

        return snapshot;
    }

    private static PlayerSnapshot MergeAppearance(PlayerSnapshot now, PlayerSnapshot earlier)
    {
        now.Color ??= earlier.Color;
        now.Hat ??= earlier.Hat;
        now.Skin ??= earlier.Skin;
        now.Visor ??= earlier.Visor;
        now.Pet ??= earlier.Pet;
        now.NamePlate ??= earlier.NamePlate;
        now.Level ??= earlier.Level;
        now.Role ??= earlier.Role;
        now.IsImpostor ??= earlier.IsImpostor;
        now.IsDead ??= earlier.IsDead;
        now.Tasks ??= earlier.Tasks;
        now.TasksDone ??= earlier.TasksDone;
        if (string.IsNullOrEmpty(now.Name))
        {
            now.Name = earlier.Name;
        }

        return now;
    }

    public RoomSnapshot SnapshotRoom(IGame game, bool withPlayers)
    {
        var host = game.Host;
        var room = new RoomSnapshot
        {
            Code = game.Code.Code,
            State = game.GameState.ToString(),
            IsPublic = game.IsPublic,
            HostClientId = game.HostId,
            HostName = host?.Character?.PlayerInfo?.PlayerName is { Length: > 0 } hn ? hn : host?.Client.Name ?? "",
            HostFriendCode = host?.Client.FriendCode ?? "",
            PlayerCount = game.PlayerCount,
            HostAuthority = game.IsHostAuthoritive,
            ModGuid = game.ModGuid?.ToString(),
            DisplayName = game.DisplayName,
        };

        try
        {
            var options = game.Options;
            room.MaxPlayers = options.MaxPlayers;
            room.Map = options.Map.ToString();
            room.Impostors = options.NumImpostors;
            room.GameMode = options.GameMode.ToString();
            room.Language = options.Keywords.ToString();
        }
        catch
        {
            // Options are not always readable (e.g. while a room is being created).
        }

        if (withPlayers)
        {
            room.Players = new List<PlayerSnapshot>();
            foreach (var p in game.Players.ToList())
            {
                try
                {
                    room.Players.Add(SnapshotPlayer(p));
                }
                catch
                {
                    // Skip a player that is being removed.
                }
            }
        }

        return room;
    }

    private void RefreshSessions(IGame game, RoomSnapshot room)
    {
        if (room.Players == null)
        {
            return;
        }

        foreach (var p in room.Players)
        {
            if (_sessions.TryGetValue((game.Code.Code, p.ClientId), out var session))
            {
                session.Last = p;
            }
        }
    }

    // ========== Storage ==========

    private string FilePath(string kind, string date) => Path.Combine(_root, kind, date + ".jsonl");

    private void Enqueue(string kind, DateTimeOffset time, object record)
    {
        _pending.Enqueue((kind, time, record));
    }

    public void Flush()
    {
        lock (_flushLock)
        {
            if (_pending.IsEmpty)
            {
                return;
            }

            var batches = new Dictionary<string, StringBuilder>();
            while (_pending.TryDequeue(out var item))
            {
                string line;
                try
                {
                    line = JsonSerializer.Serialize(item.Record, item.Record.GetType(), JsonOptions);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[EventLog] Could not serialize a {Kind} record.", item.Kind);
                    continue;
                }

                var path = FilePath(item.Kind, item.Time.ToString("yyyy-MM-dd"));
                if (!batches.TryGetValue(path, out var sb))
                {
                    sb = new StringBuilder();
                    batches[path] = sb;
                }

                sb.Append(line).Append('\n');
            }

            foreach (var (path, sb) in batches)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "[EventLog] Could not write {Path}.", path);
                }
            }
        }
    }

    /// <summary>Yields the lines of a file from the last to the first without loading it whole.</summary>
    internal static IEnumerable<string> ReadLinesBackward(string path)
    {
        if (!File.Exists(path))
        {
            yield break;
        }

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        const int blockSize = 64 * 1024;
        var buffer = new byte[blockSize];
        var position = fs.Length;
        var carry = Array.Empty<byte>();

        while (position > 0)
        {
            var read = (int)Math.Min(blockSize, position);
            position -= read;
            fs.Position = position;
            fs.ReadExactly(buffer, 0, read);

            var end = read;
            for (var i = read - 1; i >= 0; i--)
            {
                if (buffer[i] != (byte)'\n')
                {
                    continue;
                }

                var line = Join(buffer, i + 1, end - i - 1, carry);
                carry = Array.Empty<byte>();
                end = i;
                var text = Encoding.UTF8.GetString(line).TrimEnd('\r');
                if (text.Length > 0)
                {
                    yield return text;
                }
            }

            carry = Join(buffer, 0, end, carry);
        }

        if (carry.Length > 0)
        {
            var text = Encoding.UTF8.GetString(carry).TrimEnd('\r');
            if (text.Length > 0)
            {
                yield return text;
            }
        }
    }

    private static byte[] Join(byte[] buffer, int offset, int count, byte[] tail)
    {
        var result = new byte[count + tail.Length];
        Buffer.BlockCopy(buffer, offset, result, 0, count);
        Buffer.BlockCopy(tail, 0, result, count, tail.Length);
        return result;
    }

    private void Safe(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            // Logging must never break the game: swallow and report.
            _logger.LogWarning(ex, "[EventLog] Failed to record an event.");
        }
    }

    public void Dispose()
    {
        _flushTimer.Dispose();
        Flush();
    }
}
