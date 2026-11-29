using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Fmpostor.Server.WebAdmin;

/// <summary>
///     游戏内 AI 回复的富文本整理。
///     Among Us 的聊天气泡是 TextMeshPro 文本，支持一部分富文本标签。这里只放行
///     安全的几种：加粗 / 斜体 / 下划线 / 删除线 / 字号（百分比，限定范围）/
///     颜色（不允许接近白色，气泡是白底）/ 字重。其余标签（sprite、link、pos、
///     voffset 等可能把聊天框排版搞乱的）一律去掉，落单的 "&lt;" 换成全角，
///     保证 TMP 不会把普通文字当成标签解析。标签自动配对闭合，并按可见字数截断。
/// </summary>
internal static class AmongUsRichText
{
    private const int MaxDepth = 8;
    private const int MaxTags = 60;
    private const int MinSizePercent = 60;
    private const int MaxSizePercent = 160;

    private static readonly Regex TagRx = new(
        "<(/?)([a-zA-Z][a-zA-Z-]{0,15})(?:\\s*=\\s*(\"?)([^<>\"]{0,24})\\3)?\\s*/?>",
        RegexOptions.Compiled);

    private static readonly Regex HexRx = new(
        "^#?([0-9a-fA-F]{3}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$",
        RegexOptions.Compiled);

    private static readonly Dictionary<string, string> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["red"] = "FF3B30",
        ["green"] = "1FAA4B",
        ["blue"] = "1E6FFF",
        ["yellow"] = "E0A800",
        ["orange"] = "FF8A00",
        ["purple"] = "8E44EC",
        ["pink"] = "FF4FA3",
        ["cyan"] = "00A8C6",
        ["brown"] = "8B5A2B",
        ["gray"] = "7A7A7A",
        ["grey"] = "7A7A7A",
        ["black"] = "000000",
        ["lime"] = "4CC417",
        ["gold"] = "D4A017",
    };

    private static readonly HashSet<string> SimpleTags = new(StringComparer.Ordinal) { "b", "i", "u", "s" };

    /// <summary>富文本模式：Markdown 转标签 → 白名单过滤 → 配对闭合 → 截断。</summary>
    public static string Sanitize(string? text, int maxVisible)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        text = MarkdownToTags(text);

        var sb = new StringBuilder(text.Length + 16);
        var stack = new List<string>();
        var visible = 0;
        var tags = 0;
        var truncated = false;
        var pos = 0;

        void AppendVisible(string segment)
        {
            foreach (var c in segment)
            {
                if (!char.IsWhiteSpace(c))
                {
                    if (visible >= maxVisible)
                    {
                        truncated = true;
                        return;
                    }

                    visible++;
                }

                // 落单的 "<" 可能被 TMP 当成标签开头，换成全角。
                sb.Append(c == '<' ? '＜' : c);
            }
        }

        foreach (Match m in TagRx.Matches(text))
        {
            AppendVisible(text[pos..m.Index]);
            if (truncated)
            {
                break;
            }

            pos = m.Index + m.Length;
            var closing = m.Groups[1].Value == "/";
            var name = NormalizeName(m.Groups[2].Value);

            if (name == "br")
            {
                sb.Append('\n');
                continue;
            }

            if (closing)
            {
                var idx = stack.LastIndexOf(name);
                if (idx < 0)
                {
                    continue; // 没有对应的开标签：丢掉
                }

                for (var k = stack.Count - 1; k >= idx; k--)
                {
                    sb.Append("</").Append(stack[k]).Append('>');
                }

                stack.RemoveRange(idx, stack.Count - idx);
                continue;
            }

            if (stack.Count >= MaxDepth || tags >= MaxTags)
            {
                continue;
            }

            var open = BuildOpenTag(name, m.Groups[4].Value);
            if (open == null)
            {
                continue; // 不在白名单或参数不合法：丢掉标签，保留文字
            }

            sb.Append(open);
            stack.Add(name);
            tags++;
        }

        if (!truncated && pos < text.Length)
        {
            AppendVisible(text[pos..]);
        }

        if (truncated)
        {
            sb.Append('…');
        }

        for (var k = stack.Count - 1; k >= 0; k--)
        {
            sb.Append("</").Append(stack[k]).Append('>');
        }

        return CollapseBlankLines(sb.ToString()).Trim();
    }

    /// <summary>纯文本模式（关闭富文本时）：去掉 Markdown 痕迹与所有标签。</summary>
    public static string Strip(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            l = Regex.Replace(l, "^#{1,6}\\s*", "");
            l = Regex.Replace(l, "^\\s*[-*•]\\s+", "· ");
            l = l.Replace("**", "").Replace("__", "").Replace("~~", "").Replace("`", "");
            lines[i] = l;
        }

        var s = TagRx.Replace(string.Join("\n", lines), "").Replace('<', '＜');
        s = CollapseBlankLines(s).Trim();
        return s.Length > maxLength ? s[..maxLength] + "…" : s;
    }

    private static string NormalizeName(string raw)
    {
        var n = raw.ToLowerInvariant();
        return n switch
        {
            "strong" or "bold" => "b",
            "em" or "italic" => "i",
            "strikethrough" or "del" => "s",
            "fontweight" => "font-weight",
            _ => n,
        };
    }

    private static string? BuildOpenTag(string name, string rawValue)
    {
        if (SimpleTags.Contains(name))
        {
            return "<" + name + ">";
        }

        var value = rawValue.Trim();
        switch (name)
        {
            case "size":
            {
                var pct = ParseSizePercent(value);
                return pct == null ? null : "<size=" + pct.Value.ToString(CultureInfo.InvariantCulture) + "%>";
            }

            case "color":
            {
                var hex = ParseColor(value);
                return hex == null ? null : "<color=#" + hex + ">";
            }

            case "font-weight":
            {
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var w))
                {
                    return null;
                }

                w = Math.Clamp((int)Math.Round(w / 100.0) * 100, 100, 900);
                return "<font-weight=" + w.ToString(CultureInfo.InvariantCulture) + ">";
            }

            default:
                return null;
        }
    }

    /// <summary>
    ///     只接受相对字号：百分比（120%）、em（1.2em）、或 0.5~2 之间的小数（当作倍数）。
    ///     绝对磅值（如 size=40）会被拒绝，避免聊天框里出现超大字。
    /// </summary>
    private static int? ParseSizePercent(string value)
    {
        if (value.Length == 0)
        {
            return null;
        }

        double pct;
        if (value.EndsWith('%'))
        {
            if (!double.TryParse(value[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out pct))
            {
                return null;
            }
        }
        else if (value.EndsWith("em", StringComparison.OrdinalIgnoreCase))
        {
            if (!double.TryParse(value[..^2], NumberStyles.Float, CultureInfo.InvariantCulture, out var em))
            {
                return null;
            }

            pct = em * 100;
        }
        else if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var factor) && factor >= 0.5 && factor <= 2)
        {
            pct = factor * 100;
        }
        else
        {
            return null;
        }

        return Math.Clamp((int)Math.Round(pct), MinSizePercent, MaxSizePercent);
    }

    private static string? ParseColor(string value)
    {
        string hex;
        if (NamedColors.TryGetValue(value, out var named))
        {
            hex = named;
        }
        else
        {
            var m = HexRx.Match(value);
            if (!m.Success)
            {
                return null;
            }

            hex = m.Groups[1].Value;
            if (hex.Length == 3)
            {
                hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
            }
            else if (hex.Length == 8)
            {
                hex = hex[..6]; // 去掉透明度，避免出现看不见的字
            }
        }

        hex = hex.ToUpperInvariant();
        var r = Convert.ToInt32(hex[..2], 16);
        var g = Convert.ToInt32(hex[2..4], 16);
        var b = Convert.ToInt32(hex[4..6], 16);
        var luminance = ((0.2126 * r) + (0.7152 * g) + (0.0722 * b)) / 255.0;
        // 气泡是白底：太浅的颜色等于看不见。
        return luminance > 0.85 ? null : hex;
    }

    private static string MarkdownToTags(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var l = lines[i];
            var heading = Regex.Match(l, "^\\s*#{1,6}\\s*(.+?)\\s*#*\\s*$");
            if (heading.Success)
            {
                l = "<b><size=115%>" + heading.Groups[1].Value + "</size></b>";
            }

            l = Regex.Replace(l, "^\\s*[-*•]\\s+", "· ");
            l = Regex.Replace(l, "\\*\\*(.+?)\\*\\*", "<b>$1</b>");
            l = Regex.Replace(l, "__(.+?)__", "<b>$1</b>");
            l = Regex.Replace(l, "~~(.+?)~~", "<s>$1</s>");
            l = Regex.Replace(l, "\\[([^\\]]+)\\]\\((https?://[^)\\s]+)\\)", "$1（$2）");
            l = l.Replace("**", "").Replace("`", "");
            lines[i] = l;
        }

        return string.Join("\n", lines);
    }

    private static string CollapseBlankLines(string s)
    {
        return Regex.Replace(s, "\n{3,}", "\n\n");
    }
}
