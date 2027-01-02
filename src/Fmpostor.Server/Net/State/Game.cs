using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Fmpostor.Api.Config;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Games;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Innersloth.Customization;
using Fmpostor.Api.Innersloth.GameOptions;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Inner.Objects;
using Fmpostor.Api.Net.Manager;
using Fmpostor.Api.Net.Messages.S2C;
using Fmpostor.Server.Events;
using Fmpostor.Server.Net.Manager;
using Fmpostor.Server.Net.Reconnect;
using Fmpostor.Server.WebAdmin;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fmpostor.Server.Net.State
{
    internal partial class Game
    {
        private readonly ILogger<Game> _logger;
        private readonly IServiceProvider _serviceProvider;
        private readonly GameManager _gameManager;
        private readonly ClientManager _clientManager;
        private readonly ConcurrentDictionary<int, ClientPlayer> _players;
        private readonly HashSet<IPAddress> _bannedIps;
        private readonly IEventManager _eventManager;
        private readonly ICompatibilityManager _compatibilityManager;
        private readonly CompatibilityConfig _compatibilityConfig;
        private readonly TimeoutConfig _timeoutConfig;
        private readonly ReconnectConfig _reconnectConfig;
        private readonly ReconnectLogService _reconnectLogs;

        /// <summary>
        ///     Server-side registry of players that dropped and may reconnect
        ///     into their own body within the grace period.
        /// </summary>
        internal ReconnectRegistry Reconnect { get; }

        public Game(
            ILogger<Game> logger,
            IServiceProvider serviceProvider,
            GameManager gameManager,
            IPEndPoint publicIp,
            GameCode code,
            IGameOptions options,
            GameFilterOptions filterOptions,
            ClientManager clientManager,
            IEventManager eventManager,
            ICompatibilityManager compatibilityManager,
            IOptions<CompatibilityConfig> compatibilityConfig,
            IOptions<TimeoutConfig> timeoutConfig,
            IOptions<ReconnectConfig> reconnectConfig,
            ReconnectLogService reconnectLogs)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
            _gameManager = gameManager;
            _players = new ConcurrentDictionary<int, ClientPlayer>();
            _bannedIps = new HashSet<IPAddress>();

            PublicIp = publicIp;
            Code = code;
            HostId = -1;
            GameState = GameStates.NotStarted;
            GameNet = new GameNet();
            Options = options;
            FilterOptions = filterOptions;
            _clientManager = clientManager;
            _eventManager = eventManager;
            _compatibilityManager = compatibilityManager;
            _compatibilityConfig = compatibilityConfig.Value;
            _timeoutConfig = timeoutConfig.Value;
            _reconnectConfig = reconnectConfig.Value;
            _reconnectLogs = reconnectLogs;
            Reconnect = new ReconnectRegistry(_reconnectConfig, logger);
            Items = new ConcurrentDictionary<object, object>();
        }

        public IPEndPoint PublicIp { get; }

        public GameCode Code { get; }

        public bool IsPublic { get; private set; }

        public string? DisplayName { get; set; }

        public int HostId { get; private set; }

        /// <summary>
        ///     Optional preferred host used by <see cref="Game.State.MigrateHost" />
        ///     (set by the host-transfer feature /nexthost). Reset after use.
        /// </summary>
        public int? PreferredHostId { get; set; }

        public GameStates GameState { get; private set; }

        public IGameOptions Options { get; }

        public GameFilterOptions FilterOptions { get; }

        public IDictionary<object, object> Items { get; }

        public int PlayerCount => _players.Count;

        public ClientPlayer? Host => _players.GetValueOrDefault(HostId);

        public IEnumerable<IClientPlayer> Players => _players.Select(p => p.Value);

        public bool IsHostAuthoritive => Host != null && Host.Client.GameVersion.HasDisableServerAuthorityFlag;

        public Guid? ModGuid { get; internal set; }

        internal GameNet GameNet { get; }

        internal int GetEffectiveMaxPlayersCap()
        {
            var settings = _serviceProvider.GetService(typeof(WebAdminSettingsService)) as WebAdminSettingsService;
            return settings?.GetEffectiveMaxPlayersCap() ?? 127;
        }

        public bool TryGetPlayer(int id, [MaybeNullWhen(false)] out ClientPlayer player)
        {
            if (_players.TryGetValue(id, out var result))
            {
                player = result;
                return true;
            }

            player = default;
            return false;
        }

        public IClientPlayer? GetClientPlayer(int clientId)
        {
            return _players.TryGetValue(clientId, out var clientPlayer) ? clientPlayer : null;
        }

        internal async ValueTask StartedAsync()
        {
            if (GameState == GameStates.Starting)
            {
                foreach (var player in _players.Values)
                {
                    // Same nullable trap as the meeting-start walk in Game.Data.cs:
                    // a reserved (reconnecting) connection has no body yet, and this
                    // loop covers every player, so the '!' used to crash the server.
                    var character = player.Character;
                    if (character == null || GameNet.ShipStatus == null)
                    {
                        continue;
                    }

                    await character.NetworkTransform.SetPositionAsync(
                        player,
                        GameNet.ShipStatus.GetSpawnLocation(character, PlayerCount, true));
                }

                GameState = GameStates.Started;

                await _eventManager.CallAsync(new GameStartedEvent(this));
            }
        }

        /// <summary>Check if there are players using a color.</summary>
        /// <param name="color">The color to check for.</param>
        /// <param name="exceptBy">Exempt a player from being checked.</param>
        /// <returns>True if there is player other than exceptBy that uses that color.</returns>
        internal bool IsColorUsed(ColorType color, IInnerPlayerControl? exceptBy = null)
        {
            return Players.Any(p => p.Character != null &&
                               p.Character != exceptBy &&
                               p.Character.PlayerInfo != null &&
                               p.Character.PlayerInfo.CurrentOutfit.Color == color);
        }

        private ValueTask BroadcastJoinMessage(IMessageWriter message, bool clear, ClientPlayer player)
        {
            Message01JoinGameS2C.SerializeJoin(message, clear, Code, player, HostId);

            return SendToAllExceptAsync(message, player.Client.Id);
        }

        private IEnumerable<IHazelConnection> GetConnections(Func<IClientPlayer, bool> filter)
        {
            return Players
                .Where(filter)
                .Select(p => p.Client.Connection)
                .Where(c => c != null && c.IsConnected)!;
        }
    }
}

