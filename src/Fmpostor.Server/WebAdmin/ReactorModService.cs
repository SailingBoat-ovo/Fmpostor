using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Fmpostor.Api.Events.Client;
using Fmpostor.Api.Net;
using Impostor.Hazel;
using Microsoft.Extensions.Logging;

namespace Fmpostor.Server.WebAdmin;

/// <summary>
///     Parses the Reactor mod-handshake payload that modded clients append after the
///     normal Among Us handshake, replies with ModdedHandshakeS2C for Reactor V3 clients
///     (enabling CrowdedMod and other Reactor mods), and validates RequireOnAllClients mods.
///     Protocol reference: https://github.com/NuclearPowered/Reactor.Impostor
/// </summary>
public sealed class ReactorModService
{
    // "reactor" in ASCII (7 bytes), packed as upper 56 bits of a uint64 in little-endian.
    private const ulong ReactorMagic = 0x72656163746f72;
    internal const int ReactorProtocolV3 = 2;
    private const byte ReactorMessageFlagHandshake = 0;

    private readonly ILogger<ReactorModService> _logger;
    private readonly WebAdminSettingsService? _settings;
    private readonly ConcurrentDictionary<IHazelConnection, (ReactorModInfo Info, DateTime Time)> _pending = new();

    public ReactorModService(ILogger<ReactorModService> logger, WebAdminSettingsService? settings = null)
    {
        _logger = logger;
        _settings = settings;
    }

    /// <summary>
    ///     Parses the handshake data of a client connection event. Safe to call for
    ///     every connection; non-Reactor clients are simply skipped.
    /// </summary>
    public void ParseAndStore(IClientConnectionEvent e)
    {
        var reader = e.HandshakeData;
        var savedPos = reader.Position;

        try
        {
            reader.Seek(0);
            if (!SkipAuHandshake(reader))
            {
                return;
            }

            if (!TryFindReactorHeader(reader, out var protocolVersion))
            {
                return;
            }

            var mods = Array.Empty<ClientMod>();
            if (protocolVersion >= ReactorProtocolV3) // ReactorProtocolVersion.V3 = 2
            {
                mods = ReadModList(reader);
            }

            var info = new ReactorModInfo($"v{protocolVersion}", protocolVersion, mods);
            _pending[e.Connection] = (info, DateTime.UtcNow);

            if (mods.Length > 0)
            {
                _logger.LogInformation(
                    "ReactorMods {Name} has {Count} mod(s) (protocol {Proto}): {Mods}",
                    e.Connection.Client?.Name ?? "unknown",
                    mods.Length,
                    protocolVersion,
                    string.Join(", ", mods.Select(m => $"{m.Id} {m.Version}")));
            }
        }
        catch
        {
            // Not a Reactor client or parse error — silently skip.
        }
        finally
        {
            reader.Seek(savedPos);
        }
    }

    /// <summary>
    ///     Moves the parsed mod info (if any) into the client's Items dictionary
    ///     under "ReactorMods". Call after the client is registered.
    /// </summary>
    public void AttachToClient(IClient client)
    {
        if (client == null)
        {
            return;
        }

        // 连接在注册前已断开时 Connection 可能为 null; ConcurrentDictionary 遇 null 键会抛异常。
        if (client.Connection != null && _pending.TryRemove(client.Connection, out var entry))
        {
            client.Items["ReactorMods"] = entry.Info;
            return;
        }

        // Stale entries from connections that never got registered.
        var cutoff = DateTime.UtcNow - TimeSpan.FromMinutes(5);
        foreach (var kv in _pending)
        {
            if (kv.Value.Time < cutoff)
            {
                _pending.TryRemove(kv.Key, out _);
            }
        }
    }

    /// <summary>
    ///     Sends Reactor V3 ModdedHandshakeS2C to clients that presented a Reactor handshake,
    ///     preventing the "server doesn't support Reactor's modded handshake" warning and enabling
    ///     CrowdedMod / Reactor custom RPCs.
    /// </summary>
    public async ValueTask SendHandshakeResponseAsync(IClient client)
    {
        if (client?.Connection == null || !client.Connection.IsConnected)
        {
            return;
        }

        var lr = _settings?.CurrentLargeRoom;
        if (lr != null && !lr.ReactorHandshakeEnabled)
        {
            return;
        }

        if (!TryGetModInfo(client, out var info) || info.RawProtocolVersion != ReactorProtocolV3)
        {
            return;
        }

        using var writer = MessageWriter.Get(MessageType.Reliable);
        SerializeModdedHandshakeS2C(writer, "Fmpostor", WebAdminController.PluginVersion, 0);
        await client.Connection.SendAsync(writer);
    }

    internal static void SerializeModdedHandshakeS2C(IMessageWriter writer, string serverName, string serverVersion, int pluginCount)
    {
        writer.StartMessage(byte.MaxValue);
        writer.Write(ReactorMessageFlagHandshake);
        writer.Write(serverName);
        writer.Write(serverVersion);
        writer.WritePacked(pluginCount);
        writer.EndMessage();
    }

    /// <summary>
    ///     Validates Reactor RequireOnAllClients mods between a joining client and the room host.
    ///     Host-only mods (RequiredOnAllClients == false, e.g. EHR/TONE/TOHE) are unaffected.
    /// </summary>
    public bool ValidateJoinMods(IClient joiningClient, IClient? hostClient, out string? errorMessage)
    {
        errorMessage = null;

        if (joiningClient == null || hostClient == null || joiningClient.Id == hostClient.Id)
        {
            return true;
        }

        var lr = _settings?.CurrentLargeRoom;
        if (lr != null && !lr.EnforceRequiredMods)
        {
            return true;
        }

        var hostMods = TryGetModInfo(hostClient, out var hInfo) ? hInfo.Mods : Array.Empty<ClientMod>();
        var clientMods = TryGetModInfo(joiningClient, out var cInfo) ? cInfo.Mods : Array.Empty<ClientMod>();

        var clientMissing = hostMods
            .Where(m => m.RequiredOnAllClients && !clientMods.Any(c => c.Matches(m)))
            .ToArray();
        var hostMissing = clientMods
            .Where(m => m.RequiredOnAllClients && !hostMods.Any(h => h.Matches(m)))
            .ToArray();

        if (clientMissing.Length == 0 && hostMissing.Length == 0)
        {
            return true;
        }

        var sb = new StringBuilder();
        if (clientMissing.Length > 0)
        {
            var list = string.Join(", ", clientMissing.Select(m => m.FormatDisplay()));
            sb.Append("当前房间需要安装以下客户端模组才能加入：\n").Append(list);
            sb.Append("\nMissing required mod(s): ").Append(list);
        }

        if (hostMissing.Length > 0)
        {
            if (sb.Length > 0)
            {
                sb.Append('\n');
            }

            var list = string.Join(", ", hostMissing.Select(m => m.FormatDisplay()));
            sb.Append("房主未安装以下必需模组：\n").Append(list);
            sb.Append("\nHost is missing required mod(s): ").Append(list);
        }

        errorMessage = sb.ToString();
        return false;
    }

    public static bool TryGetModInfo(IClient? client, out ReactorModInfo info)
    {
        if (client != null && client.Items.TryGetValue("ReactorMods", out var obj) && obj is ReactorModInfo found)
        {
            info = found;
            return true;
        }

        info = null!;
        return false;
    }

    /// <summary>
    ///     Formats the stored mod list as "id version" strings, or an empty list.
    /// </summary>
    public static List<string> FormatMods(IClient client)
    {
        if (!TryGetModInfo(client, out var info))
        {
            return new List<string>();
        }

        return info.Mods.Select(m => m.RequiredOnAllClients ? $"{m.Id} {m.Version} (必需)" : $"{m.Id} {m.Version}").ToList();
    }

    private static bool SkipAuHandshake(IMessageReader reader)
    {
        // GameVersion (int32, 4 bytes)
        if (!CanRead(reader, 4))
        {
            return false;
        }

        reader.ReadInt32();

        // Name (Hazel string: packed int length + UTF-8 bytes)
        if (!TrySkipString(reader))
        {
            return false;
        }

        // LastNonce (uint32, 4 bytes)
        if (!CanRead(reader, 4))
        {
            return false;
        }

        reader.ReadUInt32();

        // Language (uint32, 4 bytes)
        if (!CanRead(reader, 4))
        {
            return false;
        }

        reader.ReadUInt32();

        // ChatMode (byte)
        if (!CanRead(reader, 1))
        {
            return false;
        }

        reader.ReadByte();

        // PlatformSpecificData (Hazel sub-message)
        if (!TrySkipMessage(reader))
        {
            return false;
        }

        // ProductUserId (Hazel string) — may be absent for older clients
        if (CanRead(reader, 1))
        {
            TrySkipString(reader);
        }

        // CrossplayFlags (uint32, 4 bytes) — may be absent for older clients
        if (CanRead(reader, 4))
        {
            reader.ReadUInt32();
        }

        return true;
    }

    // Scan remaining bytes for the Reactor header magic.
    private static bool TryFindReactorHeader(IMessageReader reader, out int protocolVersion)
    {
        protocolVersion = 0;

        while (reader.Position + 8 <= reader.Length)
        {
            var pos = reader.Position;
            var value = reader.ReadUInt64();
            var magic = value >> 8;

            if (magic == ReactorMagic)
            {
                protocolVersion = unchecked((byte)(value & 0xFF));
                return true;
            }

            // Not found at this position, advance by 1 byte and retry.
            reader.Seek(pos + 1);
        }

        return false;
    }

    private static ClientMod[] ReadModList(IMessageReader reader)
    {
        if (reader.Position >= reader.Length)
        {
            return Array.Empty<ClientMod>();
        }

        var modCount = reader.ReadPackedInt32();
        if (modCount < 0 || modCount > 512)
        {
            return Array.Empty<ClientMod>();
        }

        var mods = new ClientMod[modCount];

        for (var i = 0; i < modCount; i++)
        {
            var id = reader.ReadString();
            var version = reader.ReadString();
            var flags = reader.ReadUInt16();
            var requiredOnAll = (flags & 0x01) != 0;
            string? displayName = null;

            // When RequireOnAllClients flag is set, an extra display name string follows.
            if (requiredOnAll && reader.Position < reader.Length)
            {
                displayName = reader.ReadString();
            }

            mods[i] = new ClientMod(id, version, requiredOnAll, displayName);
        }

        return mods;
    }

    private static bool CanRead(IMessageReader reader, int count)
        => reader.Position + count <= reader.Length;

    private static bool TrySkipString(IMessageReader reader)
    {
        if (!CanRead(reader, 1))
        {
            return false;
        }

        var pos = reader.Position;
        var len = reader.ReadPackedInt32();

        if (len < 0 || reader.Position + len > reader.Length)
        {
            reader.Seek(pos);
            return false;
        }

        reader.Seek(reader.Position + len);
        return true;
    }

    private static bool TrySkipMessage(IMessageReader reader)
    {
        if (!CanRead(reader, 2))
        {
            return false;
        }

        var pos = reader.Position;
        var len = reader.ReadUInt16();

        if (reader.Position + len > reader.Length)
        {
            reader.Seek(pos);
            return false;
        }

        reader.Seek(reader.Position + len);
        return true;
    }
}

public sealed class ReactorModInfo
{
    public ReactorModInfo(string protocolVersion, IReadOnlyList<ClientMod> mods)
        : this(protocolVersion, 0, mods)
    {
    }

    public ReactorModInfo(string protocolVersion, int rawProtocolVersion, IReadOnlyList<ClientMod> mods)
    {
        ProtocolVersion = protocolVersion;
        RawProtocolVersion = rawProtocolVersion;
        Mods = mods;
    }

    public string ProtocolVersion { get; }

    public int RawProtocolVersion { get; }

    public IReadOnlyList<ClientMod> Mods { get; }
}

public sealed class ClientMod
{
    public ClientMod(string id, string version, bool requiredOnAllClients, string? displayName = null)
    {
        Id = id;
        Version = version;
        RequiredOnAllClients = requiredOnAllClients;
        DisplayName = displayName;
    }

    public string Id { get; }

    public string Version { get; }

    public bool RequiredOnAllClients { get; }

    public string? DisplayName { get; }

    public bool Matches(ClientMod other)
        => string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase)
           && string.Equals(Version, other.Version, StringComparison.OrdinalIgnoreCase);

    public string FormatDisplay()
        => $"{(string.IsNullOrWhiteSpace(DisplayName) ? Id : DisplayName)} ({Version})";
}