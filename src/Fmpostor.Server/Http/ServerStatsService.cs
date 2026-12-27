using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Client;
using Fmpostor.Api.Games;
using Fmpostor.Api.Games.Managers;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Net.Manager;
using Fmpostor.Server.Net;
using Fmpostor.Server.Net.Hazel;
using Fmpostor.Server.WebAdmin;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fmpostor.Server.Http;

/// <summary>
///     Data for the public status endpoint: live counts, the room list (codes shown for rooms with
///     broadcast enabled via #m on), game traffic, machine load and a 36-hour history in 5-minute
///     buckets that survives restarts (logs/status-history.json).
/// </summary>
public sealed class ServerStatsService : IEventListener, IHostedService, IDisposable
{
    public const int BucketSeconds = 300;
    public const int HistoryHours = 36;
    private const int SampleSeconds = 10;
    private const int MaxRows = HistoryHours * 3600 / BucketSeconds;
    private static readonly object RoomIdKey = new();
    private static readonly object LastEndedAtKey = new();

    /// <summary>Column names of <see cref="History" /> rows, in order.</summary>
    public static readonly string[] HistoryColumns =
    {
        "time", "players", "rooms", "playing", "inPps", "outPps", "inKbps", "outKbps", "cpu", "processCpu", "memoryMb", "processMemoryMb", "netRxKbps", "netTxKbps",
    };

    private readonly IGameManager _gameManager;
    private readonly IClientManager _clientManager;
    private readonly SystemMonitorService _system;
    private readonly ILogger<ServerStatsService> _logger;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private readonly string _historyFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "status-history.json");
    private readonly object _lock = new();
    private readonly List<long[]> _rows = new();
    private readonly Dictionary<object, (long In, long Out, long InBytes, long OutBytes)> _lastCounters = new(ReferenceEqualityComparer.Instance);

    private Timer? _timer;
    private long _connections;
    private long _gamesCreated;
    private DateTime _lastSampleAt = DateTime.UtcNow;
    private Traffic _traffic = new(0, 0, 0, 0);
    private Bucket? _bucket;

    public ServerStatsService(IGameManager gameManager, IClientManager clientManager, SystemMonitorService system, ILogger<ServerStatsService> logger)
    {
        _gameManager = gameManager;
        _clientManager = clientManager;
        _system = system;
        _logger = logger;
    }

    public sealed record Traffic(double InPps, double OutPps, double InKbps, double OutKbps);

    public sealed record RoomInfo(string Id, string Code, string Host, int Players, int Max, string State, string Map, int Impostors, string Remark, bool Hidden, bool Public, bool Broadcast, long LastEndedAt);

    public DateTimeOffset StartedAt => _startedAt;

    public long TotalConnections => Interlocked.Read(ref _connections);

    public long TotalGamesCreated => Interlocked.Read(ref _gamesCreated);

    public Traffic CurrentTraffic
    {
        get
        {
            lock (_lock)
            {
                return _traffic;
            }
        }
    }

    [EventListener]
    public void OnClientConnected(IClientConnectedEvent e) => Interlocked.Increment(ref _connections);

    [EventListener]
    public void OnGameCreated(IGameCreatedEvent e)
    {
        Interlocked.Increment(ref _gamesCreated);
        GetOrCreateRoomId(e.Game);
    }

    [EventListener]
    public void OnGameEnded(IGameEndedEvent e)
    {
        var endedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_lock)
        {
            e.Game.Items[LastEndedAtKey] = endedAt;
        }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        LoadHistory();
        _timer = new Timer(_ => Sample(), null, TimeSpan.FromSeconds(SampleSeconds), TimeSpan.FromSeconds(SampleSeconds));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _timer?.Dispose();
        _timer = null;
        lock (_lock)
        {
            CloseBucket();
        }

        SaveHistory();
        return Task.CompletedTask;
    }

    public void Dispose() => _timer?.Dispose();

    public List<IGame> Games() => _gameManager.Games.ToList();

    public int ConnectedClients() => _clientManager.Clients.Count();

    public static bool IsPlaying(IGame g) => g.GameState is GameStates.Starting or GameStates.Started;

    /// <summary>
    ///     Rooms for the public page. Visibility of code, host and remark follows #m on / #m off
    ///     (Broadcast) live, regardless of whether the room is public or private.
    /// </summary>
    public List<RoomInfo> Rooms(IEnumerable<IGame> games)
    {
        var list = new List<RoomInfo>();
        foreach (var g in games)
        {
            var broadcast = RoomMonitorService.IsBroadcastEnabled(g);
            var hidden = !broadcast;
            var remark = !hidden && g.Items.TryGetValue(RoomMonitorService.RoomRemarkKey, out var r) && r is string s ? s : "";
            list.Add(new RoomInfo(
                GetOrCreateRoomId(g),
                hidden ? "" : g.Code.ToString(),
                hidden ? "" : g.Host?.Client?.Name ?? "",
                g.PlayerCount,
                g.Options.MaxPlayers,
                IsPlaying(g) ? "playing" : "waiting",
                g.Options.Map.ToString(),
                g.Options.NumImpostors,
                remark,
                hidden,
                g.IsPublic,
                broadcast,
                GetLastEndedAt(g)));
        }

        return list.OrderBy(x => x.Hidden).ThenByDescending(x => x.Players).ToList();
    }

    private string GetOrCreateRoomId(IGame game)
    {
        lock (_lock)
        {
            if (game.Items.TryGetValue(RoomIdKey, out var existing) && existing is string id && id.Length > 0)
            {
                return id;
            }

            id = Guid.NewGuid().ToString("N")[..12];
            game.Items[RoomIdKey] = id;
            return id;
        }
    }

    private long GetLastEndedAt(IGame game)
    {
        lock (_lock)
        {
            return game.Items.TryGetValue(LastEndedAtKey, out var val) && val is long ts ? ts : 0;
        }
    }

    public List<long[]> History()
    {
        lock (_lock)
        {
            var rows = _rows.Select(r => (long[])r.Clone()).ToList();
            if (_bucket != null)
            {
                rows.Add(_bucket.ToRow());
            }

            return rows;
        }
    }

    public object SystemInfo()
    {
        var s = _system.Current;
        return new
        {
            os = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "windows" : RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "linux" : "other",
            cpuCores = Environment.ProcessorCount,
            cpuPercent = s.CpuPercent,
            processCpuPercent = s.ProcessCpuPercent,
            memoryUsedMb = s.MemoryUsed / 1048576,
            memoryTotalMb = s.MemoryTotal / 1048576,
            memoryPercent = s.MemoryPercent,
            processMemoryMb = s.ProcessMemory / 1048576,
            netRxMbps = Math.Round(s.NetRxPerSec * 8 / 1_000_000.0, 2),
            netTxMbps = Math.Round(s.NetTxPerSec * 8 / 1_000_000.0, 2),
        };
    }

    private void Sample()
    {
        try
        {
            var now = DateTime.UtcNow;
            var elapsed = Math.Max(0.5, (now - _lastSampleAt).TotalSeconds);
            _lastSampleAt = now;

            // Hazel keeps per-connection counters; sum the growth since the last sample. A client that left
            // in between only loses its last few seconds.
            long dIn = 0, dOut = 0, dInBytes = 0, dOutBytes = 0;
            var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
            foreach (var client in _clientManager.Clients)
            {
                if (client is not ClientBase cb || cb.Connection is not HazelConnection hc)
                {
                    continue;
                }

                var st = hc.InnerConnection.Statistics;
                if (st == null)
                {
                    continue;
                }

                var cur = ((long)st.MessagesReceived, (long)st.MessagesSent, (long)st.TotalBytesReceived, (long)st.TotalBytesSent);
                seen.Add(hc.InnerConnection);
                if (_lastCounters.TryGetValue(hc.InnerConnection, out var prev))
                {
                    dIn += Math.Max(0, cur.Item1 - prev.In);
                    dOut += Math.Max(0, cur.Item2 - prev.Out);
                    dInBytes += Math.Max(0, cur.Item3 - prev.InBytes);
                    dOutBytes += Math.Max(0, cur.Item4 - prev.OutBytes);
                }
                else
                {
                    dIn += cur.Item1;
                    dOut += cur.Item2;
                    dInBytes += cur.Item3;
                    dOutBytes += cur.Item4;
                }

                _lastCounters[hc.InnerConnection] = cur;
            }

            foreach (var gone in _lastCounters.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _lastCounters.Remove(gone);
            }

            var traffic = new Traffic(
                Math.Round(dIn / elapsed, 1),
                Math.Round(dOut / elapsed, 1),
                Math.Round(dInBytes * 8 / 1000.0 / elapsed, 1),
                Math.Round(dOutBytes * 8 / 1000.0 / elapsed, 1));

            var games = Games();
            var sys = _system.Current;
            var unix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var start = unix / BucketSeconds * BucketSeconds;
            var save = false;
            lock (_lock)
            {
                _traffic = traffic;
                if (_bucket != null && _bucket.Start != start)
                {
                    CloseBucket();
                    save = true;
                }

                _bucket ??= new Bucket(start);
                _bucket.Add(games.Sum(g => g.PlayerCount), games.Count, games.Count(IsPlaying), traffic, sys);
            }

            if (save)
            {
                SaveHistory();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "[Status] Sampling failed.");
        }
    }

    private void CloseBucket()
    {
        if (_bucket == null)
        {
            return;
        }

        _rows.Add(_bucket.ToRow());
        _bucket = null;
        var cutoff = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - HistoryHours * 3600;
        _rows.RemoveAll(r => r[0] < cutoff);
        if (_rows.Count > MaxRows)
        {
            _rows.RemoveRange(0, _rows.Count - MaxRows);
        }
    }

    private void LoadHistory()
    {
        try
        {
            if (!File.Exists(_historyFile))
            {
                return;
            }

            var rows = JsonSerializer.Deserialize<List<long[]>>(File.ReadAllText(_historyFile)) ?? new();
            var cutoff = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - HistoryHours * 3600;
            lock (_lock)
            {
                _rows.Clear();
                _rows.AddRange(rows.Where(r => r.Length == HistoryColumns.Length && r[0] >= cutoff).OrderBy(r => r[0]));
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Status] Could not read {File}; starting a new history.", _historyFile);
        }
    }

    private void SaveHistory()
    {
        try
        {
            List<long[]> rows;
            lock (_lock)
            {
                rows = _rows.ToList();
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_historyFile)!);
            var tmp = _historyFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(rows));
            File.Move(tmp, _historyFile, true);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "[Status] Could not save {File}.", _historyFile);
        }
    }

    /// <summary>One 5-minute bucket: peaks for players, rooms and traffic, averages for machine load.</summary>
    private sealed class Bucket
    {
        private int _samples;
        private long _players, _rooms, _playing, _inPps, _outPps, _inKbps, _outKbps;
        private double _cpu, _procCpu, _mem, _procMem, _rx, _tx;

        public Bucket(long start) => Start = start;

        public long Start { get; }

        public void Add(int players, int rooms, int playing, Traffic t, SystemMonitorService.Sample s)
        {
            _samples++;
            _players = Math.Max(_players, players);
            _rooms = Math.Max(_rooms, rooms);
            _playing = Math.Max(_playing, playing);
            _inPps = Math.Max(_inPps, (long)Math.Round(t.InPps));
            _outPps = Math.Max(_outPps, (long)Math.Round(t.OutPps));
            _inKbps = Math.Max(_inKbps, (long)Math.Round(t.InKbps));
            _outKbps = Math.Max(_outKbps, (long)Math.Round(t.OutKbps));
            _cpu += s.CpuPercent;
            _procCpu += s.ProcessCpuPercent;
            _mem += s.MemoryUsed / 1048576.0;
            _procMem += s.ProcessMemory / 1048576.0;
            _rx += s.NetRxPerSec * 8 / 1000.0;
            _tx += s.NetTxPerSec * 8 / 1000.0;
        }

        /// <summary>Row in <see cref="HistoryColumns" /> order; CPU columns are in tenths of a percent.</summary>
        public long[] ToRow()
        {
            var n = Math.Max(1, _samples);
            return new[]
            {
                Start, _players, _rooms, _playing, _inPps, _outPps, _inKbps, _outKbps,
                (long)Math.Round(_cpu / n * 10), (long)Math.Round(_procCpu / n * 10),
                (long)Math.Round(_mem / n), (long)Math.Round(_procMem / n),
                (long)Math.Round(_rx / n), (long)Math.Round(_tx / n),
            };
        }
    }
}
