using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Fmpostor.Api.Events;
using Fmpostor.Api.Events.Managers;
using Fmpostor.Api.Events.Player;
using Fmpostor.Api.Games.Managers;
using Fmpostor.Api.Plugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace HelloPlugin;

/// <summary>Settings read from the "HelloPlugin" section of the server's config.json.</summary>
public sealed class HelloConfig
{
    public string Greeting { get; set; } = "Welcome!";

    public string PingCommand { get; set; } = "/ping";
}

/// <summary>The plugin itself. Exactly one per DLL, marked with [FmpostorPlugin].</summary>
[FmpostorPlugin("com.example.hello")]
public sealed class HelloPlugin : PluginBase
{
    private readonly ILogger<HelloPlugin> _logger;
    private readonly IEventManager _eventManager;
    private readonly IOptions<HelloConfig> _config;
    private IDisposable? _registration;

    public HelloPlugin(ILogger<HelloPlugin> logger, IEventManager eventManager, IOptions<HelloConfig> config)
    {
        _logger = logger;
        _eventManager = eventManager;
        _config = config;
    }

    public override ValueTask EnableAsync()
    {
        // [EventListener] methods on the plugin class only run after it registers itself.
        _registration = _eventManager.RegisterListener(this);
        _logger.LogInformation("HelloPlugin enabled, greeting: {Greeting}", _config.Value.Greeting);
        return default;
    }

    public override ValueTask DisableAsync()
    {
        _registration?.Dispose();
        _logger.LogInformation("HelloPlugin disabled");
        return default;
    }

    [EventListener]
    public void OnGameCreated(IGameCreatedEvent e)
    {
        _logger.LogInformation("Room {Code} created by {Host}", e.Game.Code, e.Host?.Name ?? "a plugin");
    }
}

/// <summary>Optional: at most one per DLL. Registers services, reads config, adds HTTP endpoints.</summary>
public sealed class HelloStartup : IPluginHttpStartup
{
    public void ConfigureHost(IHostBuilder host)
    {
        host.ConfigureServices((context, services) =>
            services.Configure<HelloConfig>(context.Configuration.GetSection("HelloPlugin")));
    }

    public void ConfigureServices(IServiceCollection services)
    {
        // Listener classes registered here receive events automatically.
        services.AddSingleton<IEventListener, ChatListener>();
    }

    public void ConfigureWebApplication(IApplicationBuilder app)
    {
        // GET http://<server>:22023/hello-plugin/status
        app.Map("/hello-plugin/status", branch => branch.Run(async context =>
        {
            var games = context.RequestServices.GetRequiredService<IGameManager>().Games.ToList();
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new
            {
                rooms = games.Count,
                players = games.Sum(g => g.PlayerCount),
            }));
        }));
    }
}

/// <summary>Replies "pong" privately to the ping command and greets players who spawn in a lobby.</summary>
public sealed class ChatListener : IEventListener
{
    private readonly ILogger<ChatListener> _logger;
    private readonly IOptions<HelloConfig> _config;

    public ChatListener(ILogger<ChatListener> logger, IOptions<HelloConfig> config)
    {
        _logger = logger;
        _config = config;
    }

    [EventListener]
    public async ValueTask OnPlayerChat(IPlayerChatEvent e)
    {
        if (!string.Equals(e.Message.Trim(), _config.Value.PingCommand, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Cancelling stops the message from reaching the other players.
        e.IsCancelled = true;

        try
        {
            await e.PlayerControl.SendChatToPlayerAsync("pong", e.PlayerControl);
        }
        catch (Exception ex)
        {
            // An exception thrown here would stop the remaining listeners of this event.
            _logger.LogWarning(ex, "Could not answer the ping command");
        }
    }

    [EventListener]
    public void OnPlayerSpawned(IPlayerSpawnedEvent e)
    {
        _logger.LogInformation("{Name} joined {Code}: {Greeting}", e.PlayerControl.PlayerInfo?.PlayerName, e.Game.Code, _config.Value.Greeting);
    }
}
