using System;
using Microsoft.AspNetCore.Mvc;

namespace Fmpostor.Server.Http;

/// <summary>
///     Public, read-only server status for status pages and bots. No login, no player data:
///     only counts. Any website may read it (Access-Control-Allow-Origin: *).
/// </summary>
[ApiController]
public sealed class StatusController : ControllerBase
{
    private readonly ServerStatsService _stats;

    public StatusController(ServerStatsService stats)
    {
        _stats = stats;
    }

    /// <summary>GET /api/status — live counts, counters since start, uptime.</summary>
    [HttpGet("/api/status")]
    public IActionResult Status()
    {
        AllowAnyOrigin();
        var s = _stats.GetSnapshot();
        return Ok(new
        {
            online = true,
            games = s.Games,
            players = s.Players,
            totalConnectedClients = s.TotalConnectedClients,
            totalGames = s.TotalGames,
            publicGames = s.PublicGames,
            gamesInProgress = s.GamesInProgress,
            connectedClients = s.ConnectedClients,
            startedAt = s.StartedAt,
            uptimeSeconds = s.UptimeSeconds,
            serverTime = DateTimeOffset.UtcNow,
        });
    }

    /// <summary>GET /api/counts — the four fields older status pages read, under the same names.</summary>
    [HttpGet("/api/counts")]
    public IActionResult Counts()
    {
        AllowAnyOrigin();
        var s = _stats.GetSnapshot();
        return Ok(new
        {
            games = s.Games,
            players = s.Players,
            totalConnectedClients = s.TotalConnectedClients,
            totalGames = s.TotalGames,
        });
    }

    private void AllowAnyOrigin()
    {
        // Public data: readable from any status page even when WebAdmin.CorsAllowedOrigins restricts the panel API.
        Response.Headers["Access-Control-Allow-Origin"] = "*";
        Response.Headers["Cache-Control"] = "no-store";
    }
}
