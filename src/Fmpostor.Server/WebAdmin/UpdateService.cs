using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Fmpostor.Server.WebAdmin;

/// <summary>
///     Self-update service (Turbo-620): checks the panel server version against the
///     latest GitHub release of SailingBoat-ovo/Fmpostor and, on request, downloads the
///     matching OS asset, stages it under update_tmp\, writes a small takeover script
///     and exits so the script can swap the binaries and restart the server.
///     config.json, config.*.json and webadmin_*.json are removed from the extracted
///     payload before the copy, so an update can never clobber local configuration.
/// </summary>
public class UpdateService
{
    private const string Repo = "SailingBoat-ovo/Fmpostor";
    private const string CurrentVersion = "Max-820.0-20261206";

    private readonly IHttpClientFactory _httpFactory;
    private readonly ILogger<UpdateService> _logger;
    private static int _applying;

    public UpdateService(IHttpClientFactory httpFactory, ILogger<UpdateService> logger)
    {
        _httpFactory = httpFactory;
        _logger = logger;
    }

    private static string CurrentTag
    {
        get
        {
            // "Max-800.0-20261122" -> "Max-800.0" (strip trailing -YYYYMMDD build stamp)
            var m = Regex.Match(CurrentVersion, @"^(.+?)-\d{8}$");
            return m.Success ? m.Groups[1].Value : CurrentVersion;
        }
    }

    /// <summary>True only when the latest tag is strictly NEWER than the running tag
    /// ("Max-800.0" &gt; "Turbo-700.0": any letter prefix, compared by number). Prevents an old release from luring a newer
    /// server into a downgrade just because the tags differ.</summary>
    /// <remarks>
    ///     修复版带 "-fixN" 后缀, 中间可以夹构建日期:
    ///     Max-800.2 &lt; Max-800.2-fix1 &lt; Max-800.3-20261202 &lt; Max-800.3。
    /// </remarks>
    private static bool IsNewerTag(string latest, string current)
    {
        if (string.Equals(latest, current, StringComparison.OrdinalIgnoreCase)) return false;
        var a = TagNumber(latest);
        var b = TagNumber(current);
        if (a < 0 || b < 0)
            return true; // non-numeric tags: fall back to "tag differs"
        return a > b;
    }

    /// <summary>"Max-800.2-fix1" / "Max-800.3-20261202" → 800 002 00N; 认不出的格式返回 -1。</summary>
    private static long TagNumber(string? tag)
    {
        var m = Regex.Match(tag ?? "", @"^[A-Za-z]+-(\d+)(?:\.(\d+))?(?:-\d{8})?(?:-fix(\d+))?$", RegexOptions.IgnoreCase);
        if (!m.Success)
            return -1;
        long major = long.Parse(m.Groups[1].Value);
        long minor = m.Groups[2].Success ? long.Parse(m.Groups[2].Value) : 0;
        long fix = m.Groups[3].Success ? long.Parse(m.Groups[3].Value) : 0;
        return (major * 1000 + minor) * 1000 + fix;
    }

    public async Task<object> CheckAsync()
    {
        var client = _httpFactory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(20);
        using var req = new HttpRequestMessage(HttpMethod.Get,
            "https://api.github.com/repos/" + Repo + "/releases/latest");
        req.Headers.UserAgent.ParseAdd("Fmpostor-Update");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var resp = await client.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsByteArrayAsync();
        using var doc = await System.Text.Json.JsonDocument.ParseAsync(new MemoryStream(json));
        var root = doc.RootElement;
        var latestTag = (root.TryGetProperty("tag_name", out var tn) ? tn.GetString() : null) ?? "";
        if (latestTag.StartsWith("v", StringComparison.OrdinalIgnoreCase)) latestTag = latestTag[1..];
        var latestName = (root.TryGetProperty("name", out var nm) ? nm.GetString() : null) ?? latestTag;
        var notes = (root.TryGetProperty("body", out var b) ? b.GetString() : null) ?? "";
        var published = root.TryGetProperty("published_at", out var pa) ? pa.GetString() : null;

        // Pick the asset matching the current OS.
        var wantWin = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
        string? assetUrl = null, assetName = null;
        long assetSize = 0;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var a in assets.EnumerateArray())
            {
                var n = (a.TryGetProperty("name", out var an) ? an.GetString() : null) ?? "";
                var match = wantWin
                    ? n.EndsWith("win-x64.zip", StringComparison.OrdinalIgnoreCase)
                    : n.EndsWith("linux-x64.tar.gz", StringComparison.OrdinalIgnoreCase);
                if (!match) continue;
                assetName = n;
                assetUrl = (a.TryGetProperty("browser_download_url", out var bu) ? bu.GetString() : null);
                assetSize = a.TryGetProperty("size", out var sz) ? sz.GetInt64() : 0;
                break;
            }
        }

        var updateAvailable = IsNewerTag(latestTag, CurrentTag);
        _logger.LogInformation("[Update] current={Cur} latest={Lat} available={Av} asset={Asset}",
            CurrentTag, latestTag, updateAvailable, assetName ?? "-");
        return new
        {
            success = true,
            currentVersion = CurrentVersion,
            currentTag = CurrentTag,
            latestVersion = latestName,
            latestTag,
            updateAvailable,
            releaseNotes = notes,
            publishedAt = published,
            asset = assetName,
            assetUrl,
            assetSize
        };
    }

    /// <summary>Downloads the matching release asset, stages it and arms the takeover script.</summary>
    public async Task<(bool ok, string message)> ApplyAsync()
    {
        if (Interlocked.Exchange(ref _applying, 1) != 0)
            return (false, "Update already in progress.");
        try
        {
            var check = await CheckAsync();
            var avail = (bool)(check.GetType().GetProperty("updateAvailable")?.GetValue(check) ?? false);
            if (!avail)
                return (false, "Already on the latest version (tag " + CurrentTag + ").");
            var assetUrl = (string?)check.GetType().GetProperty("assetUrl")?.GetValue(check);
            var assetName = (string?)check.GetType().GetProperty("asset")?.GetValue(check) ?? "asset";
            if (string.IsNullOrEmpty(assetUrl))
                return (false, "No matching asset found in the latest release for this OS.");

            var dir = AppContext.BaseDirectory;
            var tmp = Path.Combine(dir, "update_tmp");
            var staging = Path.Combine(tmp, "new");
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(staging);

            _logger.LogInformation("[Update] downloading {Asset} ...", assetName);
            var client = _httpFactory.CreateClient();
            client.Timeout = TimeSpan.FromMinutes(5);
            using var dl = new HttpRequestMessage(HttpMethod.Get, assetUrl);
            dl.Headers.UserAgent.ParseAdd("Fmpostor-Update");
            using var dresp = await client.SendAsync(dl);
            dresp.EnsureSuccessStatusCode();
            var payload = await dresp.Content.ReadAsByteArrayAsync();
            var pkgPath = Path.Combine(tmp, assetName);
            await File.WriteAllBytesAsync(pkgPath, payload);
            _logger.LogInformation("[Update] downloaded {Bytes} bytes, extracting ...", payload.LongLength);

            // Extract to update_tmp\new (zip on Windows; the OS tar binary on Linux).
            if (assetName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                ZipFile.ExtractToDirectory(pkgPath, staging, overwriteFiles: true);
            }
            else
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "/bin/sh",
                    Arguments = "-c \"tar -xzf '" + pkgPath + "' -C '" + staging + "'\"",
                    UseShellExecute = false,
                    RedirectStandardError = true
                };
                using var tp = Process.Start(psi);
                if (tp == null) return (false, "Failed to start tar.");
                var terr = await tp.StandardError.ReadToEndAsync();
                await tp.WaitForExitAsync();
                if (tp.ExitCode != 0)
                    return (false, "tar extraction failed: " + terr);
            }

            // Sanity check: the new build must contain the server binary.
            var newExe = Path.Combine(staging, RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
                ? "Fmpostor.Server.exe" : "Fmpostor.Server");
            if (!File.Exists(newExe))
                return (false, "Extracted payload does not contain the server binary.");

            // The takeover script copies everything in the payload over the server folder.
            // Whatever a release archive contains, the server's own configuration and data
            // must survive the update.
            foreach (var removed in RemoveLocalStateFiles(staging))
            {
                _logger.LogInformation("[Update] kept the local {File}; the copy in the update package was skipped", removed);
            }

            WriteTakeoverScript(dir, tmp);

            _logger.LogInformation("[Update] takeover script armed; exiting so it can swap binaries.");
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(1500);
                    Environment.Exit(0);
                }
                catch { /* exiting anyway */ }
            });
            return (true, "Update staged; server restarting with the new version.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Update] apply failed");
            Interlocked.Exchange(ref _applying, 0);
            return (false, "Update failed: " + ex.Message);
        }
    }

    /// <summary>
    ///     Deletes configuration and data files (config.json, config.*.json, webadmin_*.json;
    ///     *.example.json templates are kept) from an extracted update package,
    ///     so copying the package over the server folder can never replace them.
    ///     Returns the relative paths that were removed.
    /// </summary>
    internal static List<string> RemoveLocalStateFiles(string staging)
    {
        var removed = new List<string>();
        foreach (var path in Directory.EnumerateFiles(staging, "*.json", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(path);
            var isLocalState =
                string.Equals(name, "config.json", StringComparison.OrdinalIgnoreCase)
                || (name.StartsWith("config.", StringComparison.OrdinalIgnoreCase)
                    && !name.EndsWith(".example.json", StringComparison.OrdinalIgnoreCase))
                || name.StartsWith("webadmin_", StringComparison.OrdinalIgnoreCase);

            if (!isLocalState)
            {
                continue;
            }

            File.Delete(path);
            removed.Add(Path.GetRelativePath(staging, path));
        }

        return removed;
    }

    private static void WriteTakeoverScript(string dir, string tmp)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            // ASCII-only batch file. Swaps binaries, restarts the server, deletes itself.
            var bat = Path.Combine(dir, "update.bat");
            var content = string.Join("\r\n",
                "@echo off",
                "cd /d \"%~dp0\"",
                "timeout /t 2 /nobreak >nul",
                "xcopy /y /e \"update_tmp\\new\\*.*\" \".\" >nul",
                "rmdir /s /q \"update_tmp\"",
                "start \"\" \"Fmpostor.Server.exe\"",
                "(goto) 2>nul & del \"%~f0\"");
            File.WriteAllText(bat, content);
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c \"" + bat + "\"",
                WorkingDirectory = dir,
                CreateNoWindow = true,
                UseShellExecute = false
            });
        }
        else
        {
            var sh = Path.Combine(dir, "update.sh");
            var lines = new[]
            {
                "#!/bin/sh",
                "cd \"$(dirname \"$0\")\"",
                "sleep 2",
                "cp -f update_tmp/new/* .",
                "chmod +x Fmpostor.Server 2>/dev/null || true",
                "chmod +x Impostor.Server 2>/dev/null || true",
                "rm -rf update_tmp",
                // Under systemd the unit's Restart=always brings the server back;
                // otherwise re-launch it detached.
                "if [ ! -d /run/systemd/system ]; then nohup ./Fmpostor.Server >/dev/null 2>&1 & fi",
                "rm -f update.sh"
            };
            File.WriteAllText(sh, string.Join("\n", lines) + "\n");
            try { File.SetUnixFileMode(sh, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); } catch { }
            Process.Start(new ProcessStartInfo
            {
                FileName = "/bin/sh",
                Arguments = "\"" + sh + "\"",
                WorkingDirectory = dir,
                UseShellExecute = false
            });
        }
    }
}
