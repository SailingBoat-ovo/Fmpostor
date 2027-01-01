using System;
using System.Threading;
using System.Threading.Tasks;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Net;
using Fmpostor.Api.Net.Inner;
using Fmpostor.Api.Unity;
using Fmpostor.Server.Net.Inner.Objects;
using Microsoft.Extensions.Logging;

namespace Fmpostor.Server.Net.State
{
    internal partial class ClientPlayer : IClientPlayer
    {
        private readonly ILogger<ClientPlayer> _logger;
        private readonly Timer _spawnTimeout;
        private readonly int _spawnTimeoutTime;

        public ClientPlayer(ILogger<ClientPlayer> logger, ClientBase client, Game game, int timeOutTime)
        {
            _logger = logger;
            _spawnTimeout = new Timer(RunSpawnTimeout!, null, -1, -1);
            _spawnTimeoutTime = timeOutTime;

            Game = game;
            Client = client;
            Limbo = LimboStates.PreSpawn;
        }

        public ClientBase Client { get; }

        public Game Game { get; }

        /// <inheritdoc />
        public LimboStates Limbo { get; set; }

        public InnerPlayerControl? Character { get; internal set; }

        public bool IsHost => Game?.Host == this;

        /// <summary>
        ///     True while this player's connection is gone but their slot is
        ///     still reserved for a reconnect (grace period running).
        /// </summary>
        public bool Disconnected { get; internal set; }

        /// <inheritdoc />
        public bool IsAwaitingReconnect => Disconnected;

        /// <inheritdoc />
        public DateTimeOffset? ReconnectExpiresAt { get; internal set; }

        public string? Scene { get; internal set; }

        public RuntimePlatform? Platform { get; internal set; }

        public void InitializeSpawnTimeout()
        {
            try
            {
                _spawnTimeout.Change(_spawnTimeoutTime, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void DisableSpawnTimeout()
        {
            try
            {
                _spawnTimeout.Change(Timeout.Infinite, Timeout.Infinite);
            }
            catch (ObjectDisposedException)
            {
            }
        }

        public void DisposeSpawnTimeout()
        {
            try
            {
                _spawnTimeout.Change(Timeout.Infinite, Timeout.Infinite);
                _spawnTimeout.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        /// <inheritdoc />
        public bool IsOwner(IInnerNetObject netObject)
        {
            return Client.Id == netObject.OwnerId;
        }

        /// <inheritdoc />
        public ValueTask KickAsync()
        {
            return Game.HandleKickPlayer(Client.Id, false);
        }

        /// <inheritdoc />
        public ValueTask BanAsync()
        {
            return Game.HandleKickPlayer(Client.Id, true);
        }

        private async void RunSpawnTimeout(object state)
        {
            try
            {
                if (Character == null
                    && Client.Player == this
                    && Game.GameState != GameStates.Destroyed
                    && Game.TryGetPlayer(Client.Id, out _))
                {
                    _logger.LogInformation("{0} - Player {1} spawn timed out, kicking.", Game.Code, Client.Id);

                    await KickAsync();
                }
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Exception caught while kicking player for spawn timeout.");
            }
            finally
            {
                await _spawnTimeout.DisposeAsync();
            }
        }
    }
}
