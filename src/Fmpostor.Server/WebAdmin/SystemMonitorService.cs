using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Extensions.Logging;

namespace Fmpostor.Server.WebAdmin;

/// <summary>
///     Host machine specs (CPU model, memory, disks, OS) and live usage
///     (CPU %, memory %, network, server process) for the panel dashboard.
///     Samples every 2 seconds and keeps the last few minutes as history.
/// </summary>
public sealed class SystemMonitorService : IDisposable
{
    private const int HistoryLength = 90;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly ILogger<SystemMonitorService> _logger;
    private readonly object _lock = new();
    private readonly Timer _timer;
    private readonly Queue<Sample> _history = new();
    private readonly string _cpuModel;
    private readonly DateTimeOffset _processStart = ProcessStartTime();

    private (ulong Idle, ulong Total)? _lastCpu;
    private TimeSpan _lastProcCpu;
    private DateTime _lastSampleAt;
    private (long Rx, long Tx)? _lastNet;
    private Sample _latest = new();

    public sealed class Sample
    {
        public DateTimeOffset Time { get; set; }

        public double CpuPercent { get; set; }

        public double MemoryPercent { get; set; }

        public long MemoryUsed { get; set; }

        public long MemoryTotal { get; set; }

        public double ProcessCpuPercent { get; set; }

        public long ProcessMemory { get; set; }

        public long NetRxPerSec { get; set; }

        public long NetTxPerSec { get; set; }
    }

    public SystemMonitorService(ILogger<SystemMonitorService> logger)
    {
        _logger = logger;
        _cpuModel = ReadCpuModel();
        _lastSampleAt = DateTime.UtcNow;
        _lastProcCpu = SafeProcessCpu();
        _timer = new Timer(_ => SampleNow(), null, TimeSpan.Zero, Interval);
    }

    /// <summary>The most recent sample (taken every 2 seconds).</summary>
    public Sample Current
    {
        get
        {
            lock (_lock)
            {
                return _latest;
            }
        }
    }

    public object GetSnapshot()
    {
        Sample latest;
        List<Sample> history;
        lock (_lock)
        {
            latest = _latest;
            history = _history.ToList();
        }

        var process = Process.GetCurrentProcess();
        return new
        {
            host = new
            {
                machineName = Environment.MachineName,
                os = RuntimeInformation.OSDescription,
                osArch = RuntimeInformation.OSArchitecture.ToString(),
                runtime = RuntimeInformation.FrameworkDescription,
                cpuModel = _cpuModel,
                cpuCores = Environment.ProcessorCount,
                memoryTotal = latest.MemoryTotal,
                systemUptimeSeconds = (long)(Environment.TickCount64 / 1000),
                loadAverage = ReadLoadAverage(),
            },
            process = new
            {
                pid = Environment.ProcessId,
                uptimeSeconds = (long)(DateTimeOffset.Now - _processStart).TotalSeconds,
                threads = SafeThreads(process),
                workingSet = process.WorkingSet64,
                gcHeap = GC.GetTotalMemory(false),
                cpuPercent = latest.ProcessCpuPercent,
            },
            current = latest,
            disks = ReadDisks(),
            history,
            intervalSeconds = (int)Interval.TotalSeconds,
        };
    }

    private void SampleNow()
    {
        try
        {
            var now = DateTime.UtcNow;
            var elapsed = Math.Max(0.001, (now - _lastSampleAt).TotalSeconds);
            var sample = new Sample { Time = DateTimeOffset.Now };

            var cpu = ReadCpuTimes();
            if (cpu is { } c && _lastCpu is { } prev && c.Total > prev.Total)
            {
                var total = c.Total - prev.Total;
                var idle = c.Idle >= prev.Idle ? c.Idle - prev.Idle : 0;
                sample.CpuPercent = Math.Round(Math.Clamp(100.0 * (total - Math.Min(idle, total)) / total, 0, 100), 1);
            }
            else
            {
                sample.CpuPercent = _latest.CpuPercent;
            }

            _lastCpu = cpu;

            var (memTotal, memAvailable) = ReadMemory();
            sample.MemoryTotal = memTotal;
            sample.MemoryUsed = Math.Max(0, memTotal - memAvailable);
            sample.MemoryPercent = memTotal > 0 ? Math.Round(100.0 * sample.MemoryUsed / memTotal, 1) : 0;

            var procCpu = SafeProcessCpu();
            sample.ProcessCpuPercent = Math.Round(Math.Clamp(100.0 * (procCpu - _lastProcCpu).TotalSeconds / (elapsed * Environment.ProcessorCount), 0, 100), 1);
            _lastProcCpu = procCpu;
            using (var process = Process.GetCurrentProcess())
            {
                sample.ProcessMemory = process.WorkingSet64;
            }

            var net = ReadNetworkBytes();
            if (net is { } n && _lastNet is { } pn)
            {
                sample.NetRxPerSec = (long)Math.Max(0, (n.Rx - pn.Rx) / elapsed);
                sample.NetTxPerSec = (long)Math.Max(0, (n.Tx - pn.Tx) / elapsed);
            }

            _lastNet = net;
            _lastSampleAt = now;

            lock (_lock)
            {
                _latest = sample;
                _history.Enqueue(sample);
                while (_history.Count > HistoryLength)
                {
                    _history.Dequeue();
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "[SystemMonitor] Sampling failed.");
        }
    }

    private static DateTimeOffset ProcessStartTime()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return new DateTimeOffset(process.StartTime);
        }
        catch
        {
            return DateTimeOffset.Now;
        }
    }

    // ========== CPU ==========

    private static string ReadCpuModel()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                var name = key?.GetValue("ProcessorNameString") as string;
                if (!string.IsNullOrWhiteSpace(name))
                {
                    return name.Trim();
                }
            }
            else if (File.Exists("/proc/cpuinfo"))
            {
                string? fallback = null;
                foreach (var line in File.ReadLines("/proc/cpuinfo"))
                {
                    var idx = line.IndexOf(':');
                    if (idx < 0)
                    {
                        continue;
                    }

                    var key = line[..idx].Trim();
                    var value = line[(idx + 1)..].Trim();
                    if (key == "model name" && value.Length > 0)
                    {
                        return value;
                    }

                    if ((key == "Hardware" || key == "Model" || key == "cpu model") && value.Length > 0)
                    {
                        fallback ??= value;
                    }
                }

                if (fallback != null)
                {
                    return fallback;
                }
            }
        }
        catch
        {
            // Fall through to the generic description.
        }

        return RuntimeInformation.ProcessArchitecture + " CPU";
    }

    private static (ulong Idle, ulong Total)? ReadCpuTimes()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (GetSystemTimes(out var idle, out var kernel, out var user))
                {
                    // Kernel time already includes idle time.
                    return (ToUlong(idle), ToUlong(kernel) + ToUlong(user));
                }

                return null;
            }

            if (File.Exists("/proc/stat"))
            {
                var first = File.ReadLines("/proc/stat").First();
                var parts = first.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(ulong.Parse).ToArray();
                ulong total = 0;
                foreach (var v in parts.Take(8))
                {
                    total += v;
                }

                var idle = parts[3] + (parts.Length > 4 ? parts[4] : 0);
                return (idle, total);
            }
        }
        catch
        {
            // Unsupported platform.
        }

        return null;
    }

    private static double[]? ReadLoadAverage()
    {
        try
        {
            if (!OperatingSystem.IsWindows() && File.Exists("/proc/loadavg"))
            {
                return File.ReadAllText("/proc/loadavg").Split(' ').Take(3)
                    .Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            }
        }
        catch
        {
            // Optional.
        }

        return null;
    }

    private static TimeSpan SafeProcessCpu()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.TotalProcessorTime;
        }
        catch
        {
            return TimeSpan.Zero;
        }
    }

    private static int SafeThreads(Process process)
    {
        try
        {
            return process.Threads.Count;
        }
        catch
        {
            return 0;
        }
    }

    // ========== Memory ==========

    private static (long Total, long Available) ReadMemory()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
                if (GlobalMemoryStatusEx(ref status))
                {
                    return ((long)status.TotalPhys, (long)status.AvailPhys);
                }
            }
            else if (File.Exists("/proc/meminfo"))
            {
                long total = 0, available = -1, free = 0, buffers = 0, cached = 0;
                foreach (var line in File.ReadLines("/proc/meminfo"))
                {
                    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length < 2 || !long.TryParse(parts[1], out var kb))
                    {
                        continue;
                    }

                    switch (parts[0])
                    {
                        case "MemTotal:": total = kb * 1024; break;
                        case "MemAvailable:": available = kb * 1024; break;
                        case "MemFree:": free = kb * 1024; break;
                        case "Buffers:": buffers = kb * 1024; break;
                        case "Cached:": cached = kb * 1024; break;
                    }
                }

                return (total, available >= 0 ? available : free + buffers + cached);
            }
        }
        catch
        {
            // Fall back to the GC view below.
        }

        var info = GC.GetGCMemoryInfo();
        return (info.TotalAvailableMemoryBytes, Math.Max(0, info.TotalAvailableMemoryBytes - info.MemoryLoadBytes));
    }

    // ========== Disks / network ==========

    private static readonly HashSet<string> IgnoredFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        "proc", "sysfs", "tmpfs", "devtmpfs", "devpts", "squashfs", "cgroup", "cgroup2", "pstore", "bpf",
        "tracefs", "debugfs", "securityfs", "mqueue", "hugetlbfs", "configfs", "fusectl", "autofs", "binfmt_misc",
        "nsfs", "ramfs", "efivarfs", "rpc_pipefs",
    };

    private static List<object> ReadDisks()
    {
        var result = new List<object>();
        try
        {
            var seen = new HashSet<string>();
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Network or DriveType.Removable))
                    {
                        continue;
                    }

                    if (IgnoredFormats.Contains(drive.DriveFormat) || drive.TotalSize <= 0)
                    {
                        continue;
                    }

                    // Linux bind mounts show the same filesystem several times.
                    var signature = drive.TotalSize + ":" + drive.AvailableFreeSpace;
                    if (!OperatingSystem.IsWindows() && !seen.Add(signature))
                    {
                        continue;
                    }

                    result.Add(new
                    {
                        name = drive.Name,
                        label = OperatingSystem.IsWindows() ? drive.VolumeLabel : "",
                        format = drive.DriveFormat,
                        type = drive.DriveType.ToString(),
                        total = drive.TotalSize,
                        free = drive.AvailableFreeSpace,
                        usedPercent = Math.Round(100.0 * (drive.TotalSize - drive.AvailableFreeSpace) / drive.TotalSize, 1),
                    });
                }
                catch
                {
                    // Skip a drive that went away.
                }

                if (result.Count >= 12)
                {
                    break;
                }
            }
        }
        catch
        {
            // Optional.
        }

        return result;
    }

    private static (long Rx, long Tx)? ReadNetworkBytes()
    {
        try
        {
            long rx = 0, tx = 0;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                var stats = nic.GetIPStatistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }

            return (rx, tx);
        }
        catch
        {
            return null;
        }
    }

    // ========== Windows interop ==========

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
    }

    private static ulong ToUlong(FileTime t) => ((ulong)t.High << 32) | t.Low;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    public void Dispose()
    {
        _timer.Dispose();
    }
}
