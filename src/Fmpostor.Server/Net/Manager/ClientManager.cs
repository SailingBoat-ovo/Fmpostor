using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Fmpostor.Api.Config;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Manager;
using Impostor.Hazel;
using Fmpostor.Server.Events.Client;
using Fmpostor.Server.Net.Factories;
using Fmpostor.Server.WebAdmin;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fmpostor.Server.Net.Manager
{
    internal partial class ClientManager
    {
        private readonly ILogger<ClientManager> _logger;
        private readonly IEventManager _eventManager;
        private readonly ConcurrentDictionary<int, ClientBase> _clients;
        private readonly ICompatibilityManager _compatibilityManager;
        private readonly CompatibilityConfig _compatibilityConfig;
        private readonly IClientFactory _clientFactory;
        private readonly PlayerIdentityService _identityService;
        private readonly DeltaPortPoolService _portPool;
        private readonly LatencyProbeService _latencyProbe;
        private int _idLast;

        public ClientManager(ILogger<ClientManager> logger, IEventManager eventManager, IClientFactory clientFactory, ICompatibilityManager compatibilityManager, IOptions<CompatibilityConfig> compatibilityConfig, PlayerIdentityService identityService, DeltaPortPoolService portPool, LatencyProbeService latencyProbe)
        {
            _logger = logger;
            _eventManager = eventManager;
            _clientFactory = clientFactory;
            _identityService = identityService;
            _portPool = portPool;
            _latencyProbe = latencyProbe;
            _clients = new ConcurrentDictionary<int, ClientBase>();
            _compatibilityManager = compatibilityManager;
            _compatibilityConfig = compatibilityConfig.Value;

            if (_compatibilityConfig.AllowFutureGameVersions
                || _compatibilityConfig.AllowHostAuthority
                || _compatibilityConfig.AllowVersionMixing)
            {
                _logger.LogWarning("One or more compatibility options were enabled, please mention these when seeking support:");

                if (_compatibilityConfig.AllowFutureGameVersions)
                {
                    _logger.LogWarning("AllowFutureGameVersions, which allows future Among Us versions to connect that were unknown at the time this Impostor was built");
                }

                if (_compatibilityConfig.AllowHostAuthority)
                {
                    _logger.LogWarning("AllowHostAuthority, which allows game hosts to control more game features, but it uses less well tested code on the client, which causes some bugs");
                }

                if (_compatibilityConfig.AllowVersionMixing)
                {
                    _logger.LogWarning("AllowVersionMixing, which allows players to join games created on different game versions that they may not be 100% compatible with");
                }
            }
        }

        public IEnumerable<ClientBase> Clients => _clients.Values;

        public int NextId()
        {
            var clientId = Interlocked.Increment(ref _idLast);

            if (clientId < 1)
            {
                // Super rare but reset the _idLast because of overflow.
                _idLast = 0;

                // And get a new id.
                clientId = Interlocked.Increment(ref _idLast);
            }

            return clientId;
        }

        public async ValueTask RegisterConnectionAsync(IHazelConnection connection, string name, GameVersion clientVersion, Language language, QuickChatModes chatMode, PlatformSpecificData? platformSpecificData, int deltaPort = 0)
        {
            var versionCompare = _compatibilityManager.CanConnectToServer(clientVersion);
            if (versionCompare == ICompatibilityManager.VersionCompareResult.ServerTooOld && _compatibilityConfig.AllowFutureGameVersions && platformSpecificData != null)
            {
                _logger.LogWarning("Client connected using future version: {clientVersion} ({version}). Unsupported, continue at your own risk.", clientVersion.Value, clientVersion.ToString());
            }
            else if (versionCompare != ICompatibilityManager.VersionCompareResult.Compatible || platformSpecificData == null)
            {
                _logger.LogInformation("Client connected using unsupported version: {clientVersion} ({version})", clientVersion.Value, clientVersion.ToString());

                using var packet = MessageWriter.Get(MessageType.Reliable);

                var message = versionCompare switch
                {
                    ICompatibilityManager.VersionCompareResult.ClientTooOld => DisconnectMessages.VersionClientTooOld,
                    ICompatibilityManager.VersionCompareResult.ServerTooOld => DisconnectMessages.VersionServerTooOld,
                    ICompatibilityManager.VersionCompareResult.Unknown => DisconnectMessages.VersionUnsupported,
                    _ => throw new ArgumentOutOfRangeException(),
                };

                await connection.CustomDisconnectAsync(DisconnectReason.Custom, message);
                return;
            }

            // Warn when players connect using the +25 flag that disables server authority.
            // This changes game behaviour, so we'd like to know if it's in use.
            if (clientVersion.HasDisableServerAuthorityFlag)
            {
                if (!_compatibilityConfig.AllowHostAuthority)
                {
                    _logger.LogInformation("Player {Name} kicked because they requested host authority.", name);
                    await connection.CustomDisconnectAsync(DisconnectReason.Custom, DisconnectMessages.HostAuthorityUnsupported);
                    return;
                }

                _logger.LogInformation("Player {Name} connected with server authority disabled, please mention that this mode is in use when asking for support.", name);
            }

            if (name.Length > 10)
            {
                await connection.CustomDisconnectAsync(DisconnectReason.Custom, DisconnectMessages.UsernameLength);
                return;
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                await connection.CustomDisconnectAsync(DisconnectReason.Custom, DisconnectMessages.UsernameIllegalCharacters);
                return;
            }

            var client = _clientFactory.Create(connection, name, clientVersion, language, chatMode, platformSpecificData);
            var id = NextId();

            var clientIp = connection.EndPoint.Address.IsIPv4MappedToIPv6
                ? connection.EndPoint.Address.MapToIPv4().ToString()
                : connection.EndPoint.Address.ToString();

            // Look up identity from /api/user token exchange. The delta-port identity
            // takes priority: the port was allocated for this exact PUID during the
            // HTTP token exchange, so it cannot be confused with another player behind
            // the same NAT/CDN IP.
            var identity = deltaPort > 0
                ? _identityService.LookupByPort(deltaPort) ?? _identityService.Lookup(connection.EndPoint.Address)
                : _identityService.Lookup(connection.EndPoint.Address);

            if (identity != null)
            {
                // Filter placeholder friend codes (same as friend's filter)
                var fc = identity.FriendCode;
                if (PlayerIdentityService.IsPlaceholderFriendCode(fc))
                {
                    fc = string.Empty;
                }

                client.ProductUserId = identity.Puid;
                client.FriendCode = fc;
                client.Puid = identity.Puid;
                client.Items["ProductUserId"] = identity.Puid;
                client.Items["Puid"] = identity.Puid;
                client.Items["FriendCode"] = fc;
                client.Items["Fid"] = identity.Fid;

                // Keep the entries alive while the player is here, so a later reconnect that skips
                // the HTTP calls (network drop after a long game) still finds them.
                _identityService.Refresh(identity.Puid, connection.EndPoint.Address, deltaPort);

                _logger.LogInformation(
                    "[加入] {Name} ({Ip}) PUID:{Puid} FID:{Fid} FriendCode:{FC} Port:{Port}",
                    name, clientIp, identity.Puid, identity.Fid, string.IsNullOrEmpty(fc) ? "(auto)" : fc, deltaPort);
            }
            else
            {
                // 没对上身份: 一般是登录 (HTTPS) 记下的 IP 和游戏连接 (UDP) 的 IP 不同,
                // 比如 HTTPS 走了 CDN 而没拿到真实 IP, 或 HTTPS 走 IPv6、游戏走 IPv4。
                _logger.LogInformation(
                    "[加入] {Name} ({Ip}) PUID:(none) — no login identity for this IP (the client's last /api/user or /api/games call came from another address){Hint}",
                    name, clientIp,
                    deltaPort > 0 ? string.Empty : "; with IPv6 players, enable delta ports so identities match by port");
            }

            // Every connection that came in on a delta port holds that port's lease while
            // it is connected (whether or not the identity lookup succeeded), so the
            // listener is never torn down underneath a live connection.
            if (deltaPort > 0)
            {
                client.Items["DeltaPort"] = deltaPort;
                client.Items["ConnPort"] = deltaPort;   // kept after disconnect, for the panel and logs
                _portPool.AttachConnection(deltaPort);
            }

            client.Id = id;
            _logger.LogTrace("Client connected.");
            _clients.TryAdd(id, client);

            // 让延迟探测知道该测这个地址。ICMP 的结果比 Hazel 的平滑值精确
            // (Hazel 的 AveragePingMs 被 Math.Max(50,...) 钳住, 显示不出 50 以下)。
            _latencyProbe.Track(connection.EndPoint.Address);

            await _eventManager.CallAsync(new ClientConnectedEvent(connection, client));
        }

        public void Remove(IClient client)
        {
            _logger.LogTrace("Client disconnected.");
            _clients.TryRemove(client.Id, out _);

            // 停止对这个地址的探测。注意: 同一 IP 可能还有另一个连接,
            // 那种情况下探测结果被移除也只会让面板回退到 Hazel 的值, 不影响正确性。
            _latencyProbe.Untrack(client.Connection?.EndPoint?.Address);

            // Release this connection's hold on the delta port. The port stays leased to
            // the player for a while (reconnects land on the same port) and is freed only
            // after it has been idle; other connections on it are never affected.
            if (client.Items.Remove("DeltaPort", out var portObj) && portObj is int port && port > 0)
            {
                _portPool.ReleaseConnection(port);
            }

            // The identity stays valid for the full TTL after the player leaves, not after its last
            // HTTP call, so a reconnect right after a long game is still recognised.
            var connPort = client.Items.TryGetValue("ConnPort", out var cp) && cp is int p ? p : 0;
            _identityService.Refresh(client.Puid, client.Connection?.EndPoint?.Address, connPort);
        }

        public bool Validate(IClient client)
        {
            return client.Id != 0
                   && _clients.TryGetValue(client.Id, out var registeredClient)
                   && ReferenceEquals(client, registeredClient);
        }
    }
}
