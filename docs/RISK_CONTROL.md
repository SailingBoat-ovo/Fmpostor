# 风控系统与错误码说明 / Risk Control & Error Codes

[中文](#中文) · [English](#english)

---

## 中文

Fmpostor 内置面向私服服主的可开关风控系统，用于拦截多开、开小号窥屏、同网批量进房等风险行为。所有开关均保存在服务端目录下的 `webadmin_settings.json`，在 Web 管理面板「**服务器选项 → 🛡️ 风控系统**」修改后**立即生效**，无需重启服务端。

### 错误码速查表

| 错误码 | 触发规则 | 玩家端提示全文 | 默认状态 | 开关位置 |
|---|---|---|---|---|
| **`C01`** | **同 IP 重复登录检查**：同一公网 IP 地址下只要已有一名在线玩家位于任意房间内（不论账号、PUID 或好友码是否相同），第二个玩家尝试加入游戏即被拒绝。 | `[Fmpostor]风控系统`<br>`当前网络环境经风控系统检测后被禁止加入游戏，请更换网络环境重试`<br>`错误码：C01` | **关闭** | 管理面板 →「服务器选项」→「风控系统」→「同 IP 重复登录检查（错误码 C01）」 |

### `C01` 详细说明（给服主）

1. **判定口径**
   - 仅对比**当前在线且在任意未销毁房间内**的玩家（自动规范化 IPv4 与 IPv4-mapped IPv6，例如 `::ffff:1.2.3.4` 视作 `1.2.3.4`）。
   - **不区分账号**：即使第二台设备或第二个窗口使用完全不同的 Steam / Epic / 手机账号，只要出口 IP 相同都会触发 `C01`。
   - **跨房间生效**：同 IP 玩家 A 在房间 `AAAAAA` 时，同 IP 玩家 B 尝试加入 `AAAAAA`、`BBBBBB` 或自建新房进入都会触发 `C01`。
   - **不误伤断线重连保槽**：处于断线重连等待期（`IsAwaitingReconnect == true`）或已断开的连接不会计入在线冲突；不过若玩家客户端异常强杀、UDP 尚未超时断开（约 5 秒内）时立即重登，可能在超时前短暂触发一次 `C01`，数秒后重试即可。

2. **日志与审计**
   - 触发 `C01` 时，服务端会在控制台输出 `WRN` 日志：
     ```text
     [RiskControl][C01] Blocked duplicate IP join: <尝试玩家> (ClientId=..., IP=...) -> <目标房间>; existing online player: <已在线玩家> (ClientId=..., Game=<已在线房间>).
     ```
   - 同时会写入面板「对局行为 / 玩家日志」（类型为 `risk`）以及事件日志（`join_refused`），服主可以直接查出是哪两个玩家共享了同一 IP。

3. **注意事项（常见误拦截场景）**
   - 同一家庭 Wi-Fi、学生宿舍/校园网、网吧、公司出口或运营商大内网（CGNAT）下的多名真实玩家会共用同一个公网出口 IP。开启 `C01` 后，这些环境只允许同时在线 1 名玩家，其余玩家会收到 `C01` 提示（建议提醒玩家切换手机热点或更换网络环境）。
   - 若服务器前面挂了 UDP 转发/反代且未透传真实客户端 IP（所有连接显示为同一代理 IP），**请勿开启 `C01`**，否则除第一个进房的玩家外全服都会被拦截。

4. **接口与配置**
   - 配置文件：`webadmin_settings.json` 中的 `riskControl.blockDuplicateIp`（`true` / `false`）。
   - WebAdmin API：`GET /webadmin/api/settings/risk-control`、`POST /webadmin/api/settings/risk-control`（参数 `{"blockDuplicateIp": true}`，仅管理员）。

---

## English

Fmpostor includes an optional server-side risk-control system configurable from the WebAdmin panel (**Server Options → Risk Control**) and persisted in `webadmin_settings.json`. Changes take effect immediately without restarting the server.

### Error Code Reference

| Code | Rule | Exact In-Game Notice | Default | Toggle Location |
|---|---|---|---|---|
| **`C01`** | **Duplicate IP join block**: while any live connected player from an IP address is inside any active room on the server, a second player from the same IP (regardless of account / PUID / friend code) is blocked from joining. | `[Fmpostor]风控系统`<br>`当前网络环境经风控系统检测后被禁止加入游戏，请更换网络环境重试`<br>`错误码：C01` | **Off** | WebAdmin Panel → Server Options → Risk Control (`C01`) |

### Notes for Server Operators

- IPv4-mapped IPv6 addresses (`::ffff:x.x.x.x`) are normalized to IPv4 before comparison.
- Reserved reconnect slots (`IsAwaitingReconnect`) and closed connections are ignored so legitimate reconnects are not blocked by stale slots.
- Shared Wi-Fi, dorms, campuses, internet cafes, and CGNAT carriers share one public egress IP; warn affected players to switch networks (e.g., mobile hotspot) or disable `C01` if your community frequently plays from shared networks.
- **Do not enable `C01`** if a UDP proxy in front of Fmpostor masks all players behind one proxy IP.
- Every blocked attempt is logged to console (`[RiskControl][C01]`), event logs (`join_refused`), and player logs (`risk`) with both the blocked player and the already-online player/room.
- API: `GET/POST /webadmin/api/settings/risk-control` (`{"blockDuplicateIp": true|false}`, admin-only for POST).
