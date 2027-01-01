using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Impostor.Hazel;
using Impostor.Hazel.Udp;
using Microsoft.Extensions.Logging;

namespace Fmpostor.Server.Net.Hazel
{
    /// <summary>
    ///     自己测每个连接的真实往返时间(RTT), 用于面板显示。
    /// </summary>
    /// <remarks>
    ///     为什么需要它:
    ///       网络库对外只给一个平均延迟 AveragePingMs, 而它在平滑时被
    ///       Math.Max(50, ...) 钳住 —— 局域网或同城玩家真实只有几毫秒, 面板也只能看到 50。
    ///       这个下限不能去掉: 网络库还用这个值计算"可靠包多久没确认就重发",
    ///       去掉的话低延迟连接的重发等待只剩几毫秒, 会造成大量重复发包。
    ///
    ///     做法:
    ///       每 2 秒给连接发一个网络库标准的保活 Ping 包(和网络库自己发的保活包完全相同,
    ///       所有客户端 —— 包括原版 —— 收到都会自动回确认), 发的时候挂一个"收到确认"的回调,
    ///       从发出到回调触发的时间就是真实往返时间。按 0.7/0.3 平滑, 不设下限。
    ///       用的是网络库内部的可靠发送方法(反射调用), 不改它的任何代码与行为。
    ///
    ///     安全规则:
    ///       · 面板主动查询(startIfMissing=true)才开始测; 后台日志快照只读取缓存不触发探测;
    ///       · 超过 30 秒没人继续查询面板就自动停止探测, 连接断开也会立即停止;
    ///       · 每次探测包如果在 DisconnectTimeout/2 (最多 1.8 秒)内未收到确认, 立刻从
    ///         reliableDataPacketsSent 原子摘除并回收, 绝不会触发 Hazel 的 5 秒可靠包超时断连;
    ///       · 任何一步失败都只是"没有这个读数", 绝不影响收发本身。
    /// </remarks>
    internal static class HazelRttProbe
    {
        private sealed class RttState
        {
            public double Smoothed = -1;
            public long UpdatedAt;
            public long LastQueriedAt;
            public int Running;
        }

        private static readonly ConditionalWeakTable<Connection, RttState> States = new();

        /// <summary>每个连接两次测量之间的间隔(毫秒)。</summary>
        private const int IntervalMs = 2000;

        /// <summary>样本多久不更新就视为过期(毫秒)。</summary>
        private const long StaleAfterMs = 30_000;

        /// <summary>面板多久不再查询就自动停止探测循环(毫秒)。</summary>
        private const long IdleStopAfterMs = 30_000;

        /// <summary>单次探针最长等待确认时间(毫秒), 远小于 Hazel 默认 5000ms DisconnectTimeout。</summary>
        private const int MaxProbeTimeoutMs = 1800;

        private const int MinProbeTimeoutMs = 400;

        /// <summary>网络库协议里的保活包类型。</summary>
        private const byte PingSendOption = 12;

        private static MethodInfo? _reliableSend;
        private static FieldInfo? _reliablePacketsField;
        private static bool _resolved;
        private static ILogger? _logger;

        /// <summary>找到网络库的可靠发送方法与未确认包表。找不到时整套探针不启用, 面板照旧走 ICMP / 平均值。</summary>
        public static void Initialize(ILogger logger)
        {
            _logger = logger;

            try
            {
                _reliableSend = typeof(UdpConnection).GetMethod(
                    "ReliableSend",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(byte), typeof(byte[]), typeof(Action) },
                    null);

                _reliablePacketsField = typeof(UdpConnection).GetField(
                    "reliableDataPacketsSent",
                    BindingFlags.Instance | BindingFlags.NonPublic);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "[Latency] 真实往返时间探针初始化失败。");
            }

            _resolved = true;

            if (Available)
            {
                logger.LogInformation("[Latency] 真实往返时间探针已启用: 面板延迟可以显示 50ms 以下的真实数值。");
            }
            else
            {
                logger.LogWarning("[Latency] 真实往返时间探针未启用: 网络库内部结构与预期不符, 面板延迟继续使用 ICMP / 平均值。");
            }
        }

        public static bool Available => _resolved && _reliableSend != null && _reliablePacketsField != null;

        /// <summary>
        ///     取这个连接的真实往返时间(毫秒, 已平滑)。
        ///     当 <paramref name="startIfMissing" /> 为 true 时按需启动探测; 为 false 时仅读取已有缓存, 不发包。
        /// </summary>
        public static int? TryGetRttMs(Connection? connection, bool startIfMissing = true)
        {
            if (!Available || connection is not UdpConnection udp)
            {
                return null;
            }

            var now = Environment.TickCount64;

            if (!States.TryGetValue(connection, out var state))
            {
                if (!startIfMissing)
                {
                    return null;
                }

                state = new RttState { LastQueriedAt = now };
                if (States.TryAdd(connection, state))
                {
                    StartLoopIfNeeded(udp, state);
                }

                return null;
            }

            if (startIfMissing)
            {
                Volatile.Write(ref state.LastQueriedAt, now);
                StartLoopIfNeeded(udp, state);
            }

            lock (state)
            {
                if (state.Smoothed < 0 || now - state.UpdatedAt > StaleAfterMs)
                {
                    return null;
                }

                return (int)Math.Round(state.Smoothed);
            }
        }

        private static void StartLoopIfNeeded(UdpConnection connection, RttState state)
        {
            if (connection.State != ConnectionState.Connected)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref state.Running, 1, 0) == 0)
            {
                _ = MeasureLoopAsync(connection, state);
            }
        }

        private static async Task MeasureLoopAsync(UdpConnection connection, RttState state)
        {
            try
            {
                while (connection.State == ConnectionState.Connected
                    && Environment.TickCount64 - Volatile.Read(ref state.LastQueriedAt) <= IdleStopAfterMs)
                {
                    await SendProbeAsync(connection, state);
                    await Task.Delay(IntervalMs);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogDebug(ex, "[Latency] RTT measurement loop ended.");
            }
            finally
            {
                Volatile.Write(ref state.Running, 0);
            }
        }

        private static async Task SendProbeAsync(UdpConnection connection, RttState state)
        {
            var stopwatch = Stopwatch.StartNew();
            var acked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            void OnAcknowledged()
            {
                var rtt = stopwatch.Elapsed.TotalMilliseconds;
                acked.TrySetResult(true);

                if (rtt < 0 || rtt > 10_000)
                {
                    return;
                }

                lock (state)
                {
                    state.Smoothed = state.Smoothed < 0 ? rtt : (state.Smoothed * 0.7) + (rtt * 0.3);
                    state.UpdatedAt = Environment.TickCount64;
                }
            }

            Action callback = OnAcknowledged;

            try
            {
                // 与网络库自己的保活包相同: [Ping][可靠编号 2 字节], 没有正文。
                if (_reliableSend!.Invoke(connection, new object[] { PingSendOption, Array.Empty<byte>(), callback }) is ValueTask pending)
                {
                    await pending;
                }

                var disconnectTimeout = connection.DisconnectTimeout;
                var timeoutMs = disconnectTimeout > 0
                    ? Math.Clamp(disconnectTimeout / 2, MinProbeTimeoutMs, MaxProbeTimeoutMs)
                    : MaxProbeTimeoutMs;

                if (!acked.Task.IsCompleted)
                {
                    await Task.WhenAny(acked.Task, Task.Delay(timeoutMs));
                }

                if (!acked.Task.IsCompleted)
                {
                    CancelUnackedProbe(connection, callback);
                }
            }
            catch
            {
                // 连接正在断开等情况: 清理可能残留的探针包即可。
                CancelUnackedProbe(connection, callback);
            }
        }

        /// <summary>
        ///     如果探针包在超时窗口内没有收到确认, 将其从 Hazel 的 reliableDataPacketsSent 原子摘除并回收,
        ///     保证 RTT 探针永远不会成为 Hazel 5 秒超时断连的诱因。
        /// </summary>
        internal static bool CancelUnackedProbe(UdpConnection connection, Action callback)
        {
            if (_reliablePacketsField?.GetValue(connection) is not ConcurrentDictionary<ushort, UdpConnection.Packet> sentPackets)
            {
                return false;
            }

            foreach (var kvp in sentPackets)
            {
                if (ReferenceEquals(kvp.Value.AckCallback, callback))
                {
                    if (sentPackets.TryRemove(new KeyValuePair<ushort, UdpConnection.Packet>(kvp.Key, kvp.Value)))
                    {
                        kvp.Value.AckCallback = null;
                        kvp.Value.Recycle();
                        return true;
                    }
                }
            }

            return false;
        }
    }
}
