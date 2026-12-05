using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;

namespace Fmpostor.Server.WebAdmin;

/// <summary>
///     Panel API for the three event logs (players / rooms / chat) and the
///     host system monitor shown on the dashboard.
/// </summary>
[Route("/webadmin")]
[ApiController]
public class EventLogController : ControllerBase
{
    private readonly WebAdminAuthService _auth;
    private readonly EventLogService _events;
    private readonly SystemMonitorService _monitor;

    public EventLogController(WebAdminAuthService auth, EventLogService events, SystemMonitorService monitor)
    {
        _auth = auth;
        _events = events;
        _monitor = monitor;
    }

    private string? SessionUser()
    {
        string? token = null;
        if (Request.Cookies.TryGetValue("webadmin_token", out var cookie) && !string.IsNullOrEmpty(cookie))
        {
            token = cookie;
        }
        else
        {
            var header = Request.Headers["Authorization"].FirstOrDefault();
            if (!string.IsNullOrEmpty(header) && header.StartsWith("Bearer ", StringComparison.Ordinal))
            {
                token = header[7..];
            }
        }

        return _auth.ValidateSession(token);
    }

    private IActionResult Denied() => Unauthorized(new { success = false, message = "Not authenticated." });

    /// <summary>GET /webadmin/api/eventlogs/dates?kind=players|rooms|chat</summary>
    [HttpGet("api/eventlogs/dates")]
    public IActionResult Dates([FromQuery] string? kind)
    {
        if (SessionUser() == null)
        {
            return Denied();
        }

        var k = kind ?? EventLogService.PlayersKind;
        if (!EventLogService.Kinds.Contains(k))
        {
            return BadRequest(new { success = false, message = "Unknown log." });
        }

        return Ok(new
        {
            success = true,
            kind = k,
            today = DateTime.Now.ToString("yyyy-MM-dd"),
            folder = "logs/" + k,
            dates = _events.ListDates(k),
        });
    }

    /// <summary>POST /webadmin/api/eventlogs/query — newest first.</summary>
    [HttpPost("api/eventlogs/query")]
    public IActionResult Query([FromBody] JsonElement body)
    {
        if (SessionUser() == null)
        {
            return Denied();
        }

        static string? Str(JsonElement b, string name) =>
            b.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        var q = new EventLogService.Query
        {
            Kind = Str(body, "kind") ?? EventLogService.PlayersKind,
            Date = Str(body, "date"),
            Room = Str(body, "room"),
            Player = Str(body, "player"),
            Text = Str(body, "text"),
            Event = Str(body, "event"),
            Limit = body.TryGetProperty("limit", out var l) && l.TryGetInt32(out var li) ? li : 200,
        };
        if (Str(body, "after") is { Length: > 0 } after && DateTimeOffset.TryParse(after, out var a))
        {
            q.After = a;
        }

        if (!EventLogService.Kinds.Contains(q.Kind))
        {
            return BadRequest(new { success = false, message = "Unknown log." });
        }

        var records = _events.Search(q);
        return Ok(new { success = true, kind = q.Kind, count = records.Count, records });
    }

    /// <summary>GET /webadmin/api/eventlogs/chatrooms?date= — rooms that chatted that day.</summary>
    [HttpGet("api/eventlogs/chatrooms")]
    public IActionResult ChatRooms([FromQuery] string? date)
    {
        if (SessionUser() == null)
        {
            return Denied();
        }

        return Ok(new { success = true, rooms = _events.ChatRooms(date) });
    }

    /// <summary>GET /webadmin/api/eventlogs/download?kind=&amp;date= — the raw JSONL file.</summary>
    [HttpGet("api/eventlogs/download")]
    public IActionResult Download([FromQuery] string? kind, [FromQuery] string? date)
    {
        if (SessionUser() == null)
        {
            return Denied();
        }

        _events.Flush();
        var path = _events.ResolveFile(kind ?? "", date);
        if (path == null || !System.IO.File.Exists(path))
        {
            return NotFound(new { success = false, message = "No log for that day." });
        }

        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return File(stream, "application/x-ndjson", kind + "-" + Path.GetFileName(path));
    }

    /// <summary>GET /webadmin/api/system/monitor — host specs and live usage.</summary>
    [HttpGet("api/system/monitor")]
    public IActionResult SystemMonitor()
    {
        if (SessionUser() == null)
        {
            return Denied();
        }

        return Ok(_monitor.GetSnapshot());
    }
}
