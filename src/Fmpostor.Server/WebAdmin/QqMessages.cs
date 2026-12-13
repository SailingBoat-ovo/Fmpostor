using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Fmpostor.Api.Games;
using Fmpostor.Api.Innersloth;

namespace Fmpostor.Server.WebAdmin;

/// <summary>
///     QQ 群命令(全部可在面板自定义)。每组命令为空 = 使用内置默认。
/// </summary>
public sealed class QqCommandSet
{
    public List<string> Status { get; init; } = new();
    public List<string> Help { get; init; } = new();
    public List<string> Subscribe { get; init; } = new();
    public List<string> Unsubscribe { get; init; } = new();
    public List<string> SessionId { get; init; } = new();

    /// <summary>整条消息完全相同才触发的命令。</summary>
    public IEnumerable<string> ExactCommands => Status.Concat(Help).Concat(SessionId);

    /// <summary>后面跟参数(房间号)的前缀命令。</summary>
    public IEnumerable<string> PrefixCommands => Subscribe.Concat(Unsubscribe);

    public IEnumerable<string> All => ExactCommands.Concat(PrefixCommands);
}

/// <summary>
///     发到 QQ 的所有文字(群命令回复、房间报告、订阅提醒、测试消息)的排版。
/// </summary>
/// <remarks>
///     AstrBot 给 QQ 官方机器人发消息时默认走 QQ 原生 Markdown: 行首的 "#" 会变成大标题,
///     "*" "_" "~" 会变成加粗 / 斜体 / 删除线。所以这里按两种格式分别排版:
///     · markdown(默认, QQ 官方机器人): 二级标题 + 列表 + 引用, 段落之间空一行,
///       不依赖"单个换行是否换行"; 玩家名等动态内容里的 Markdown 符号换成全角, 不会被吃掉。
///     · plain(其它不渲染 Markdown 的平台): 纯文本, 用分隔线和"▸"排版。
/// </remarks>
public static class QqMessages
{
    public const string FormatMarkdown = "markdown";
    public const string FormatPlain = "plain";

    public static readonly List<string> DefaultStatusCommands = new() { "#在线状态" };
    public static readonly List<string> DefaultHelpCommands = new() { "#帮助", "#help" };
    public static readonly List<string> DefaultSubscribeCommands = new() { "#订阅" };
    public static readonly List<string> DefaultUnsubscribeCommands = new() { "#退订" };
    public static readonly List<string> DefaultSessionIdCommands = new() { "#会话ID", "#sid" };

    public const int MaxCommandLength = 20;
    public const int MaxCommandsPerGroup = 10;

    public static string NormalizeFormat(string? format) =>
        string.Equals(format?.Trim(), FormatPlain, StringComparison.OrdinalIgnoreCase) ? FormatPlain : FormatMarkdown;

    /// <summary>去空白、去重、限长; 结果为空时回到默认。</summary>
    public static List<string> Effective(IEnumerable<string>? configured, List<string> defaults)
    {
        var list = Normalize(configured);
        return list.Count > 0 ? list : defaults.ToList();
    }

    public static List<string> Normalize(IEnumerable<string>? commands) => (commands ?? Enumerable.Empty<string>())
        .Select(c => (c ?? "").Trim())
        .Where(c => c.Length > 0 && c.Length <= MaxCommandLength)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(MaxCommandsPerGroup)
        .ToList();

    /// <summary>与默认完全相同就存空列表(= 未自定义, 以后默认改了也跟着变)。</summary>
    public static List<string> ForStorage(IEnumerable<string>? submitted, List<string> defaults)
    {
        var list = Normalize(submitted);
        var isDefault = list.Count == defaults.Count && list.Zip(defaults).All(p => string.Equals(p.First, p.Second, StringComparison.Ordinal));
        return isDefault ? new List<string>() : list;
    }

    /// <summary>
    ///     检查命令有没有冲突: 同一条命令出现在两组里, 或者一条整句命令以前缀命令开头(会被当成订阅/退订)。
    ///     没问题返回 null。
    /// </summary>
    public static string? Validate(QqCommandSet set)
    {
        var groups = new (string Name, List<string> List)[]
        {
            ("状态命令", set.Status), ("帮助命令", set.Help), ("订阅命令", set.Subscribe),
            ("退订命令", set.Unsubscribe), ("会话ID命令", set.SessionId),
        };

        var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, list) in groups)
        {
            foreach (var c in list)
            {
                if (owner.TryGetValue(c, out var other) && other != name)
                {
                    return "命令「" + c + "」同时出现在「" + other + "」和「" + name + "」里，请只保留一处。";
                }

                owner[c] = name;
            }
        }

        foreach (var exact in set.ExactCommands)
        {
            foreach (var prefix in set.PrefixCommands)
            {
                if (exact.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return "命令「" + exact + "」以订阅 / 退订命令「" + prefix + "」开头，会被当成订阅 / 退订。请换一个。";
                }
            }
        }

        foreach (var a in set.Subscribe)
        {
            foreach (var b in set.Unsubscribe)
            {
                if (a.StartsWith(b, StringComparison.OrdinalIgnoreCase) || b.StartsWith(a, StringComparison.OrdinalIgnoreCase))
                {
                    return "订阅命令「" + a + "」和退订命令「" + b + "」一个是另一个的开头，分不清，请换一个。";
                }
            }
        }

        return null;
    }

    // ========== 排版工具 ==========

    private sealed class Fmt
    {
        public readonly bool Md;

        public Fmt(string format) => Md = NormalizeFormat(format) == FormatMarkdown;

        /// <summary>玩家名、服务器名、备注等外来文字: Markdown 下把会被解析的符号换成全角。</summary>
        public string T(string? s)
        {
            s ??= "";
            if (!Md)
            {
                return s;
            }

            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
            {
                sb.Append(ch switch
                {
                    '*' => '＊',
                    '_' => '＿',
                    '~' => '～',
                    '`' => '｀',
                    '[' => '［',
                    ']' => '］',
                    '<' => '＜',
                    '>' => '＞',
                    '|' => '｜',
                    '\r' => ' ',
                    '\n' => ' ',
                    _ => ch,
                });
            }

            return sb.ToString();
        }

        public string B(string s) => Md ? "**" + s + "**" : s;

        public string Title(string s) => Md ? "## " + s : s + "\n━━━━━━━━━━━━";

        public string Item(string s) => Md ? "- " + s : "▸ " + s;

        public string Note(string s) => Md ? "> " + s : s;

        /// <summary>段落之间: Markdown 空一行; 纯文本直接换行。</summary>
        public string Blocks(params string?[] blocks) =>
            string.Join(Md ? "\n\n" : "\n", blocks.Where(b => !string.IsNullOrWhiteSpace(b)));

        public string Lines(IEnumerable<string> lines) => string.Join("\n", lines);
    }

    /// <summary>命令及别名, 如 "#帮助 / #help"。</summary>
    private static string Cmd(Fmt f, IEnumerable<string> commands, string arg = "")
    {
        var parts = commands.Select(c => f.B(c + (arg.Length > 0 ? " " + arg : ""))).ToList();
        return string.Join(" / ", parts);
    }

    // ========== 各条消息 ==========

    public static string Help(string format, string serverName, QqCommandSet c)
    {
        var f = new Fmt(format);
        var items = new List<string>
        {
            f.Item(Cmd(f, c.Status) + "　查看在线房间"),
            f.Item(Cmd(f, c.Subscribe.Take(1), "房间号") + "　订阅房间，游戏结束时在本群提醒你"),
            f.Item(Cmd(f, c.Unsubscribe.Take(1), "房间号") + "　取消订阅"),
            f.Item(Cmd(f, c.SessionId) + "　查看本群会话 ID（服主配置推送用）"),
            f.Item(Cmd(f, c.Help) + "　显示本帮助"),
        };

        return f.Blocks(
            f.Title("📖 " + f.T(serverName) + " · 群命令"),
            f.Lines(items),
            f.Note("🎮 房主在游戏内发送 #m 或 /cdj send 推送房间报告，#m 备注 可给本房间附一条一次性备注"));
    }

    public static string SessionIdReply(string format, string session)
    {
        var f = new Fmt(format);
        if (string.IsNullOrWhiteSpace(session))
        {
            return "⚠️ 没拿到本群的会话 ID，请确认 AstrBot 插件是最新版本。";
        }

        // 会话 ID 原样输出(不做全角替换), 方便直接复制。
        return f.Blocks(
            f.Title("🆔 本群会话 ID"),
            session.Trim(),
            f.Note("复制上面这一行，粘贴到 Fmpostor 面板「推送会话」里（一行一个）；也可以在面板「推送会话」下方直接点「添加」。"));
    }

    public static string SubscribeBadCode(string format, string subscribeCommand)
    {
        var f = new Fmt(format);
        return f.Blocks("⚠️ 房间号格式不对", "房间号是 4–10 位英文字母，例如：" + f.B(subscribeCommand + " ABCDEF"));
    }

    public static string SubscribeRoomNotFound(string format, string roomCode, string statusCommand)
    {
        var f = new Fmt(format);
        return f.Blocks(
            "⚠️ 房间 " + f.B(roomCode) + " 不存在或已关闭",
            "请检查房间号是否正确，或发送 " + f.B(statusCommand) + " 查看当前在线房间。");
    }

    public static string SubscribeNoSession(string format)
    {
        return "⚠️ 没拿到本群的会话 ID，无法订阅，请确认 AstrBot 插件是最新版本。";
    }

    public static string UnsubscribeBadCode(string format, string unsubscribeCommand)
    {
        var f = new Fmt(format);
        return f.Blocks("⚠️ 房间号格式不对", "房间号是 4–10 位英文字母，例如：" + f.B(unsubscribeCommand + " ABCDEF"));
    }

    public static string Subscribed(string format, string roomCode, bool already, string unsubscribeCommand)
    {
        var f = new Fmt(format);
        return f.Blocks(
            (already ? "ℹ️ 你已经订阅了房间 " : "✅ 已订阅房间 ") + f.B(roomCode),
            "这局游戏结束时会在本群提醒你。不想收到了，发送 " + f.B(unsubscribeCommand + " " + roomCode) + " 即可。");
    }

    public static string Unsubscribed(string format, string roomCode, bool removed)
    {
        var f = new Fmt(format);
        return removed ? "✅ 已退订房间 " + f.B(roomCode) + "。" : "ℹ️ 你没有订阅房间 " + f.B(roomCode) + "。";
    }

    public static string GameEnded(string format, string roomCode, IEnumerable<string> subscriberNames)
    {
        var f = new Fmt(format);
        return f.Blocks(
            "🔔 房间 " + f.B(roomCode) + " 本局游戏已结束",
            "订阅者：" + string.Join("、", subscriberNames.Select(f.T)));
    }

    public static string TestMessage(string format, string serverName)
    {
        var f = new Fmt(format);
        return f.Blocks("✅ 连接测试成功", f.T(serverName) + " 已经可以向本群推送消息。");
    }

    // ========== 房间报告 ==========

    /// <summary>/m 房间报告的内置默认模板。</summary>
    // ===== 房间消息模板 =====
    // 占位符只给原始数据（房间号就是 ABCDEF，人数就是 6），排版全部写在模板里。
    // 消息模板: {server} {count} {time} {date} {rooms}
    // 房间行模板（{rooms} 里每个房间套一次）: {code} {players} {max} {host} {state} {public} {map} {impostors} {remark}

    // 默认排版按手机 QQ 的气泡宽度写：每行不超过十几个字。
    // Markdown 里相邻两行普通文字会被并成一段，所以每一"行"都是独立的块：标题、空行隔开的段落、列表项。
    public static string DefaultRoomReportTemplate(string format) =>
        NormalizeFormat(format) == FormatMarkdown
            ? "### {server}\n\n房间报告 · {time}\n\n在线 **{count}** 个房间\n\n{rooms}"
            : "【{server}】\n房间报告 · {time}\n在线 {count} 个房间\n━━━━━━━━━━\n{rooms}";

    public static string DefaultStatusReplyTemplate(string format) =>
        NormalizeFormat(format) == FormatMarkdown
            ? "### {server}\n\n在线房间 · {time}\n\n共 **{count}** 个房间\n\n{rooms}"
            : "【{server}】\n在线房间 · {time}\n共 {count} 个房间\n━━━━━━━━━━\n{rooms}";

    public static string DefaultRoomLineTemplate(string format) =>
        NormalizeFormat(format) == FormatMarkdown
            ? "- **{code}** · {players}/{max} 人\n  - {state} · {public}\n  - 房主：{host}\n  - 地图：{map}\n  - 备注：{remark}"
            : "▸ {code}　{players}/{max} 人\n　{state} · {public}\n　房主：{host}\n　地图：{map}\n　备注：{remark}";

    public const string DefaultEmptyRoomsText = "暂时没有在线房间";

    public const string LegacyDefaultTemplate = "📡 {server} · 房间报告\n{rooms}";

    /// <summary>以前版本的内置默认（带表情、用 {summary}）：存着这些的视为"没改过"，跟随新默认。</summary>
    private static readonly string[] LegacyDefaults =
    {
        LegacyDefaultTemplate,
        "## 📡 {server} · 房间报告\n\n{summary}\n\n{rooms}",
        "📡 {server} · 房间报告\n━━━━━━━━━━━━\n{summary}\n{rooms}",
        "## 🎮 {server} · 在线房间\n\n{summary}\n\n{rooms}",
        "🎮 {server} · 在线房间\n━━━━━━━━━━━━\n{summary}\n{rooms}",
    };

    private static string Norm(string? t) => (t ?? "").Replace("\r\n", "\n").Trim();

    public static bool IsDefaultTemplate(string? template, bool roomReport)
    {
        var t = Norm(template);
        if (t.Length == 0 || LegacyDefaults.Contains(t))
        {
            return true;
        }

        return new[] { FormatMarkdown, FormatPlain }.Any(fmt =>
            t == (roomReport ? DefaultRoomReportTemplate(fmt) : DefaultStatusReplyTemplate(fmt)).Trim());
    }

    public static bool IsDefaultRoomLineTemplate(string? template)
    {
        var t = Norm(template);
        return t.Length == 0 || new[] { FormatMarkdown, FormatPlain }.Any(fmt => t == DefaultRoomLineTemplate(fmt).Trim());
    }

    /// <summary>
    ///     渲染房间消息。template / roomLineTemplate 为空或等于任一排版的内置默认时用当前排版的默认。
    /// </summary>
    public static string RenderRooms(string format, string? template, bool roomReport, string serverName, IReadOnlyList<RoomLine> rooms,
        string? roomLineTemplate = null, string? emptyRoomsText = null)
    {
        var f = new Fmt(format);
        var body = IsDefaultTemplate(template, roomReport)
            ? (roomReport ? DefaultRoomReportTemplate(format) : DefaultStatusReplyTemplate(format))
            : template!.Replace("\r\n", "\n").Replace("\\n", "\n");
        var line = IsDefaultRoomLineTemplate(roomLineTemplate)
            ? DefaultRoomLineTemplate(format)
            : roomLineTemplate!.Replace("\r\n", "\n").Replace("\\n", "\n");
        var empty = string.IsNullOrWhiteSpace(emptyRoomsText) ? DefaultEmptyRoomsText : emptyRoomsText.Trim();

        var now = DateTime.Now;
        var time = now.ToString("MM-dd HH:mm");
        var list = rooms.Count == 0
            ? empty
            : string.Join("\n", rooms.Select(r => RenderRoomLine(f, line, r)));

        var text = body
            .Replace("{server}", f.T(serverName))
            .Replace("{count}", rooms.Count.ToString())
            .Replace("{summary}", rooms.Count == 0 ? empty : "共 " + rooms.Count + " 个房间 · 更新于 " + time)
            .Replace("{rooms}", list)
            .Replace("{time}", time)
            .Replace("{date}", now.ToString("yyyy-MM-dd"));

        while (text.Contains("\n\n\n", StringComparison.Ordinal))
        {
            text = text.Replace("\n\n\n", "\n\n", StringComparison.Ordinal);
        }

        return text.Trim();
    }

    /// <summary>一个房间在报告里需要的信息。</summary>
    public sealed record RoomLine(string Code, int Players, int MaxPlayers, string Host, bool IsPublic, GameStates State, string? Remark,
        MapTypes Map = MapTypes.Skeld, int Impostors = 0);

    /// <summary>套一个房间的行模板。没有备注时，含 {remark} 的那几行整行不输出。</summary>
    private static string RenderRoomLine(Fmt f, string template, RoomLine r)
    {
        var hasRemark = !string.IsNullOrWhiteSpace(r.Remark);
        var lines = template.Split('\n')
            .Where(l => hasRemark || !l.Contains("{remark}", StringComparison.Ordinal))
            .Select(l => l
                .Replace("{code}", r.Code)
                .Replace("{players}", r.Players.ToString())
                .Replace("{max}", r.MaxPlayers.ToString())
                .Replace("{host}", f.T(r.Host))
                .Replace("{state}", StateLabel(r.State))
                .Replace("{public}", r.IsPublic ? "公开" : "私密")
                .Replace("{map}", MapLabel(r.Map))
                .Replace("{impostors}", r.Impostors.ToString())
                .Replace("{remark}", f.T(r.Remark)));
        return string.Join("\n", lines);
    }

    private static string StateLabel(GameStates state) => state switch
    {
        GameStates.NotStarted => "等待中",
        GameStates.Starting or GameStates.Started => "游戏中",
        GameStates.Ended => "已结束",
        GameStates.Destroyed => "已关闭",
        _ => "未知",
    };

    private static string MapLabel(MapTypes map) => map switch
    {
        MapTypes.Skeld => "骷髅舰",
        MapTypes.MiraHQ => "米拉总部",
        MapTypes.Polus => "波鲁斯",
        MapTypes.Dleks => "反转骷髅舰",
        MapTypes.Airship => "飞艇",
        MapTypes.Fungle => "真菌丛林",
        _ => map.ToString(),
    };
}
