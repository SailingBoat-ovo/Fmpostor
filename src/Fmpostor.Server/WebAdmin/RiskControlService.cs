using System;
using System.Net;
using Fmpostor.Api.Games.Managers;
using Fmpostor.Api.Innersloth;
using Fmpostor.Api.Net;

namespace Fmpostor.Server.WebAdmin;

public sealed record DuplicateIpConflict(
    string Ip,
    string ExistingGameCode,
    int ExistingClientId,
    string ExistingPlayerName);

/// <summary>
///     Server risk-control checks toggled from the WebAdmin panel (webadmin_settings.json).
/// </summary>
public sealed class RiskControlService
{
    /// <summary>Risk control error code for duplicate concurrent IP login/join.</summary>
    public const string ErrorCodeDuplicateIp = "C01";

    /// <summary>
    ///     In-game disconnect notice shown when a second concurrent player from the same IP is blocked.
    /// </summary>
    public const string DuplicateIpJoinBlockedMessage =
        "[Fmpostor]风控系统\n当前网络环境经风控系统检测后被禁止加入游戏，请更换网络环境重试\n错误码：C01";

    private readonly IGameManager _gameManager;
    private readonly WebAdminSettingsService _settings;

    public RiskControlService(IGameManager gameManager, WebAdminSettingsService settings)
    {
        _gameManager = gameManager;
        _settings = settings;
    }

    /// <summary>
    ///     Normalizes an IP address so IPv4-mapped IPv6 (e.g. ::ffff:1.2.3.4) matches IPv4 (1.2.3.4).
    /// </summary>
    public static string? NormalizeIp(IPAddress? address)
    {
        if (address == null)
        {
            return null;
        }

        return address.IsIPv4MappedToIPv6
            ? address.MapToIPv4().ToString()
            : address.ToString();
    }

    /// <summary>
    ///     Checks whether another live connected player (regardless of account) is already in any
    ///     non-destroyed room on this server from the same IP address.
    /// </summary>
    public DuplicateIpConflict? CheckDuplicateIpJoin(IClient joiningClient)
    {
        if (joiningClient == null || !_settings.GetRiskControl().BlockDuplicateIp)
        {
            return null;
        }

        var joiningIp = NormalizeIp(joiningClient.Connection?.EndPoint?.Address);
        if (string.IsNullOrEmpty(joiningIp))
        {
            return null;
        }

        foreach (var game in _gameManager.Games)
        {
            if (game.GameState == GameStates.Destroyed)
            {
                continue;
            }

            foreach (var other in game.Players)
            {
                if (other.Client.Id == joiningClient.Id)
                {
                    continue;
                }

                // Reserved reconnect slots / closed connections are not live online players.
                if (other.IsAwaitingReconnect || other.Client.Connection?.IsConnected != true)
                {
                    continue;
                }

                var otherIp = NormalizeIp(other.Client.Connection.EndPoint?.Address);
                if (string.Equals(joiningIp, otherIp, StringComparison.OrdinalIgnoreCase))
                {
                    var name = other.Character?.PlayerInfo?.PlayerName;
                    if (string.IsNullOrWhiteSpace(name))
                    {
                        name = other.Client.Name ?? string.Empty;
                    }

                    return new DuplicateIpConflict(joiningIp, game.Code.Code, other.Client.Id, name);
                }
            }
        }

        return null;
    }
}
