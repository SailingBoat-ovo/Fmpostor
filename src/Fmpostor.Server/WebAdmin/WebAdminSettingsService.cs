using System;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fmpostor.Server.WebAdmin;

public class DeltaPortSettings
{
    public bool Enabled { get; set; } = true;
    public int Start { get; set; } = 22024;
    public int End { get; set; } = 22223;
}

public class ReplaySettings
{
    /// <summary>
    ///     Per-game replay recording (JSON under webadmin_replays/). Defaults to on.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Maximum number of replay files kept on disk (oldest removed first).
    /// </summary>
    public int MaxReplays { get; set; } = 100;
}

public class FootprintSettings
{
    /// <summary>
    ///     Per-player footprint tracking (session history, total online time, IPs).
    ///     Defaults to on. Storage is capped.
    /// </summary>
    public bool Enabled { get; set; } = true;
}

public class RoomCleanupSettings
{
    /// <summary>
    ///     Auto-destroy empty lobby rooms that have been empty for TtlMinutes.
    ///     Defaults to on.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Minutes an empty room may stay alive before cleanup.
    /// </summary>
    public int TtlMinutes { get; set; } = 10;
}

public class RiskControlSettings
{
    /// <summary>
    ///     When enabled, rejects a second concurrent player joining from the same IP address
    ///     (regardless of account) with risk control error code C01.
    ///     Defaults to false so shared Wi-Fi / campus / NAT networks are unaffected until enabled.
    /// </summary>
    public bool BlockDuplicateIp { get; set; } = false;
}

public class LargeRoomSettings
{
    /// <summary>
    ///     Enables 15+ player ("100-player room") server support: MTU-safe JoinedGame/Sync chunking,
    ///     relaxed color/packet-size checks in large rooms, Reactor V3 handshake &amp; Rpc255 pass-through,
    ///     and extended #maxplayers / #impostors limits.
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    ///     Maximum allowed MaxPlayers per room when large rooms are enabled (15..127, default 100).
    ///     127 is the signed-byte safe ceiling of the Among Us protocol.
    /// </summary>
    public int MaxPlayersLimit { get; set; } = 100;

    /// <summary>
    ///     Effective UDP packet size limit (bytes) for rooms with MaxPlayers &gt; 15 (default 16384).
    /// </summary>
    public int PacketSizeLimit { get; set; } = 16384;

    /// <summary>
    ///     Replies to Reactor V3 modded handshakes (ModdedHandshakeS2C) and allows Reactor custom RPC 255
    ///     (e.g. CrowdedMod SetColorRpc).
    /// </summary>
    public bool ReactorHandshakeEnabled { get; set; } = true;

    /// <summary>
    ///     Validates Reactor RequireOnAllClients mods on join so unmodded clients receive a clear prompt
    ///     instead of crashing when entering a CrowdedMod / Reactor large room.
    /// </summary>
    public bool EnforceRequiredMods { get; set; } = true;
}

public class WebAdminSettings
{
    public DeltaPortSettings DeltaPorts { get; set; } = new();
    public ReplaySettings Replays { get; set; } = new();
    public FootprintSettings Footprints { get; set; } = new();
    public RoomCleanupSettings RoomCleanup { get; set; } = new();
    public RiskControlSettings RiskControl { get; set; } = new();
    public LargeRoomSettings LargeRoom { get; set; } = new();
}

/// <summary>
///     Panel-editable server settings, persisted to webadmin_settings.json.
///     Values configured in config.json are used as initial defaults; once the
///     settings file exists it takes precedence (hot reloadable).
/// </summary>
public class WebAdminSettingsService
{
    private readonly string _filePath;
    private readonly ILogger<WebAdminSettingsService> _logger;
    private readonly object _lock = new();
    private WebAdminSettings _settings;
    private volatile LargeRoomSettings _largeRoomSnapshot = new();
    private long _fileVersion = -1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    public WebAdminSettingsService(IOptions<WebAdminConfig> config, ILogger<WebAdminSettingsService> logger)
    {
        _logger = logger;

        // Initial defaults come from config.json's WebAdmin section.
        _settings = new WebAdminSettings
        {
            DeltaPorts = new DeltaPortSettings
            {
                Enabled = config.Value.DeltaPortsEnabled,
                Start = config.Value.DeltaPortStart,
                End = config.Value.DeltaPortEnd,
            },
        };

        _filePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "webadmin_settings.json");
        Load();
    }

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
                var data = JsonSerializer.Deserialize<WebAdminSettings>(json, JsonOptions);
                if (data != null)
                {
                    // Merge: fields missing from an older settings file keep defaults,
                    // then the file is rewritten so new fields are persisted (auto-migration).
                    _settings.DeltaPorts = Normalize(data.DeltaPorts ?? new DeltaPortSettings
                    {
                        Enabled = _settings.DeltaPorts.Enabled,
                        Start = _settings.DeltaPorts.Start,
                        End = _settings.DeltaPorts.End,
                    });
                    _settings.Replays = data.Replays ?? new ReplaySettings();
                    _settings.Footprints = data.Footprints ?? new FootprintSettings();
                    _settings.RoomCleanup = data.RoomCleanup ?? new RoomCleanupSettings();
                    _settings.RiskControl = data.RiskControl ?? new RiskControlSettings();
                    _settings.LargeRoom = NormalizeLargeRoom(data.LargeRoom ?? new LargeRoomSettings());
                    RefreshLargeRoomSnapshot();

                    _fileVersion = GetFileVersion();
                    Save();
                    _logger.LogInformation(
                        "[Settings] Loaded webadmin settings (DeltaPorts={DPe} {DS}-{DE}, Replays={Re}, Footprints={Fe}, RoomCleanup={RCe}, BlockDuplicateIp={DupIp}, LargeRoom={LRe} max={LRm}).",
                        _settings.DeltaPorts.Enabled, _settings.DeltaPorts.Start, _settings.DeltaPorts.End,
                        _settings.Replays.Enabled, _settings.Footprints.Enabled, _settings.RoomCleanup.Enabled,
                        _settings.RiskControl.BlockDuplicateIp, _settings.LargeRoom.Enabled, _settings.LargeRoom.MaxPlayersLimit);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Settings] Failed to load {File}, using config defaults.", _filePath);
            }
        }
    }

    private static LargeRoomSettings NormalizeLargeRoom(LargeRoomSettings s)
    {
        s.MaxPlayersLimit = Math.Clamp(s.MaxPlayersLimit <= 0 ? 100 : s.MaxPlayersLimit, 15, 127);
        s.PacketSizeLimit = Math.Clamp(s.PacketSizeLimit <= 0 ? 16384 : s.PacketSizeLimit, 1203, 65535);
        return s;
    }

    private void RefreshLargeRoomSnapshot()
    {
        var lr = _settings.LargeRoom;
        _largeRoomSnapshot = new LargeRoomSettings
        {
            Enabled = lr.Enabled,
            MaxPlayersLimit = lr.MaxPlayersLimit,
            PacketSizeLimit = lr.PacketSizeLimit,
            ReactorHandshakeEnabled = lr.ReactorHandshakeEnabled,
            EnforceRequiredMods = lr.EnforceRequiredMods,
        };
    }

    /// <summary>
    ///     Lock-free snapshot of large-room settings for hot-path packet checks (no disk I/O).
    /// </summary>
    public LargeRoomSettings CurrentLargeRoom => _largeRoomSnapshot;

    /// <summary>
    ///     Effective per-room MaxPlayers ceiling (15 when large-room mode is disabled, or 15..127 when enabled).
    /// </summary>
    public int GetEffectiveMaxPlayersCap()
    {
        var lr = GetLargeRoom();
        return lr.Enabled ? Math.Clamp(lr.MaxPlayersLimit, 15, 127) : 15;
    }

    private static DeltaPortSettings Normalize(DeltaPortSettings s)
    {
        if (s.Start <= 0 || s.End < s.Start || s.End > 65535)
        {
            s.Start = 22024;
            s.End = 22223;
        }

        return s;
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

    public void Save()
    {
        lock (_lock)
        {
            try
            {
                var json = JsonSerializer.Serialize(_settings, JsonOptions);
                File.WriteAllText(_filePath, json);
                _fileVersion = GetFileVersion();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Settings] Failed to save {File}.", _filePath);
            }
        }
    }

    public DeltaPortSettings GetDeltaPorts()
    {
        lock (_lock)
        {
            TryReload();
            return new DeltaPortSettings
            {
                Enabled = _settings.DeltaPorts.Enabled,
                Start = _settings.DeltaPorts.Start,
                End = _settings.DeltaPorts.End,
            };
        }
    }

    public ReplaySettings GetReplays()
    {
        lock (_lock)
        {
            TryReload();
            return new ReplaySettings
            {
                Enabled = _settings.Replays.Enabled,
                MaxReplays = _settings.Replays.MaxReplays > 0 ? _settings.Replays.MaxReplays : 100,
            };
        }
    }

    public FootprintSettings GetFootprints()
    {
        lock (_lock)
        {
            TryReload();
            return new FootprintSettings { Enabled = _settings.Footprints.Enabled };
        }
    }

    public RoomCleanupSettings GetRoomCleanup()
    {
        lock (_lock)
        {
            TryReload();
            return new RoomCleanupSettings
            {
                Enabled = _settings.RoomCleanup.Enabled,
                TtlMinutes = _settings.RoomCleanup.TtlMinutes > 0 ? _settings.RoomCleanup.TtlMinutes : 10,
            };
        }
    }

    public RiskControlSettings GetRiskControl()
    {
        lock (_lock)
        {
            TryReload();
            return new RiskControlSettings
            {
                BlockDuplicateIp = _settings.RiskControl.BlockDuplicateIp,
            };
        }
    }

    public RiskControlSettings UpdateRiskControl(bool? blockDuplicateIp)
    {
        lock (_lock)
        {
            TryReload();
            if (blockDuplicateIp.HasValue)
            {
                _settings.RiskControl.BlockDuplicateIp = blockDuplicateIp.Value;
            }

            Save();
            _logger.LogInformation("[Settings] Risk control updated: BlockDuplicateIp={Enabled}",
                _settings.RiskControl.BlockDuplicateIp);
            return new RiskControlSettings
            {
                BlockDuplicateIp = _settings.RiskControl.BlockDuplicateIp,
            };
        }
    }

    public LargeRoomSettings GetLargeRoom()
    {
        lock (_lock)
        {
            TryReload();
            var lr = NormalizeLargeRoom(_settings.LargeRoom ?? new LargeRoomSettings());
            _settings.LargeRoom = lr;
            RefreshLargeRoomSnapshot();
            return new LargeRoomSettings
            {
                Enabled = lr.Enabled,
                MaxPlayersLimit = lr.MaxPlayersLimit,
                PacketSizeLimit = lr.PacketSizeLimit,
                ReactorHandshakeEnabled = lr.ReactorHandshakeEnabled,
                EnforceRequiredMods = lr.EnforceRequiredMods,
            };
        }
    }

    public LargeRoomSettings UpdateLargeRoom(
        bool? enabled = null,
        int? maxPlayersLimit = null,
        int? packetSizeLimit = null,
        bool? reactorHandshakeEnabled = null,
        bool? enforceRequiredMods = null)
    {
        lock (_lock)
        {
            TryReload();
            var lr = _settings.LargeRoom ?? new LargeRoomSettings();

            if (enabled.HasValue)
            {
                lr.Enabled = enabled.Value;
            }

            if (maxPlayersLimit.HasValue)
            {
                lr.MaxPlayersLimit = maxPlayersLimit.Value;
            }

            if (packetSizeLimit.HasValue)
            {
                lr.PacketSizeLimit = packetSizeLimit.Value;
            }

            if (reactorHandshakeEnabled.HasValue)
            {
                lr.ReactorHandshakeEnabled = reactorHandshakeEnabled.Value;
            }

            if (enforceRequiredMods.HasValue)
            {
                lr.EnforceRequiredMods = enforceRequiredMods.Value;
            }

            lr = NormalizeLargeRoom(lr);
            _settings.LargeRoom = lr;
            RefreshLargeRoomSnapshot();
            Save();
            _logger.LogInformation(
                "[Settings] LargeRoom updated: Enabled={Enabled}, MaxPlayersLimit={Max}, PacketSizeLimit={Pkt}, ReactorHandshake={RH}, EnforceRequiredMods={ERM}",
                lr.Enabled, lr.MaxPlayersLimit, lr.PacketSizeLimit, lr.ReactorHandshakeEnabled, lr.EnforceRequiredMods);
            return new LargeRoomSettings
            {
                Enabled = lr.Enabled,
                MaxPlayersLimit = lr.MaxPlayersLimit,
                PacketSizeLimit = lr.PacketSizeLimit,
                ReactorHandshakeEnabled = lr.ReactorHandshakeEnabled,
                EnforceRequiredMods = lr.EnforceRequiredMods,
            };
        }
    }

    /// <summary>
    ///     Updates storage/cleanup feature toggles (replays, footprints, room cleanup).
    /// </summary>
    public void UpdateFeatureSettings(bool? replaysEnabled = null, int? maxReplays = null, bool? footprintsEnabled = null, bool? roomCleanupEnabled = null, int? roomCleanupTtlMinutes = null)
    {
        lock (_lock)
        {
            TryReload();
            if (replaysEnabled.HasValue)
            {
                _settings.Replays.Enabled = replaysEnabled.Value;
            }

            if (maxReplays.HasValue && maxReplays.Value > 0)
            {
                _settings.Replays.MaxReplays = maxReplays.Value;
            }

            if (footprintsEnabled.HasValue)
            {
                _settings.Footprints.Enabled = footprintsEnabled.Value;
            }

            if (roomCleanupEnabled.HasValue)
            {
                _settings.RoomCleanup.Enabled = roomCleanupEnabled.Value;
            }

            if (roomCleanupTtlMinutes.HasValue && roomCleanupTtlMinutes.Value > 0)
            {
                _settings.RoomCleanup.TtlMinutes = roomCleanupTtlMinutes.Value;
            }

            Save();
        }
    }

    /// <summary>
    ///     Applies new delta port settings from the panel. Returns the normalized
    ///     values actually stored.
    /// </summary>
    public DeltaPortSettings UpdateDeltaPorts(bool? enabled, int? start, int? end)
    {
        lock (_lock)
        {
            TryReload();
            var s = _settings.DeltaPorts;

            if (enabled.HasValue)
            {
                s.Enabled = enabled.Value;
            }

            if (start.HasValue && start.Value > 0 && start.Value <= 65535)
            {
                s.Start = start.Value;
            }

            if (end.HasValue && end.Value > 0 && end.Value <= 65535)
            {
                s.End = end.Value;
            }

            s = Normalize(s);
            _settings.DeltaPorts = s;
            Save();
            _logger.LogInformation("[Settings] Delta ports updated: enabled={Enabled}, range={Start}-{End}",
                s.Enabled, s.Start, s.End);
            return new DeltaPortSettings { Enabled = s.Enabled, Start = s.Start, End = s.End };
        }
    }
}