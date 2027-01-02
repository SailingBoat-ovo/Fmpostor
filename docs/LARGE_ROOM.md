# 百人房 / 超大房间支持说明 / Large Room (16–127 Players) Guide

![Introducing Fmpostor Max830.0 — 100 Player Lobbies](images/fmpostor-max830-banner.jpg)

[中文](#中文) · [English](#english)

---

## 中文

Fmpostor 原生支持 **16 ~ 127 人超大房间（俗称“百人房”）**。Among Us 协议中玩家 `PlayerId` 及会议投票结构的安全有符号字节上限为 **127**（避免与投票特殊值 `252~255` 冲突），服务端默认上限为 **100 人**，可在 Web 管理面板「**服务器选项 → 🏟️ 百人房 / 超大房间支持**」中随时调整为 `15 ~ 127` 或关闭。

### 1. 服务端已内置的核心适配

普通 Impostor 服务端在超过 15~20 人时通常会遇到 UDP 超 MTU 丢包、颜色反作弊误踢、大包被踢、Reactor 模组报错等瓶颈。Fmpostor 已在服务端底层完整解决：

1. **MTU 安全自动分片（解决 20+ 人进房卡死/掉线）**
   - `JoinedGame`（Tag 7）：当房内已有玩家超过 14 人或单包超过安全阈值时，服务端保证将房主与首批玩家装入 `<= 950` 字节的 `JoinedGame + AlterGame`，其余在线玩家自动按 `<= 950` 字节分片通过 `JoinGame`（Tag 1）可靠包补发，避免单个 7KB+ UDP 巨包被路由器/NAT 丢弃。
   - `SyncServerObjectsAsync`：服务端权威模式下同步大量 `InnerPlayerInfo` 时自动按 `<= 950` 字节合并分批下发，大幅降低百人进房时的可靠包确认风暴。
   - `QueryPlatformIds`：平台数据查询超过 15 人时自动按每包 15 条分片。
2. **大房间反作弊与颜色自动放宽**
   - 原版色板仅 18 种颜色；当房间人数上限 `> 15` 或当前人数 `>= 18` 时，自动放宽 `ColorLimits`（允许重复颜色）与扩展颜色检查，避免第 19 名及之后的玩家被踢。
   - 当房间人数上限 `> 15` 时，单包体上限自动提升至配置值（默认 `16384` 字节，可在面板调整），避免百人会议 `MeetingHud` / `VotingComplete` 等大包触发 `PacketSize` 误踢；标准 ≤ 15 人房间继续严格执行 `config.json` 的 `PacketSizeLimit`（1203 字节）。
3. **内置 Reactor V3 握手响应与 `Rpc255` 透传**
   - 自动向使用 **Reactor V3**（如 **CrowdedMod** 等百人房客户端模组）的客户端回复 `ModdedHandshakeS2C`（标识为 `Fmpostor`），消除 Reactor 的“服务端不支持模组握手”弹窗。
   - 内置放行 Reactor 自定义 RPC（`RpcId = 255`，例如 CrowdedMod 的 `SetColorRpc`），即使开启 `AntiCheat` 也不会误踢。
   - 可选开启 `RequireOnAllClients` 必需模组校验：当房主安装了 CrowdedMod 等全员必需模组时，未安装该模组的原版客户端尝试进房会收到清晰的中英文缺失提示，而不是进房后直接黑屏/崩溃；**不影响 EHR / TONE / TOHE / TONX 等房主单端模组**（它们未标记 `RequireOnAllClients`）。
4. **游戏内命令与面板控制**
   - 房主在大厅发送 `#maxplayers 100`（支持 `5 ~ 服务端设定上限`）即可调整房间人数上限；发送 `#impostors 10`（别名 `#imp`）可突破原版 3 内鬼上限（最高 `MaxPlayers / 2`）。
   - 管理员也可在管理面板「**游戏房间**」列表直接点击大厅房间的「**改上限**」按钮实时调整人数上限。

### 2. 客户端配套要求（重要）

**原版未改装客户端无法直接游玩百人房**：原版 Among Us 的开房界面、大厅计数、色板以及会议投票格（`MeetingHud`）硬编码了 15 人布局，超过 15 人会导致客户端界面重叠甚至崩溃。

游玩百人房需要客户端安装支持 15+ 人及分页会议 UI 的客户端模组，例如：
- **[CrowdedMod](https://github.com/CrowdedMods/CrowdedMod)**（基于 BepInEx + Reactor，支持最高 127 人与会议/生命仪/变形菜单分页），或内置大房间分页机制的综合职业模组。
- 所有加入百人房的玩家均需安装相同版本的客户端模组，并连接到你的 Fmpostor 服务端。

### 3. 服主部署建议

- **开启多端口分配（Delta 端口池）**：建议端口范围大小 ≥ 预期峰值在线人数（默认 `22024 ~ 22223` 共 200 个端口，足够支撑 1~2 个百人房），并在服务器防火墙 / 云安全组放行对应 UDP 端口段。
- **带宽与性能**：Among Us 移动同步近似 `O(N²)` 广播，100 人同时移动时出站带宽约数 Mbps ~ 十余 Mbps，建议保证服务器拥有充足上行带宽（建议 ≥ 20 Mbps）与至少 2 核以上 CPU。
- **WebAdmin API**：
  - `GET / POST /webadmin/api/settings/large-room`（`enabled`、`maxPlayersLimit`、`packetSizeLimit`、`reactorHandshakeEnabled`、`enforceRequiredMods`）
  - `POST /webadmin/api/games/max-players`（`{"gameCodes":["ABCDEF"],"maxPlayers":100}`，仅管理员）

---

## English

Fmpostor natively supports **16–127 player large lobbies ("100-player rooms")**. The safe signed-byte ceiling for Among Us `PlayerId` and voting structures is **127** (avoiding collision with `VoteType` values `252–255`), and the default cap is **100** (configurable in WebAdmin → **Server Options → Large Room Support**).

### Server-Side Capabilities

1. **MTU-safe chunking**: `JoinedGame` (Tag 7) keeps the host + initial player slice within `<= 950` bytes and delivers remaining existing players in MTU-safe `JoinGame` (Tag 1) reliable chunks; `SyncServerObjectsAsync` batches server-owned spawns into `<= 950`-byte `GameDataTo` packets; `QueryPlatformIds` chunks at 15 players per packet.
2. **Large-room anti-cheat & color relaxation**: rooms with `MaxPlayers > 15` (or `>= 18` players) allow duplicate/extended colors without `ColorLimits` kicks and dynamically raise `PacketSizeLimit` (default `16384` bytes) for large meeting/sync payloads while keeping standard `<= 15`-player rooms unchanged.
3. **Built-in Reactor V3 handshake & `Rpc255` pass-through**: replies with `ModdedHandshakeS2C` for Reactor V3 clients (such as **CrowdedMod**), passes through Reactor custom RPC `255` (`SetColorRpc`), and optionally validates `RequireOnAllClients` mods on join (leaving host-only mods such as EHR/TONE/TOHE unaffected).
4. **In-game & panel controls**: hosts can use `#maxplayers <5..cap>` and `#impostors <1..max/2>` in the lobby; admins can also change any waiting room's limit from the Games tab (`POST /webadmin/api/games/max-players`).

### Client Requirement

Vanilla Among Us clients hardcode 15-player UI/meeting layouts. Every player joining a >15-player lobby needs a compatible client mod such as **[CrowdedMod](https://github.com/CrowdedMods/CrowdedMod)** (BepInEx + Reactor) or another mod providing paged meetings and 15+ player UI.
