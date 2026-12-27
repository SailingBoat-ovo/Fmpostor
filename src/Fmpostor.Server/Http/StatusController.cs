using System;
using System.Linq;
using Fmpostor.Server.WebAdmin;
using Microsoft.AspNetCore.Mvc;

namespace Fmpostor.Server.Http;

/// <summary>
///     Public, read-only server status for status pages and bots. No login. Player names never appear
///     except the host of a room with broadcast enabled (#m on); rooms with #m off are listed without
///     code, host or remark. Any website may read it (Access-Control-Allow-Origin: *).
/// </summary>
[ApiController]
public sealed class StatusController : ControllerBase
{
    private readonly ServerStatsService _stats;

    public StatusController(ServerStatsService stats)
    {
        _stats = stats;
    }

    /// <summary>
    ///     GET /api/status — live counts, rooms, traffic, machine load and (unless history=false)
    ///     the last 36 hours in 5-minute buckets.
    /// </summary>
    [HttpGet("/api/status")]
    public IActionResult Status([FromQuery] bool history = true)
    {
        Response.Headers["Access-Control-Allow-Origin"] = "*";
        Response.Headers["Cache-Control"] = "no-store";

        var games = _stats.Games();
        var rooms = _stats.Rooms(games);
        var traffic = _stats.CurrentTraffic;
        var now = DateTimeOffset.UtcNow;
        var playing = games.Count(ServerStatsService.IsPlaying);

        return Ok(new
        {
            online = true,
            version = WebAdminController.PluginVersion,
            now = now.ToUnixTimeSeconds(),
            startedAt = _stats.StartedAt.ToUnixTimeSeconds(),
            uptimeSeconds = (long)(now - _stats.StartedAt).TotalSeconds,
            current = new
            {
                players = games.Sum(g => g.PlayerCount),
                rooms = games.Count,
                waiting = games.Count - playing,
                playing,
                publicRooms = games.Count(g => g.IsPublic),
                broadcastOffRooms = rooms.Count(r => !r.Broadcast),
                listedRooms = rooms.Count(r => !r.Hidden),
                connectedClients = _stats.ConnectedClients(),
                inPps = traffic.InPps,
                outPps = traffic.OutPps,
                inMbps = Math.Round(traffic.InKbps / 1000, 2),
                outMbps = Math.Round(traffic.OutKbps / 1000, 2),
            },
            totals = new
            {
                connections = _stats.TotalConnections,
                roomsCreated = _stats.TotalGamesCreated,
            },
            rooms = rooms.Select(r => new
            {
                id = r.Id,
                code = r.Code,
                host = r.Host,
                players = r.Players,
                max = r.Max,
                state = r.State,
                map = r.Map,
                impostors = r.Impostors,
                remark = r.Remark,
                hidden = r.Hidden,
                @public = r.Public,
                broadcast = r.Broadcast,
                lastEndedAt = r.LastEndedAt,
            }),
            system = _stats.SystemInfo(),
            history = history
                ? new
                {
                    bucketSeconds = ServerStatsService.BucketSeconds,
                    hours = ServerStatsService.HistoryHours,
                    columns = ServerStatsService.HistoryColumns,
                    rows = _stats.History(),
                }
                : null,
        });
    }
}
