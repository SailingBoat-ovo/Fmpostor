# HTTP 接口 / HTTP API

[中文](#中文) · [English](#english)

---

## 中文

本文列出 Fmpostor 服务端的全部 HTTP 接口。接口都在 `config.json` 里 `HttpServer` 的端口上（默认 TCP `22023`），下文的地址都以它为根，例如 `http://服务器地址:22023/api/status`。

### 目录

1. [约定](#1-约定)
2. [公开状态（无需登录）](#2-公开状态无需登录)
3. [游戏客户端接口](#3-游戏客户端接口)
4. [登录与会话](#4-登录与会话)
5. [面板接口一览](#5-面板接口一览)
6. [日志中心与系统监控](#6-日志中心与系统监控)
7. [QQ 群广播与 AstrBot 桥接](#7-qq-群广播与-astrbot-桥接)

### 1. 约定

- 请求和响应都是 JSON（UTF-8）。字段名是小驼峰（`gameCode`、`clientId`）。
- 面板接口（`/webadmin/api/...`）大多返回 `{"success": true|false, "message": "...", ...}`；少数列表接口直接返回数组（下表会注明）。
- **权限**一栏：
  - **公开**：不用登录。
  - **登录**：任意面板账号。
  - **管理员**：角色为 `admin` 的账号；普通账号调用返回 `403`。
  - **桥接口令**：AstrBot 插件专用，用请求头 `X-Bridge-Token`。
- 没登录或会话过期返回 `401`；登录失败次数过多返回 `429`。
- 默认管理员密码没改之前，除登录、改密码、退出外的面板接口都返回 `403` 和 `"mustChangePassword": true`。
- 请求体最大 128 KB，超过返回 `413`。

### 2. 公开状态（无需登录）

给状态页、机器人、监控脚本用，不用登录。任何网站都能直接用 `fetch` 读取（响应带 `Access-Control-Allow-Origin: *`），不受 `WebAdmin:CorsAllowedOrigins` 限制。

#### `GET /api/status`

可选参数 `?history=false`：不返回历史曲线，响应更小，适合频繁轮询。

```json
{
  "online": true,
  "version": "Max-830.0-20270102",
  "now": 1796521379,
  "startedAt": 1796440000,
  "uptimeSeconds": 81379,
  "current": {
    "players": 17, "rooms": 3, "waiting": 2, "playing": 1, "publicRooms": 2, "broadcastOffRooms": 1, "listedRooms": 1, "connectedClients": 21,
    "inPps": 1530.5, "outPps": 3120.2, "inMbps": 0.84, "outMbps": 2.95
  },
  "totals": { "connections": 1204, "roomsCreated": 311 },
  "rooms": [
    { "id": "a3f91b2c04e8", "code": "ABCDEF", "host": "小明", "players": 8, "max": 15, "state": "waiting", "map": "Skeld", "impostors": 2, "remark": "新手局", "hidden": false, "public": false, "broadcast": true, "lastEndedAt": 1796521100 },
    { "id": "9e40c71d8a52", "code": "", "host": "", "players": 6, "max": 15, "state": "playing", "map": "Polus", "impostors": 2, "remark": "", "hidden": true, "public": true, "broadcast": false, "lastEndedAt": 0 }
  ],
  "system": {
    "os": "linux", "cpuCores": 4, "cpuPercent": 12.5, "processCpuPercent": 3.1,
    "memoryUsedMb": 1830, "memoryTotalMb": 7940, "memoryPercent": 23, "processMemoryMb": 210,
    "netRxMbps": 1.2, "netTxMbps": 3.4
  },
  "history": {
    "bucketSeconds": 300,
    "hours": 36,
    "columns": ["time", "players", "rooms", "playing", "inPps", "outPps", "inKbps", "outKbps", "cpu", "processCpu", "memoryMb", "processMemoryMb", "netRxKbps", "netTxKbps"],
    "rows": [[1796520900, 17, 3, 1, 1820, 3400, 920, 3100, 125, 31, 1830, 210, 1200, 3400]]
  }
}
```

| 字段 | 含义 |
|---|---|
| `now` / `startedAt` / `uptimeSeconds` | 服务端当前时间、启动时间（Unix 秒）、已运行秒数 |
| `current.players` / `rooms` | 当前在房间里的玩家数 / 房间数 |
| `current.waiting` / `playing` | 等待中 / 正在对局的房间数 |
| `current.publicRooms` | 公开房间数 |
| `current.broadcastOffRooms` | 房主用 `#m off` 关掉广播的房间数 |
| `current.listedRooms` | 给出房号的房间数（广播开着，不受公开/私密影响） |
| `current.connectedClients` | 当前连着服务器的客户端数（包括还没进房间的） |
| `current.inPps` / `outPps` | 游戏流量：每秒收到 / 发出的包数（最近 10 秒平均） |
| `current.inMbps` / `outMbps` | 游戏流量带宽 |
| `totals.connections` / `roomsCreated` | 本次启动以来的游戏连接总数（重连会再算一次）/ 开房总数 |
| `rooms[]` | 当前房间。`id` 是 12 位小写十六进制稳定房间标识（不含房号信息）；`state` 为 `waiting` 或 `playing`；`remark` 是房主用 `#m 备注` 或 `/cdj send 备注` 写的备注；`lastEndedAt` 是最近一次对局结束的 Unix 秒级时间戳（未结束过为 `0`）。房号、房主与备注的可见性仅跟随 `broadcast`（`#m on` / `#m off`，新房间默认 `true`），`hidden` 严格等于 `!broadcast`（`hidden: true` 时不给出房号、房主和备注）；`public` 仅表示是否公开房间，不影响房号显示 |
| `system` | 服务器资源：CPU 使用率、本进程 CPU、内存、本进程内存、网卡带宽 |
| `history` | 最近 36 小时，每 5 分钟一行，列顺序见 `columns`。人数、房间、对局、流量取这 5 分钟的峰值；`cpu`、`processCpu` 是千分比（125 = 12.5%）；内存（MB）和网卡带宽（kbps）取平均。服务端没运行的时段没有行，可以据此算在线率。保存在 `logs/status-history.json`，重启后保留 |

#### `GET /`

纯文本，说明服务端在运行并给出版本号。

#### `GET /webadmin/api/ping` · `GET /webadmin/api/version`

`{"success":true,"message":"pong","time":"..."}` 与 `{"version":"Max-830.0-20270102"}`。

### 3. 游戏客户端接口

这些接口由 Among Us 客户端自己调用（登录换令牌、开房、找房），一般不需要手动调用。

| 方法 | 路径 | 说明 |
|---|---|---|
| POST | `/api/user` | 客户端登录换取匹配令牌，同时登记玩家身份（好友码、PUID），开启多端口分配时分配专属端口 |
| GET | `/api/games` | 房间列表（旧版客户端） |
| GET | `/api/games/filtered` | 按条件筛选的公开房间列表 |
| POST | `/api/games` | 开房前获取要连接的服务器地址和端口 |
| PUT | `/api/games` | 同上（另一种客户端调用方式） |
| GET | `/api/games/{gameId}` | 按房间号查房间 |

### 4. 登录与会话

#### `POST /webadmin/api/login`

```json
{ "username": "admin", "password": "你的密码" }
```

成功：

```json
{ "success": true, "message": "Login successful.", "role": "admin", "token": "…", "mustChangePassword": false }
```

之后每个请求带请求头 `Authorization: Bearer <token>`。会话 18 小时有效，服务端重启后失效。面板在同一域名下时也可以用 Cookie `webadmin_token`。用 Cookie 发起的跨站写请求会被拒绝（`403`），用 Bearer 令牌不受影响。

#### `POST /webadmin/api/logout`

使当前令牌失效。

#### `POST /webadmin/api/change-password`

`{"oldPassword":"…","newPassword":"…"}`，新密码至少 8 位。

### 5. 面板接口一览

下面所有路径都以 `/webadmin` 开头。「参数」一栏：`?x` 是查询参数，其余是 JSON 请求体字段。

#### 概况、玩家与房间

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/stats` | 登录 | | 房间数、在线人数 |
| GET | `/api/dashboard` | 登录 | | 数据大屏的全部统计 |
| GET | `/api/players` | 登录 | | 在线玩家**数组**：`clientId`、`playerName`、`ipAddress`、`friendCode`、`fid`、`productUserId`、`gameCode`、`isHost`、`isConnected`、`pingMs`、`deltaPort`（专属端口，0 = 没有）、`serverPort`（实际连接的服务器端口）、`remotePort`（玩家端源端口）、`platform`、`gameVersion`、`mods` |
| GET | `/api/games` | 登录 | | 房间**数组**：房间号、人数、`maxPlayers`、状态、房主、`isPublic`（是否公开）、`broadcast`（QQ 广播开关） |
| POST | `/api/games/visibility` | 管理员 | `gameCodes[]`（或 `gameCode`）、`isPublic` | 把房间设为公开 / 私密，与房主在大厅里切换相同；返回 `changed[]`（实际改动的房号） |
| POST | `/api/games/broadcast` | 管理员 | `gameCodes[]`（或 `gameCode`）、`enabled` | 房间的 QQ 广播开关，与房主的 `#m on` / `#m off` 相同；返回 `changed[]` |
| POST | `/api/games/max-players` | 管理员 | `gameCodes[]`（或 `gameCode`）、`maxPlayers` | 修改大厅房间最大人数上限（5~服务端配置上限，最高 127），与 `#maxplayers` 相同 |
| POST | `/api/kick` | 管理员 | `clientId`、`reason` | 踢出玩家 |
| POST | `/api/kick/batch` | 管理员 | `clientIds[]`、`gameCodes[]`、`reason` | 批量踢出玩家，或踢出整个房间的所有人 |
| POST | `/api/ban` | 管理员 | `clientId` | 封禁在线玩家（按好友码、PUID、FID、IP） |
| POST | `/api/chat/send` | 管理员 | `gameCode` 或 `gameCodes[]`、`message`、`targetClientIds[]` | 向房间发公屏消息；带 `targetClientIds` 时只发给这些玩家（私聊）。支持 Among Us 富文本 |

#### 封禁

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/bans` | 登录 | | 封禁名单**数组** |
| POST | `/api/ban/add` | 管理员 | `playerName`、`puid`、`friendCode`、`fid`、`ipAddress`、`reason`、`bannedBy` | 手动添加封禁（至少填一项身份信息） |
| POST | `/api/ban/remove` | 管理员 | `id` | 解除封禁 |

#### 举报、行为、战绩、足迹、复盘

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/reports` | 登录 | | 游戏内 /report 提交的举报 |
| POST | `/api/reports/status` | 管理员 | `id`、`status` | 修改处理状态 |
| POST | `/api/reports/remove` | 管理员 | `id` | 删除举报 |
| GET | `/api/player-logs` | 登录 | `?type`、`?search`、`?limit` | 对局行为（击杀、任务、会议、投票等） |
| GET | `/api/player-logs/types` | 登录 | | 行为类型列表 |
| GET | `/api/player-stats` | 登录 | | 玩家战绩 |
| POST | `/api/player-stats/reset` | 管理员 | | 清空战绩 |
| GET | `/api/footprints` | 登录 | `?search` | 玩家足迹（同一玩家用过的名字、IP、好友码） |
| POST | `/api/footprints/clear` | 管理员 | | 清空足迹 |
| GET | `/api/player-times` | 登录 | | 玩家在线时长、上次登录 |
| POST | `/api/player-times/clear` | 管理员 | | 清空在线时长 |
| GET | `/api/replays` · `/api/replays/files` | 登录 | | 对局复盘列表 |
| GET | `/api/replays/detail` | 登录 | `?file` | 单局复盘详情 |
| POST | `/api/replays/delete-all` | 管理员 | | 删除全部复盘 |

#### 断线重连

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/reconnect/current` | 登录 | | 正在等待重连的玩家 |
| GET | `/api/reconnect/logs` | 登录 | `?event`（reserved/resumed/expired/failed）、`?gameCode`、`?search`、`?limit` | 重连记录 |
| GET | `/api/reconnect/stats` | 登录 | | 重连成功率等统计 |
| GET | `/api/reconnect/events` | 登录 | | 事件类型列表 |
| POST | `/api/reconnect/clear` | 管理员 | | 清空重连记录 |

#### 服务器设置

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET / POST | `/api/settings/delta-ports` | 登录 / 管理员 | `enabled`、`start`、`end` | 多端口分配。GET 还返回端口池使用情况：`listenPort`、`total`、`available`、`unusablePorts`、`leases[]`（`port`、`puid`、`playerName`、`rooms`、`connections`、`allocatedAt`）、`onMainPort`、`onDeltaPort` |
| GET / POST | `/api/settings/features` | 登录 / 管理员 | `replaysEnabled`、`maxReplays`、`footprintsEnabled`、`roomCleanupEnabled`、`roomCleanupTtlMinutes` | 功能开关 |
| GET / POST | `/api/settings/risk-control` | 登录 / 管理员 | `blockDuplicateIp` | 风控系统开关：开启后拦截同 IP 第二个在线玩家加入并提示错误码 `C01`（详见 [RISK_CONTROL.md](RISK_CONTROL.md)） |
| GET / POST | `/api/settings/large-room` | 登录 / 管理员 | `enabled`、`maxPlayersLimit`、`packetSizeLimit`、`reactorHandshakeEnabled`、`enforceRequiredMods` | 百人房 / 超大房间设置（详见 [LARGE_ROOM.md](LARGE_ROOM.md)） |
| GET | `/api/codes` | 登录 | | 自定义房间码池 |
| POST | `/api/codes/add` · `/api/codes/remove` | 管理员 | `code` | 添加 / 删除房间码 |
| POST | `/api/codes/settings` | 管理员 | `enabled` | 开关房间码池 |
| GET | `/api/config` | 登录 | | 当前生效的部分配置（只读） |

#### 聊天管理

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/filter` | 登录 | | 违禁词列表与设置 |
| POST | `/api/filter/words/add` · `/api/filter/words/remove` | 管理员 | `word` | 添加 / 删除违禁词 |
| POST | `/api/filter/settings` | 管理员 | `enabled`、`tipMessage`、`autoMuteEnabled`、`violationLimit`、`muteDurationMinutes`、`muteMessage` | 过滤与自动禁言设置 |
| GET | `/api/filter/stats` | 管理员 | | 违禁词触发统计 |
| POST | `/api/filter/stats/clear` | 管理员 | `id` 或 `all: true` | 删除统计 |
| GET | `/api/welcome` | 登录 | | 欢迎语设置与列表 |
| POST | `/api/welcome/settings` | 管理员 | `enabled`、`delaySeconds`、`newPlayerMessage` | 欢迎语设置 |
| POST | `/api/welcome/messages/add` | 管理员 | `message` | 添加老玩家欢迎语 |
| POST | `/api/welcome/messages/remove` | 管理员 | `index` | 删除欢迎语 |
| GET / POST | `/api/hitokoto` | 登录 / 管理员 | `apiUrl`、`updateIntervalSeconds`、`customChance`、`customList`、`text`、`from` | 一言设置 |
| POST | `/api/hitokoto/refresh` | 管理员 | | 立即换一句 |
| GET | `/api/broadcast` | 登录 | | 定时广播设置与内容 |
| POST | `/api/broadcast/settings` | 管理员 | `enabled`、`intervalMinutes` | 定时广播设置 |
| POST | `/api/broadcast/messages/add` · `/remove` | 管理员 | `message` / `index` | 添加 / 删除广播内容 |
| POST | `/api/broadcast/send-now` | 管理员 | `message` | 立即向所有房间广播 |
| GET / POST | `/api/titles` | 登录 / 管理员 | `action`（setPlayer / removePlayer / updateSettings）、`friendCode`、`name`、`title`、`enableTitle`、`titlePosition`、`titleWithBrackets`、`htmlFormat` | 称号 |
| GET | `/api/chat/logs` · POST `/api/chat/logs` | 登录 | `gameDir`、`fileName` | 旧版聊天记录（`chatlog` 目录，已不再写入） |
| GET | `/api/connect/logs` · POST `/api/connect/logs` | 登录 | `fileName`、`filter` | 旧版连接日志（`connectlog` 目录，已不再写入） |

#### 定时任务

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/schedule` | 管理员 | | 任务列表 |
| POST | `/api/schedule` | 管理员 | `name`、`type`（send_chat / send_group_message / clear_player_stats / clear_footprints / clear_player_times / run_ai_prompt）、`message`、`gameCodes`、`intervalMinutes` 或 `dailyTime`（HH:mm）或 `runOnceAt` | 新建任务 |
| POST | `/api/schedule/toggle` | 管理员 | `id`、`enabled` | 启用 / 停用 |
| POST | `/api/schedule/run` | 管理员 | `id` | 立即执行 |
| POST | `/api/schedule/delete` | 管理员 | `id` | 删除 |

#### AI

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET / POST | `/api/ai/settings` | 管理员 | 面板与游戏内的接口地址、Key、模型、频率限制、系统提示词等 | AI 设置。GET 返回的 Key 已打码；POST 时传回打码值表示不修改 |
| POST | `/api/ai/chat` | 管理员 | `message`、`kind`、`context` | 面板 AI 对话 |
| POST | `/api/ai/chat-stream` | 管理员 | 同上 | 流式对话：每行一个 JSON 事件，最后是 `{"t":"done",…}` 或 `{"t":"error",…}` |
| POST | `/api/ai/web` | 管理员 | `query` 或 `url` | 联网搜索 / 读取网页正文 |
| GET | `/api/ai/context-info` | 登录 | | 当前对话上下文条数与上限 |
| POST | `/api/ai/context-clear` | 登录 | `?scope` | 清空对话上下文 |
| GET | `/api/ai/chats` | 管理员 | `?search`、`?source`（panel / ingame）、`?kind`、`?user`、`?date`、`?scope` | AI 对话记录 |

#### 账号、操作日志、更新

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/settings` | 登录 | | 当前账号与版本；管理员额外返回账号列表 |
| GET | `/api/users` | 管理员 | | 面板账号列表 |
| POST | `/api/users` | 管理员 | `username`、`password`、`role`（admin / user） | 添加账号 |
| DELETE | `/api/users` | 管理员 | `username` | 删除账号 |
| GET | `/api/logs` | 登录 | | 面板操作日志 |
| GET | `/api/update/check` | 管理员 | | 检查 GitHub 上的新版本 |
| POST | `/api/update/apply` | 管理员 | | 下载新版本并重启（不会覆盖 `config.json` 和 `webadmin_*.json`） |

### 6. 日志中心与系统监控

三类日志按天存成 JSONL（一行一条 JSON）：`logs/players/`（玩家进出）、`logs/rooms/`（房间）、`logs/chat/`（聊天），文件名是日期，例如 `2026-12-05.jsonl`。

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/eventlogs/dates` | 登录 | `?kind`（players / rooms / chat） | 有记录的日期列表 |
| POST | `/api/eventlogs/query` | 登录 | 见下 | 查询记录，最新的在前 |
| GET | `/api/eventlogs/chatrooms` | 登录 | `?date` | 某天有聊天的房间 |
| GET | `/api/eventlogs/download` | 登录 | `?kind`、`?date` | 下载当天的 JSONL 原文件 |
| GET | `/api/consolelogs/dates` | 登录 | | 有终端输出文件的日期（`logs/console/`），最新的在前 |
| GET | `/api/consolelogs/tail` | 登录 | `?date`（默认今天）、`?lines`（1–5000，默认 500）、`?search` | 当天最后若干行终端输出；`total` 是符合条件的总行数 |
| GET | `/api/consolelogs/download` | 登录 | `?date` | 下载当天的终端输出 `.log` 文件 |
| GET | `/api/system/monitor` | 登录 | | CPU 型号、内存、磁盘、网络、进程占用和最近 3 分钟曲线 |

`POST /webadmin/api/eventlogs/query`：

```json
{ "kind": "players", "date": "2026-12-05", "event": "leave", "room": "ABCDEF", "player": "小明", "text": "", "after": "2026-12-05T10:00:00+08:00", "limit": 200 }
```

除 `kind` 外都可省略。`limit` 取值 1–2000，默认 200。`player` 匹配名字、好友码、PUID、FID 或 IP。`event` 的取值：

- players：`join`、`leave`、`refused`（被封禁拒绝进入）
- rooms：`created`、`started`、`ended`、`closed`
- chat：`player`、`command`、`blocked`（违禁词拦截）、`intercepted`、`server`、`report_input`、`panel_public`、`panel_private`

响应 `{"success":true,"kind":"players","count":N,"records":[…]}`。玩家记录里的 `player` 是当时的完整快照，包括好友码、PUID、FID、IP 和端口、`serverPort`、平台、版本、延迟、模组、颜色和装扮、等级、身份、任务进度。离开记录另有 `reason`、`reasonText`、`sessionSeconds`；房间记录带房间设置和全部玩家。

### 7. QQ 群广播与 AstrBot 桥接

| 方法 | 路径 | 权限 | 参数 | 说明 |
|---|---|---|---|---|
| GET | `/api/monitor` | 管理员 | | 全部 QQ 设置，以及各模板的内置默认 |
| POST | `/api/monitor` | 管理员 | `enabled`、`astrBotUrl`、`astrBotApiKey`、`targetSessions[]`、`serverName`、`messageFormat`（markdown / plain）、`roomReportTemplate`、`statusReplyTemplate`、`roomLineTemplate`、`emptyRoomsText`、`statusTriggers[]`、`helpCommands[]`、`sessionIdCommands[]` | 保存。省略的字段不修改；模板与内置默认相同时按「未自定义」保存 |
| POST | `/api/monitor/preview` | 登录 | 见下 | 按真实发送的渲染方式预览模板 |
| POST | `/api/monitor/test` | 管理员 | `session` | 向一个会话发测试消息 |
| POST | `/api/monitor/bridge-token` | 管理员 | | 重新生成桥接口令 |
| GET | `/api/monitor/bstats` | 管理员 | | 广播发送统计 |
| POST | `/api/monitor/bstats/clear` | 管理员 | `id` 或 `all: true` | 删除统计 |
| GET | `/api/bot/commands` | 桥接口令 | | AstrBot 插件要转发的群命令 |
| POST | `/api/bot/command` | 桥接口令 | `session`、`senderId`、`senderName`、`text` | 插件转发一条群命令，响应里是要回复到群里的文字 |

**消息模板占位符**（只填原始数据，不带任何表情和格式，排版写在模板里）：

- 房间报告 / 状态回复：`{server}` 服务器名、`{count}` 房间数、`{time}` 时间（MM-dd HH:mm）、`{date}` 日期、`{rooms}` 房间列表
- 房间行模板（`{rooms}` 里每个房间套一次，可以多行）：`{code}` 房间号、`{players}` 人数、`{max}` 人数上限、`{host}` 房主、`{state}` 等待中 / 游戏中、`{public}` 公开 / 私密、`{map}` 地图、`{impostors}` 内鬼数、`{remark}` 备注。房间没有备注时，含 `{remark}` 的行整行不输出。
- 没有房间时 `{rooms}` 是 `emptyRoomsText`（默认「暂时没有在线房间」）。

`POST /webadmin/api/monitor/preview`：

```json
{ "kind": "report", "template": "### {server}\n\n{rooms}", "roomLineTemplate": "- **{code}** {players}/{max}", "emptyRoomsText": "", "format": "markdown", "serverName": "我的服务器" }
```

`kind` 取 `report`、`status` 或 `rows`（`rows` 只渲染房间列表）。有在线房间时用真实房间，否则用两个示例房间；响应 `{"success":true,"text":"…","sample":true,"format":"markdown"}`。

---

## English

This page lists every HTTP endpoint of the Fmpostor server. They all live on the `HttpServer` port from `config.json` (TCP `22023` by default), so every path below is relative to e.g. `http://your-server:22023`.

### Contents

1. [Conventions](#1-conventions)
2. [Public status (no login)](#2-public-status-no-login)
3. [Game client endpoints](#3-game-client-endpoints)
4. [Login and sessions](#4-login-and-sessions)
5. [Panel endpoints](#5-panel-endpoints)
6. [Log center and system monitor](#6-log-center-and-system-monitor)
7. [QQ group broadcasts and the AstrBot bridge](#7-qq-group-broadcasts-and-the-astrbot-bridge)

### 1. Conventions

- Requests and responses are JSON (UTF-8) with camelCase field names (`gameCode`, `clientId`).
- Panel endpoints (`/webadmin/api/...`) mostly answer `{"success": true|false, "message": "...", ...}`; a few list endpoints return a bare array (marked below).
- **Access**:
  - **public**: no login needed.
  - **login**: any panel account.
  - **admin**: accounts with role `admin`; other accounts get `403`.
  - **bridge**: the AstrBot plugin, authenticated with the `X-Bridge-Token` header.
- Missing or expired sessions get `401`; too many failed logins get `429`.
- Until the default admin password is changed, every panel endpoint except login, change-password and logout answers `403` with `"mustChangePassword": true`.
- Request bodies are capped at 128 KB (`413` beyond that).

### 2. Public status (no login)

For status pages, bots and monitoring scripts; no login. Any website can `fetch` it directly (`Access-Control-Allow-Origin: *`), regardless of `WebAdmin:CorsAllowedOrigins`.

#### `GET /api/status`

Optional `?history=false` leaves out the history, for a smaller answer when polling often.

The answer looks like the example in the Chinese section above.

| Field | Meaning |
|---|---|
| `now` / `startedAt` / `uptimeSeconds` | server clock, start time (Unix seconds), seconds running |
| `current.players` / `rooms` | players inside rooms / rooms right now |
| `current.waiting` / `playing` | rooms waiting / playing |
| `current.publicRooms` | public rooms |
| `current.broadcastOffRooms` | rooms whose host turned broadcasts off with `#m off` |
| `current.listedRooms` | rooms listed with their code (`broadcast: true`, regardless of public/private) |
| `current.connectedClients` | clients connected right now, including those not in a room yet |
| `current.inPps` / `outPps` | game traffic: packets received / sent per second (last 10 seconds) |
| `current.inMbps` / `outMbps` | game traffic bandwidth |
| `totals.connections` / `roomsCreated` | game connections (a reconnect counts again) / rooms created since this start |
| `rooms[]` | current rooms. `id` is a stable 12-char lowercase hex room identifier (contains no room code); `state` is `waiting` or `playing`; `remark` is the host's `#m` / `/cdj send` note; `lastEndedAt` is the Unix-second timestamp of the last round end (`0` if never ended). Visibility of code, host and remark follows `broadcast` (`#m on` / `#m off`, default `true`) only, with `hidden` equal to `!broadcast` (`hidden: true` blanks code, host and remark); `public` only reflects lobby privacy and no longer hides the room code |
| `system` | machine load: CPU, server process CPU, memory, server process memory, network bandwidth |
| `history` | the last 36 hours, one row per 5 minutes, columns as listed in `columns`. Players, rooms, games and traffic are the peak of those 5 minutes; `cpu` and `processCpu` are in tenths of a percent (125 = 12.5%); memory (MB) and network (kbps) are averages. Periods when the server was not running have no rows, so uptime can be derived from the gaps. Stored in `logs/status-history.json`, kept across restarts |

#### `GET /`

Plain text saying the server is running, with its version.

#### `GET /webadmin/api/ping` · `GET /webadmin/api/version`

`{"success":true,"message":"pong","time":"..."}` and `{"version":"Max-830.0-20270102"}`.

### 3. Game client endpoints

Called by the Among Us client itself (token exchange, hosting, finding rooms); you normally never call them by hand.

| Method | Path | Purpose |
|---|---|---|
| POST | `/api/user` | the client exchanges its login for a matchmaking token; the server records the player's identity (friend code, PUID) and, with delta ports on, leases a dedicated port |
| GET | `/api/games` | room list (older clients) |
| GET | `/api/games/filtered` | filtered public room list |
| POST | `/api/games` | server address and port to connect to before hosting |
| PUT | `/api/games` | same, other client call style |
| GET | `/api/games/{gameId}` | look a room up by code |

### 4. Login and sessions

#### `POST /webadmin/api/login`

```json
{ "username": "admin", "password": "your password" }
```

On success:

```json
{ "success": true, "message": "Login successful.", "role": "admin", "token": "…", "mustChangePassword": false }
```

Send `Authorization: Bearer <token>` on every following request. Sessions last 18 hours and end when the server restarts. A panel served from the same host may use the `webadmin_token` cookie instead; cross-site writes authenticated only by that cookie are rejected (`403`), Bearer tokens are not affected.

#### `POST /webadmin/api/logout`

Ends the current token.

#### `POST /webadmin/api/change-password`

`{"oldPassword":"…","newPassword":"…"}`; at least 8 characters.

### 5. Panel endpoints

All paths below start with `/webadmin`. In "Parameters", `?x` is a query parameter, everything else is a JSON body field.

#### Overview, players and rooms

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/stats` | login | | room and player counts |
| GET | `/api/dashboard` | login | | every dashboard statistic |
| GET | `/api/players` | login | | **array** of online players: `clientId`, `playerName`, `ipAddress`, `friendCode`, `fid`, `productUserId`, `gameCode`, `isHost`, `isConnected`, `pingMs`, `deltaPort` (dedicated port, 0 = none), `serverPort` (server port actually used), `remotePort` (player's source port), `platform`, `gameVersion`, `mods` |
| GET | `/api/games` | login | | **array** of rooms: code, players, `maxPlayers`, state, host, `isPublic`, `broadcast` (QQ broadcast switch) |
| POST | `/api/games/visibility` | admin | `gameCodes[]` (or `gameCode`), `isPublic` | make rooms public / private, like the host's lobby switch; returns `changed[]` (codes actually changed) |
| POST | `/api/games/broadcast` | admin | `gameCodes[]` (or `gameCode`), `enabled` | the rooms' QQ broadcast switch, like the host's `#m on` / `#m off`; returns `changed[]` |
| POST | `/api/games/max-players` | admin | `gameCodes[]` (or `gameCode`), `maxPlayers` | update waiting room max players (5..server cap, up to 127), like `#maxplayers` |
| POST | `/api/kick` | admin | `clientId`, `reason` | kick a player |
| POST | `/api/kick/batch` | admin | `clientIds[]`, `gameCodes[]`, `reason` | kick several players, or everyone in whole rooms |
| POST | `/api/ban` | admin | `clientId` | ban an online player (friend code, PUID, FID, IP) |
| POST | `/api/chat/send` | admin | `gameCode` or `gameCodes[]`, `message`, `targetClientIds[]` | public message to rooms; with `targetClientIds` only those players get it (private). Among Us rich text supported |

#### Bans

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/bans` | login | | **array** of bans |
| POST | `/api/ban/add` | admin | `playerName`, `puid`, `friendCode`, `fid`, `ipAddress`, `reason`, `bannedBy` | add a ban by hand (at least one identity field) |
| POST | `/api/ban/remove` | admin | `id` | lift a ban |

#### Reports, in-game actions, stats, footprints, replays

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/reports` | login | | reports filed with /report in game |
| POST | `/api/reports/status` | admin | `id`, `status` | change a report's status |
| POST | `/api/reports/remove` | admin | `id` | delete a report |
| GET | `/api/player-logs` | login | `?type`, `?search`, `?limit` | in-game actions (kills, tasks, meetings, votes…) |
| GET | `/api/player-logs/types` | login | | action types |
| GET | `/api/player-stats` | login | | player statistics |
| POST | `/api/player-stats/reset` | admin | | clear statistics |
| GET | `/api/footprints` | login | `?search` | footprints (names, IPs, friend codes a player has used) |
| POST | `/api/footprints/clear` | admin | | clear footprints |
| GET | `/api/player-times` | login | | play time and last login per player |
| POST | `/api/player-times/clear` | admin | | clear play time |
| GET | `/api/replays` · `/api/replays/files` | login | | replay list |
| GET | `/api/replays/detail` | login | `?file` | one replay |
| POST | `/api/replays/delete-all` | admin | | delete every replay |

#### Reconnects

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/reconnect/current` | login | | players currently awaited back |
| GET | `/api/reconnect/logs` | login | `?event` (reserved/resumed/expired/failed), `?gameCode`, `?search`, `?limit` | reconnect history |
| GET | `/api/reconnect/stats` | login | | success rate and other figures |
| GET | `/api/reconnect/events` | login | | event types |
| POST | `/api/reconnect/clear` | admin | | clear history |

#### Server settings

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET / POST | `/api/settings/delta-ports` | login / admin | `enabled`, `start`, `end` | delta ports. GET also returns pool usage: `listenPort`, `total`, `available`, `unusablePorts`, `leases[]` (`port`, `puid`, `playerName`, `rooms`, `connections`, `allocatedAt`), `onMainPort`, `onDeltaPort` |
| GET / POST | `/api/settings/features` | login / admin | `replaysEnabled`, `maxReplays`, `footprintsEnabled`, `roomCleanupEnabled`, `roomCleanupTtlMinutes` | feature toggles |
| GET / POST | `/api/settings/risk-control` | login / admin | `blockDuplicateIp` | risk control toggle: blocks a second concurrent player from the same IP with error code `C01` (see [RISK_CONTROL.md](RISK_CONTROL.md)) |
| GET / POST | `/api/settings/large-room` | login / admin | `enabled`, `maxPlayersLimit`, `packetSizeLimit`, `reactorHandshakeEnabled`, `enforceRequiredMods` | large room (16–127 players) settings (see [LARGE_ROOM.md](LARGE_ROOM.md)) |
| GET | `/api/codes` | login | | custom room code pool |
| POST | `/api/codes/add` · `/api/codes/remove` | admin | `code` | add / remove a code |
| POST | `/api/codes/settings` | admin | `enabled` | switch the pool on or off |
| GET | `/api/config` | login | | part of the active configuration (read only) |

#### Chat management

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/filter` | login | | banned words and settings |
| POST | `/api/filter/words/add` · `/api/filter/words/remove` | admin | `word` | add / remove a word |
| POST | `/api/filter/settings` | admin | `enabled`, `tipMessage`, `autoMuteEnabled`, `violationLimit`, `muteDurationMinutes`, `muteMessage` | filter and auto-mute settings |
| GET | `/api/filter/stats` | admin | | filter hit statistics |
| POST | `/api/filter/stats/clear` | admin | `id` or `all: true` | delete statistics |
| GET | `/api/welcome` | login | | welcome settings and messages |
| POST | `/api/welcome/settings` | admin | `enabled`, `delaySeconds`, `newPlayerMessage` | welcome settings |
| POST | `/api/welcome/messages/add` | admin | `message` | add a returning-player message |
| POST | `/api/welcome/messages/remove` | admin | `index` | remove one |
| GET / POST | `/api/hitokoto` | login / admin | `apiUrl`, `updateIntervalSeconds`, `customChance`, `customList`, `text`, `from` | quote settings |
| POST | `/api/hitokoto/refresh` | admin | | fetch a new quote now |
| GET | `/api/broadcast` | login | | timed broadcast settings and messages |
| POST | `/api/broadcast/settings` | admin | `enabled`, `intervalMinutes` | broadcast settings |
| POST | `/api/broadcast/messages/add` · `/remove` | admin | `message` / `index` | add / remove a message |
| POST | `/api/broadcast/send-now` | admin | `message` | broadcast to every room now |
| GET / POST | `/api/titles` | login / admin | `action` (setPlayer / removePlayer / updateSettings), `friendCode`, `name`, `title`, `enableTitle`, `titlePosition`, `titleWithBrackets`, `htmlFormat` | titles |
| GET | `/api/chat/logs` · POST `/api/chat/logs` | login | `gameDir`, `fileName` | old chat logs (`chatlog` folder, no longer written) |
| GET | `/api/connect/logs` · POST `/api/connect/logs` | login | `fileName`, `filter` | old connection logs (`connectlog` folder, no longer written) |

#### Scheduled tasks

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/schedule` | admin | | task list |
| POST | `/api/schedule` | admin | `name`, `type` (send_chat / send_group_message / clear_player_stats / clear_footprints / clear_player_times / run_ai_prompt), `message`, `gameCodes`, `intervalMinutes` or `dailyTime` (HH:mm) or `runOnceAt` | create a task |
| POST | `/api/schedule/toggle` | admin | `id`, `enabled` | enable / disable |
| POST | `/api/schedule/run` | admin | `id` | run now |
| POST | `/api/schedule/delete` | admin | `id` | delete |

#### AI

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET / POST | `/api/ai/settings` | admin | endpoints, keys, models, rate limits and system prompt for the panel and in-game AI | AI settings. Keys come back masked; posting a masked value means "unchanged" |
| POST | `/api/ai/chat` | admin | `message`, `kind`, `context` | panel AI chat |
| POST | `/api/ai/chat-stream` | admin | same | streamed chat: one JSON event per line, ending with `{"t":"done",…}` or `{"t":"error",…}` |
| POST | `/api/ai/web` | admin | `query` or `url` | web search / read a page |
| GET | `/api/ai/context-info` | login | | current context size and limit |
| POST | `/api/ai/context-clear` | login | `?scope` | clear the context |
| GET | `/api/ai/chats` | admin | `?search`, `?source` (panel / ingame), `?kind`, `?user`, `?date`, `?scope` | AI chat history |

#### Accounts, audit log, updates

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/settings` | login | | current account and version; admins also get the account list |
| GET | `/api/users` | admin | | panel accounts |
| POST | `/api/users` | admin | `username`, `password`, `role` (admin / user) | add an account |
| DELETE | `/api/users` | admin | `username` | delete an account |
| GET | `/api/logs` | login | | panel audit log |
| GET | `/api/update/check` | admin | | check GitHub for a newer release |
| POST | `/api/update/apply` | admin | | download the new release and restart (never replaces `config.json` or `webadmin_*.json`) |

### 6. Log center and system monitor

Three logs, one JSONL file per day (one JSON record per line): `logs/players/` (joins and leaves), `logs/rooms/` (rooms) and `logs/chat/`, named by date, e.g. `2026-12-05.jsonl`.

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/eventlogs/dates` | login | `?kind` (players / rooms / chat) | dates that have records |
| POST | `/api/eventlogs/query` | login | see below | query records, newest first |
| GET | `/api/eventlogs/chatrooms` | login | `?date` | rooms that chatted that day |
| GET | `/api/eventlogs/download` | login | `?kind`, `?date` | the day's raw JSONL file |
| GET | `/api/consolelogs/dates` | login | | days that have a terminal-output file (`logs/console/`), newest first |
| GET | `/api/consolelogs/tail` | login | `?date` (default today), `?lines` (1–5000, default 500), `?search` | the day's last lines of terminal output; `total` counts every matching line |
| GET | `/api/consolelogs/download` | login | `?date` | the day's terminal output as a `.log` file |
| GET | `/api/system/monitor` | login | | CPU model, memory, disks, network, process usage and a 3-minute history |

`POST /webadmin/api/eventlogs/query`:

```json
{ "kind": "players", "date": "2026-12-05", "event": "leave", "room": "ABCDEF", "player": "Bob", "text": "", "after": "2026-12-05T10:00:00+08:00", "limit": 200 }
```

Everything but `kind` is optional. `limit` is 1–2000 (default 200). `player` matches the name, friend code, PUID, FID or IP. `event` values:

- players: `join`, `leave`, `refused` (banned player turned away)
- rooms: `created`, `started`, `ended`, `closed`
- chat: `player`, `command`, `blocked` (banned word), `intercepted`, `server`, `report_input`, `panel_public`, `panel_private`

The answer is `{"success":true,"kind":"players","count":N,"records":[…]}`. A player record's `player` is the full snapshot at that moment: friend code, PUID, FID, IP and port, `serverPort`, platform, version, ping, mods, colour and cosmetics, level, role and task progress. Leaves also carry `reason`, `reasonText` and `sessionSeconds`; room records carry the room settings and every player.

### 7. QQ group broadcasts and the AstrBot bridge

| Method | Path | Access | Parameters | Purpose |
|---|---|---|---|---|
| GET | `/api/monitor` | admin | | every QQ setting plus each template's built-in default |
| POST | `/api/monitor` | admin | `enabled`, `astrBotUrl`, `astrBotApiKey`, `targetSessions[]`, `serverName`, `messageFormat` (markdown / plain), `roomReportTemplate`, `statusReplyTemplate`, `roomLineTemplate`, `emptyRoomsText`, `statusTriggers[]`, `helpCommands[]`, `sessionIdCommands[]` | save; omitted fields stay unchanged, a template equal to the built-in default is stored as "not customised" |
| POST | `/api/monitor/preview` | login | see below | preview a template exactly as it would be sent |
| POST | `/api/monitor/test` | admin | `session` | send a test message to one session |
| POST | `/api/monitor/bridge-token` | admin | | generate a new bridge token |
| GET | `/api/monitor/bstats` | admin | | broadcast delivery statistics |
| POST | `/api/monitor/bstats/clear` | admin | `id` or `all: true` | delete statistics |
| GET | `/api/bot/commands` | bridge | | group commands the AstrBot plugin should forward |
| POST | `/api/bot/command` | bridge | `session`, `senderId`, `senderName`, `text` | the plugin forwards a group command; the answer holds the text to post back |

**Template placeholders** (raw values only, no emoji or formatting; the layout lives in the template):

- Room report / status reply: `{server}` server name, `{count}` rooms, `{time}` time (MM-dd HH:mm), `{date}` date, `{rooms}` the room list
- Room line template (applied once per room inside `{rooms}`, several lines allowed): `{code}` room code, `{players}` players, `{max}` capacity, `{host}` host, `{state}` waiting / playing, `{public}` public / private, `{map}` map, `{impostors}` impostors, `{remark}` remark. Lines containing `{remark}` are skipped for rooms without a remark.
- With no rooms, `{rooms}` becomes `emptyRoomsText` (default "暂时没有在线房间").

`POST /webadmin/api/monitor/preview`:

```json
{ "kind": "report", "template": "### {server}\n\n{rooms}", "roomLineTemplate": "- **{code}** {players}/{max}", "emptyRoomsText": "", "format": "markdown", "serverName": "My server" }
```

`kind` is `report`, `status` or `rows` (`rows` renders only the room list). Live rooms are used when there are any, otherwise two sample rooms; the answer is `{"success":true,"text":"…","sample":true,"format":"markdown"}`.
