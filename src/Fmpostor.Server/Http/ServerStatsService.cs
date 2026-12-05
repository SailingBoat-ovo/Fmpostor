using System;
using System.Linq;
using System.Threading;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Client;
using Fmpostor.Api.Games.Managers;
using Fmpostor.Api.Net.Manager;

namespace Fmpostor.Server.Http;

/// <summary>
///     Counters for the public status endpoint: how many client connections and rooms
///     there have been since this server process started, plus the live totals.
/// </summary>
public sealed class ServerStatsService : IEventListener
{
    private readonly IGameManager _gameManager;
    private readonly IClientManager _clientManager;
    private readonly DateTimeOffset _startedAt = DateTimeOffset.UtcNow;
    private long _connections;
    private long _gamesCreated;

    public ServerStatsService(IGameManager gameManager, IClientManager clientManager)
    {
        _gameManager = gameManager;
        _clientManager = clientManager;
    }

    [EventListener]
    public void OnClientConnected(IClientConnectedEvent e) => Interlocked.Increment(ref _connections);

    [EventListener]
    public void OnGameCreated(IGameCreatedEvent e) => Interlocked.Increment(ref _gamesCreated);

    public sealed record Snapshot(
        int Games,
        int Players,
        long TotalConnectedClients,
        long TotalGames,
        int PublicGames,
        int GamesInProgress,
        int ConnectedClients,
        DateTimeOffset StartedAt,
        long UptimeSeconds);

    public Snapshot GetSnapshot()
    {
        var games = _gameManager.Games.ToList();
        return new Snapshot(
            games.Count,
            games.Sum(g => g.PlayerCount),
            Interlocked.Read(ref _connections),
            Interlocked.Read(ref _gamesCreated),
            games.Count(g => g.IsPublic),
            games.Count(g => g.GameState is Fmpostor.Api.Innersloth.GameStates.Started or Fmpostor.Api.Innersloth.GameStates.Starting),
            _clientManager.Clients.Count(),
            _startedAt,
            (long)(DateTimeOffset.UtcNow - _startedAt).TotalSeconds);
    }
}
