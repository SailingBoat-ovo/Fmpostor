using System;

namespace Fmpostor.Server.WebAdmin;

/// <summary>
///     In-game commands are typed with a "#" prefix (#help, #m, #kick 名字 …). The handlers still
///     compare against "/name", so the prefix is swapped here once at the entry point.
///     Messages starting with "/" are ordinary chat, except "/cdj send", which pushes the room
///     to the QQ groups like #m.
/// </summary>
internal static class ChatCommands
{
    public const string Prefix = "#";

    /// <summary>
    ///     "#name args" → "/name args"; "/cdj …" is returned unchanged; anything else (plain chat,
    ///     "#123", "/help") → null.
    /// </summary>
    public static string? Canonical(string? message)
    {
        var t = (message ?? string.Empty).Trim();
        if (t.Length >= 2 && t[0] == '#' && char.IsAsciiLetter(t[1]))
        {
            return "/" + t[1..];
        }

        return IsCdj(t) ? t : null;
    }

    /// <summary>True for "/cdj" and "/cdj …".</summary>
    public static bool IsCdj(string trimmed)
    {
        return trimmed.Equals("/cdj", StringComparison.OrdinalIgnoreCase)
               || trimmed.StartsWith("/cdj ", StringComparison.OrdinalIgnoreCase);
    }
}
