using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Net.Manager;
using Fmpostor.Server.WebAdmin;
using Microsoft.Extensions.Logging;

namespace Fmpostor.Server.Http;

/// <summary>
///     When the friend-code lookup at login fails (gateway slow or briefly unreachable), the player
///     would keep a placeholder for the whole session, because the client caches its matchmaking
///     token and does not log in again until the game restarts. This retries the lookup a few
///     times in the background and, on success, puts the code into the identity tables and onto
///     the player's live connection (other players see it the next time the player info is sent).
/// </summary>
public sealed class FriendCodeRetryService
{
    private static readonly TimeSpan[] Delays =
    {
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(60),
        TimeSpan.FromMinutes(3),
    };

    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.OrdinalIgnoreCase);
    private readonly PlayerIdentityService _identities;
    private readonly IClientManager _clients;
    private readonly ILogger<FriendCodeRetryService> _logger;

    public FriendCodeRetryService(PlayerIdentityService identities, IClientManager clients, ILogger<FriendCodeRetryService> logger)
    {
        _identities = identities;
        _clients = clients;
        _logger = logger;
    }

    /// <summary>Starts the retries for <paramref name="puid" /> unless they are already running.</summary>
    /// <param name="puid">The player.</param>
    /// <param name="fetch">One lookup attempt; returns the friend code or null.</param>
    public void Schedule(string puid, Func<CancellationToken, Task<string?>> fetch)
    {
        if (string.IsNullOrEmpty(puid) || !_running.TryAdd(puid, 0))
        {
            return;
        }

        _ = RunAsync(puid, fetch);
    }

    private async Task RunAsync(string puid, Func<CancellationToken, Task<string?>> fetch)
    {
        try
        {
            for (var i = 0; i < Delays.Length; i++)
            {
                await Task.Delay(Delays[i]);

                string? code;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    code = await fetch(cts.Token);
                }
                catch (Exception ex)
                {
                    _logger.LogDebug("[Token] FriendCode retry {Attempt} for PUID={Puid} failed: {Error}", i + 1, puid, ex.Message);
                    continue;
                }

                if (string.IsNullOrEmpty(code) || PlayerIdentityService.IsPlaceholderFriendCode(code))
                {
                    continue;
                }

                Apply(puid, code);
                _logger.LogInformation("[Token] FriendCode for PUID={Puid} fetched on retry {Attempt}: {Fc}", puid, i + 1, code);
                return;
            }

            _logger.LogWarning("[Token] FriendCode for PUID={Puid} still unavailable after {Count} retries; the player shows without one until the next login", puid, Delays.Length);
        }
        finally
        {
            _running.TryRemove(puid, out _);
        }
    }

    private void Apply(string puid, string friendCode)
    {
        _identities.UpdateFriendCode(puid, friendCode);

        foreach (var client in _clients.Clients)
        {
            if (!string.Equals(client.Puid, puid, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(client.FriendCode) && !FriendCodeFilter.IsPlaceholder(client.FriendCode))
            {
                continue;
            }

            client.FriendCode = friendCode;
            client.Items["FriendCode"] = friendCode;
        }
    }
}
