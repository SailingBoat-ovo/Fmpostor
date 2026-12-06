using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Fmpostor.Server.Http;

/// <summary>
///     Keeps a copy of everything printed to the terminal (the start-up banner and every log line)
///     in logs/console/yyyy-MM-dd.log, one file per day, without colour codes. The terminal output
///     itself is unchanged.
/// </summary>
internal static class ConsoleLogFile
{
    public static string Root { get; } = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "console");

    private static bool _installed;

    public static void Install()
    {
        if (_installed)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Root);
            Console.SetOut(new TeeWriter(Console.Out));
            Console.SetError(new TeeWriter(Console.Error));
            _installed = true;
        }
        catch
        {
            // No log file then; the terminal keeps working.
        }
    }

    public static string PathFor(string date) => Path.Combine(Root, date + ".log");

    public static bool IsValidDate(string? date) =>
        date != null && DateTime.TryParseExact(date, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out _);

    public static List<string> Dates()
    {
        if (!Directory.Exists(Root))
        {
            return new List<string>();
        }

        return Directory.GetFiles(Root, "*.log")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(IsValidDate)
            .Select(d => d!)
            .OrderByDescending(d => d, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The last <paramref name="max" /> lines of a day (optionally only lines containing <paramref name="search" />).</summary>
    public static (List<string> Lines, int Total) Tail(string date, int max, string? search)
    {
        var path = PathFor(date);
        if (!File.Exists(path))
        {
            return (new List<string>(), 0);
        }

        var queue = new Queue<string>();
        var total = 0;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, Encoding.UTF8);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (!string.IsNullOrEmpty(search) && line.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            total++;
            queue.Enqueue(line);
            if (queue.Count > max)
            {
                queue.Dequeue();
            }
        }

        return (queue.ToList(), total);
    }

    // File side, shared by stdout and stderr so their lines do not interleave mid-line in the file.
    private static readonly object FileLock = new();
    private static StreamWriter? _file;
    private static string _fileDate = "";
    private static bool _lineStart = true;
    private static int _escape; // 0 = text, 1 = after ESC, 2 = inside CSI

    private static void ToFile(ReadOnlySpan<char> text)
    {
        lock (FileLock)
        {
            try
            {
                foreach (var c in text)
                {
                    switch (_escape)
                    {
                        case 1:
                            _escape = c == '[' ? 2 : 0;
                            continue;
                        case 2:
                            if (c >= '@' && c <= '~')
                            {
                                _escape = 0;
                            }

                            continue;
                    }

                    if (c == '\u001b')
                    {
                        _escape = 1;
                        continue;
                    }

                    if (c == '\r')
                    {
                        continue;
                    }

                    if (_lineStart)
                    {
                        OpenForToday();
                        _lineStart = false;
                    }

                    _file?.Write(c);
                    if (c == '\n')
                    {
                        _lineStart = true;
                        _file?.Flush();
                    }
                }
            }
            catch
            {
                // Disk full or file locked: keep printing to the terminal.
                _file = null;
            }
        }
    }

    private static void OpenForToday()
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (_file != null && today == _fileDate)
        {
            return;
        }

        try
        {
            _file?.Dispose();
        }
        catch
        {
            // ignore
        }

        var fs = new FileStream(PathFor(today), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _file = new StreamWriter(fs, new UTF8Encoding(false));
        _fileDate = today;
    }

    /// <summary>Writes to the terminal and copies the text (without ANSI colour codes) to the day's file.</summary>
    private sealed class TeeWriter : TextWriter
    {
        private readonly TextWriter _console;

        public TeeWriter(TextWriter console)
        {
            _console = console;
        }

        public override Encoding Encoding => _console.Encoding;

        public override void Write(char value)
        {
            _console.Write(value);
            ToFile(stackalloc char[] { value });
        }

        public override void Write(string? value)
        {
            if (value == null)
            {
                return;
            }

            _console.Write(value);
            ToFile(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            _console.Write(buffer, index, count);
            ToFile(buffer.AsSpan(index, count));
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            _console.Write(buffer);
            ToFile(buffer);
        }

        public override void WriteLine()
        {
            _console.WriteLine();
            ToFile("\n");
        }

        public override void WriteLine(string? value)
        {
            _console.WriteLine(value);
            ToFile(value);
            ToFile("\n");
        }

        public override void Flush()
        {
            _console.Flush();
        }
    }
}
