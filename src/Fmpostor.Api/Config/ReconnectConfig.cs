namespace Fmpostor.Api.Config
{
    /// <summary>
    ///     Configuration for the disconnect-reconnect feature.
    ///     Everything is disabled by default so that existing deployments are
    ///     completely unaffected until an operator opts in.
    /// </summary>
    public class ReconnectConfig
    {
        public const string Section = "Reconnect";

        /// <summary>
        ///     Master switch. When false, not a single line of the reconnect
        ///     machinery runs and the server behaves exactly as before.
        /// </summary>
        public bool Enabled { get; set; } = false;

        /// <summary>
        ///     How long a disconnected player keeps their slot (character,
        ///     PlayerId, role, tasks, position) reserved. Within this window the
        ///     same identity may reconnect and resume its own body.
        /// </summary>
        public int GracePeriodSeconds { get; set; } = 45;

        /// <summary>
        ///     How long a captured mod-state snapshot stays valid: a blob older than
        ///     this is not snapshotted when the player disconnects (the reporting
        ///     clients stopped updating it long ago, so restoring it would put the
        ///     player back into an outdated mod state).
        /// </summary>
        public int SnapshotTtlSeconds { get; set; } = 120;

        /// <summary>
        ///     Maximum number of simultaneously reserved slots per game.
        /// </summary>
        public int MaxPendingSlotsPerGame { get; set; } = 16;

        /// <summary>
        ///     Allow clients that never answered the mod-state handshake to
        ///     reconnect as well. They still get vanilla state restored.
        /// </summary>
        public bool AllowVanillaClients { get; set; } = true;

        /// <summary>
        ///     Require the reconnecting connection to come from the same remote
        ///     IP address that disconnected.
        /// </summary>
        public bool RequireSameIp { get; set; } = false;

        /// <summary>
        ///     Only genuine network drops reserve a slot; deliberate kicks and
        ///     bans do not.
        /// </summary>
        /// <remarks>
        ///     Kicks and bans are always excluded (PlayerRemove's isBan / fromKick), and
        ///     so is a player who leaves on their own (the client sent a disconnect
        ///     request). With this on, every other disconnect the server makes itself
        ///     (anti-cheat, a panel kick with a reason, the host removing a player, ...)
        ///     is treated as a kick as well, so only Hazel timeouts and socket errors -
        ///     real network drops - keep a slot. Bans are never reserved.
        ///
        ///     For local testing, Game.KickReserveForTesting (a compile-time constant,
        ///     false in releases) lets kicks keep a slot so a kick can stand in for a
        ///     dropped connection.
        /// </remarks>
        public bool OnlyNetworkDrops { get; set; } = true;

        /// <summary>
        ///     Ask connected clients for a mod-state snapshot of a player when
        ///     that player disconnects.
        /// </summary>
        public bool CaptureModState { get; set; } = true;

        /// <summary>
        ///     Maximum accepted size of a single mod-state snapshot blob.
        /// </summary>
        public int MaxModStateBytes { get; set; } = 4096;

        /// <summary>
        ///     How long to wait, after a disconnect, for clients to answer the
        ///     mod-state request.
        /// </summary>
        /// <remarks>
        ///     OBSOLETE / unused: the "ask the remaining clients for a snapshot at
        ///     disconnect time" round trip was replaced by the always-on live cache
        ///     (clients report on a heartbeat, so the cache is already fresh when a
        ///     disconnect happens). Kept so existing configuration files keep binding.
        /// </remarks>
        public int ModStateCollectMs { get; set; } = 1500;

        /// <summary>
        ///     Minimum interval between two mod-state reports for one player.
        /// </summary>
        public int ModStateReportMinIntervalMs { get; set; } = 1000;

        /// <summary>
        ///     ⚠️ DEVELOPMENT / TESTING ONLY — keep false in production.
        ///
        ///     Normally the host never keeps a reserved slot: a resume always arrives on
        ///     a NEW ClientId while HostId is keyed by ClientId, so host ownership cannot
        ///     be handed back without real host migration.
        ///
        ///     Turning this on lets the host reserve a slot as well, which makes a
        ///     single-machine reconnect test possible (solo game where the player is the
        ///     host). After resuming, HostId still points at the OLD ClientId, so the
        ///     resumed player is treated as an ordinary player and cannot start rounds -
        ///     use it only to observe slot / role / body restore, e.g.:
        ///         "Reconnect": { "Enabled": true, "DevAllowHostReserve": true,
        ///                        "GracePeriodSeconds": 300 }
        /// </summary>
        public bool DevAllowHostReserve { get; set; } = false;

        /// <summary>
        ///     Let the host reconnect too (off by default).
        /// </summary>
        /// <remarks>
        ///     When the host drops from the network during a running round, the server
        ///     keeps the host's seat like any other player's and immediately hands the
        ///     host role to another connected player who has the reconnect add-on. The
        ///     other clients are told about the new host without removing the old host's
        ///     character, so the round goes on. The old host comes back into their seat
        ///     as an ordinary player; host ownership is not handed back.
        ///
        ///     Requirements: the round has started (not in the intro), and at least one
        ///     other connected player runs the add-on - that player becomes the host and
        ///     creates the returning player's body. Without such a player the host
        ///     leaves as before. Kicks, bans and leaving on purpose never keep a seat.
        ///
        ///     房主重连: 房主掉线时保留他的座位, 同时把房主交给另一名装了插件的在线玩家,
        ///     原房主回来后以普通玩家身份回到原座位。需要进游戏实测后再在正式环境开启。
        /// </remarks>
        public bool HostReconnect { get; set; } = false;

        /// <summary>
        ///     Whether a brand-new player may join a round that has already started,
        ///     as a neutral spectator. Off by default: joining a running round is
        ///     normally refused with "game has already started".
        /// </summary>
        /// <remarks>
        ///     A spectator has no side and no win condition, is always a ghost, and is
        ///     excluded from win checks. Players and spectators share the 32 player-id
        ///     budget (player ids are used as bit positions), so
        ///     <c>players + spectators &lt;= 32</c>.
        /// </remarks>
        public bool EnableSpectator { get; set; } = false;

        /// <summary>Upper bound on concurrent spectators in one game.</summary>
        public int MaxSpectators { get; set; } = 3;

        /// <summary>
        ///     Longest time after voting completes that joins into the running round are
        ///     still refused, in seconds (covers the result display, the exile animation
        ///     and the post-meeting respawn step).
        /// </summary>
        /// <remarks>
        ///     During a meeting the server turns away reconnects and spectator joins
        ///     before they touch any reserved slot. The meeting window starts when the
        ///     host spawns the meeting object and ends this many seconds after voting
        ///     completes (the meeting object itself is destroyed locally on every client,
        ///     so no despawn ever reaches the server). When the room's host mod reports
        ///     that the post-meeting scene is over, joins reopen 2 seconds after that
        ///     instead, if that is earlier. 0 disables the extra buffer.
        /// </remarks>
        public int MeetingJoinGraceSeconds { get; set; } = 17;

        /// <summary>
        ///     How long a resumed player must stay connected after their body appears
        ///     before the reserved slot is spent for good, in seconds.
        /// </summary>
        /// <remarks>
        ///     If the connection drops before that, the original slot (including the
        ///     captured mod state) is handed back, so the next attempt can still
        ///     restore the player. Kicks and bans never hand it back.
        /// </remarks>
        public int ResumeConfirmSeconds { get; set; } = 10;
    }
}
