using System;
using System.Net;
using System.Threading.Tasks;
using Fmpostor.Api;
using Fmpostor.Api.Config;
using Fmpostor.Api.Net;
using Fmpostor.Server.WebAdmin;
using Impostor.Hazel;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fmpostor.Server.Net.Hazel
{
    internal class HazelConnection : IHazelConnection
    {
        private readonly ILogger<HazelConnection> _logger;
        private readonly AntiCheatConfig _antiCheatConfig;
        private readonly WebAdminSettingsService? _settingsService;

        public HazelConnection(Connection innerConnection, ILogger<HazelConnection> logger, IOptions<AntiCheatConfig> antiCheatOptions, WebAdminSettingsService? settingsService = null)
        {
            _logger = logger;
            _antiCheatConfig = antiCheatOptions.Value;
            _settingsService = settingsService;
            InnerConnection = innerConnection;
            innerConnection.DataReceived = ConnectionOnDataReceived;
            innerConnection.Disconnected = ConnectionOnDisconnected;
        }

        public Connection InnerConnection { get; }

        public IPEndPoint EndPoint => InnerConnection.EndPoint;

        public bool IsConnected => InnerConnection.State == ConnectionState.Connected;

        public IClient? Client { get; set; }

        public float AveragePing => InnerConnection is NetworkConnection networkConnection ? networkConnection.AveragePingMs : 0;

        /// <summary>
        ///     The value Hazel's own keep-alive round trip measured, ready for display.
        /// </summary>
        /// <remarks>
        ///     直接返回 Hazel 的值, 不做任何包装。
        ///
        ///     ⚠️ 这个值有 50ms 的下限: Hazel 平滑时用的是 Math.Max(50, ...)(已用 IL 确认),
        ///     所以真实只有几毫秒的连接这里也是 50。面板优先使用 HazelRttProbe 自己测的
        ///     真实往返时间, 这里只是最后的兜底。
        ///
        ///     0 表示"还没有可用样本"(未连接, 或仍是初始值), 由调用方显示为 "-"。
        /// </remarks>
        public int DisplayPingMs
        {
            get
            {
                if (!IsConnected)
                {
                    return 0;
                }

                var ping = AveragePing;

                // 仍是初始常量说明一次往返都还没测到, 显示 "500" 是假的。
                if (ping <= 0f || Math.Abs(ping - HazelPingInitialMs) < 0.01f)
                {
                    return 0;
                }

                return (int)Math.Round(ping);
            }
        }

        /// <summary>Hazel's initial value before any round trip has been measured.</summary>
        private const float HazelPingInitialMs = 500f;


        /// <summary>
        ///     <c>true</c> once the server itself closed this connection (kick, ban,
        ///     anti-cheat, panel kick with a reason, ...). Hazel's own timeouts and
        ///     socket errors never set it.
        /// </summary>
        /// <remarks>
        ///     服务器主动断开的连接都经过 <see cref="DisconnectAsync"/>; Hazel 内部的超时 /
        ///     网络错误直接在连接内部断开, 不经过这里。重连保槽靠它区分"被服务器断开"和"掉线"。
        /// </remarks>
        public bool ServerInitiatedDisconnect { get; private set; }

        public ValueTask SendAsync(IMessageWriter writer)
        {
            return InnerConnection.SendAsync(writer);
        }

        public ValueTask DisconnectAsync(string? reason, IMessageWriter? writer = null)
        {
            ServerInitiatedDisconnect = true;
            return InnerConnection.Disconnect(reason, writer as MessageWriter);
        }

        public void DisposeInnerConnection()
        {
            InnerConnection.Dispose();
        }

        private async ValueTask ConnectionOnDisconnected(DisconnectedEventArgs e)
        {
            if (Client != null)
            {
                await Client.HandleDisconnectAsync(e.Reason);
            }
        }

        private async ValueTask ConnectionOnDataReceived(DataReceivedEventArgs e)
        {
            if (Client == null)
            {
                return;
            }

            // Check raw message size against the configured limit.
            // Innersloth requires full packet ≤ 1200 bytes for standard <=15 rooms; for large rooms
            // (MaxPlayers > 15, e.g. 100-player lobbies), MeetingHud / batched GameData packets naturally
            // exceed 1203 bytes, so dynamically honor LargeRoomSettings.PacketSizeLimit.
            var maxPacketSize = _antiCheatConfig.PacketSizeLimit;
            if (Client.Player?.Game.Options.MaxPlayers > 15)
            {
                var largeRoom = _settingsService?.CurrentLargeRoom;
                var largeLimit = largeRoom is { Enabled: true, PacketSizeLimit: > 0 }
                    ? largeRoom.PacketSizeLimit
                    : 16384;
                if (largeLimit > maxPacketSize)
                {
                    maxPacketSize = largeLimit;
                }
            }

            if (e.Message.Length > maxPacketSize)
            {
                if (await Client.ReportCheatAsync(
                        new CheatContext("RootMessage"),
                        CheatCategory.PacketSize,
                        $"Received a message that is too large, length: {e.Message.Length}"))
                {
                    return;
                }
            }

            while (true)
            {
                if (e.Message.Position >= e.Message.Length)
                {
                    break;
                }

                using (var message = e.Message.ReadMessage())
                {
                    await Client.HandleMessageAsync(message, e.Type);
                }

                if (!IsConnected)
                {
                    break;
                }
            }
        }
    }
}
