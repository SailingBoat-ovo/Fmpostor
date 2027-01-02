# 更新日志 / Changelog

[中文](#中文) · [English](#english)

---

## 中文

### Max-830.0-20270102

上一版本：Max-821.4-20270101。可在面板「自动更新」一键升级。升级不会改动 config.json 和 webadmin_*.json。

#### 🛡️ 风控系统：同 IP 重复登录检查（错误码 `C01`）

- 管理面板「服务器选项 → 风控系统」新增**同 IP 重复登录检查**开关（保存在 `webadmin_settings.json`，默认关闭，保存立即生效，支持 `GET/POST /webadmin/api/settings/risk-control`）。
- 开启后，只要全服任意未销毁房间内已有同一公网 IP 的在线玩家（自动统一 IPv4 与 `::ffff:x.x.x.x`），不论账号/PUID/好友码是否相同，第二个玩家加入游戏即被拦截并收到提示：`[Fmpostor]风控系统 / 当前网络环境经风控系统检测后被禁止加入游戏，请更换网络环境重试 / 错误码：C01`。
- 断线重连保槽（`IsAwaitingReconnect`）与已断开连接不计入在线冲突；拦截记录同步写入控制台日志、事件日志与玩家日志（`risk`）。详细说明见 [docs/RISK_CONTROL.md](docs/RISK_CONTROL.md)。

#### 🏟️ 百人房 / 超大房间原生支持（16 ~ 127 人）

- **MTU 安全自动分片**：
  - `JoinedGame`（Tag 7）在超过 14 名已有玩家或单包超安全阈值时自动将房主与首批玩家装入 `<= 950` 字节首包，其余玩家按 `<= 950` 字节分片通过 `JoinGame`（Tag 1）可靠包送达，避免百人进房超 MTU 丢包；≤ 15 人普通房间保持原单包格式。
  - `SyncServerObjectsAsync` 合并批量下发 `GameDataTo`（`<= 950` 字节/包），`QueryPlatformIds` 超过 15 人自动按 15 条/包分片。
- **大房间反作弊与颜色自适应**：人数上限 `> 15` 或人数 `>= 18` 时自动允许重复颜色与扩展色 ID，不再因 `ColorLimits` / `ProtocolExtension` 踢人；人数上限 `> 15` 时动态放宽 `PacketSizeLimit`（默认 `16384` 字节，无锁热路径读取），避免百人会议大包误踢。
- **内置 Reactor V3 握手与 `Rpc255` 透传**：自动回复 `ModdedHandshakeS2C`、放行 Reactor 自定义 RPC 255（如 CrowdedMod `SetColorRpc`），并支持可选校验 `RequireOnAllClients` 必需客户端模组（不影响 EHR / TONE / TOHE 等房主单端模组）。
- **命令与面板管理**：面板「服务器选项 → 百人房 / 超大房间支持」可开关及调整单房上限（15~127，默认 100）与各项开关；「游戏房间」页显示 `当前人数/上限` 并新增「改上限」管理员按钮（`POST /webadmin/api/games/max-players`）；游戏内房主支持 `#maxplayers <人数>` 与新增 `#impostors <数量>`（别名 `#imp`）。详见 [docs/LARGE_ROOM.md](docs/LARGE_ROOM.md)。

### Max-821.4-20270101

上一版本：Max-821.3-20261227。可在面板「自动更新」一键升级。升级不会改动 config.json 和 webadmin_*.json。

#### 🔧 修复 H 系列主机模组（EHR / TONE / TOHE / TONX）掉线与协议兼容问题

- **修复 `PackedGameDataTo`（Tag 26）解包崩溃与整包丢弃**：H 系列模组发送的 Tag 26 包头使用压缩编码（`WritePacked`）写入房号，原实现调用定长 `ReadInt32()` 并隐式转 `GameCode`，在约 34% 的 6 位房号上直接触发 `GameCodeParser.IntToGameNameV2` 越界异常把房主踢掉线，在其余约 66% 的房号上被静默丢弃。现已改为优先按 `PackedInt32` 校验（并安全兼容旧定长格式），直接对比原始 `int` 房号避免异常；同时单条子包目标已离房时仅跳过该条，不再中断同批次后续玩家的分发；`IsPacketAllowed` 同步改为原始 `int` 长度与数值校验。
- **修复 `InnerLobbyBehaviour`、`InnerPlayerInfo` 与 `InnerGameManager` 协议边界**：
  - `InnerLobbyBehaviour` 不再对 `SerializeAsync`/`DeserializeAsync` 抛出 `NotImplementedException`，并安全处理 `LobbyTimeExpiring`（RPC 60）与 `ExtendLobbyTimer`（RPC 61，兼容空载荷与布尔载荷）。
  - `InnerPlayerInfo.DeserializeAsync` 完整消费包内全部 `taskCount` 条任务记录并保留已有任务元数据，防止任务数增加后流错位导致 `FriendCode`/`Puid` 损坏；`InnerPlayerControl.HandleCompleteTask` 改为按任务 `Id` 查找。
  - `InnerGameManager.DeserializeAsync` 修复 `tag >= _logicComponents.Count` 差一越界判断。

#### 🛡️ 修复 RTT 探针诱发 `Reliable packet (size=3)` 超时断连

- `EventLogService` 采集后台进出/聊天快照时改为只读延迟缓存（`startProbe: false`），不再在无人查看面板时给全服玩家启动每 2 秒一次的探测循环；面板查询触发的探测在 30 秒无人继续查看后自动停止。
- `HazelRttProbe` 每次发出的 3 字节 Ping 探针最长只等待 `DisconnectTimeout / 2`（上限 1.8 秒），超时未确认时自动从 `reliableDataPacketsSent` 原子摘除并回收，杜绝探针包触发 Hazel 5 秒可靠包超时断连。

#### 🧹 修复大厅同步冲突、僵尸会议定时器与离房残留任务

- 房主自管 `InnerPlayerInfo` 补发限定仅在对局中（`Starting` / `Started`）执行并跳过服务端自有对象，避免大厅进房时与房主 `GameDataTo` 同步撞车（消除 `NetId 4294967295` 异常与无意义告警），同时保留断线重连与中途观战的玩家资料补发；定向同步（`GameDataTo`）中已登记 NetId 的日志降级为 `Trace`。
- `InnerMeetingHud` 兜底定时器在收到 `VotingComplete`、`CloseMeeting`、会议对象销毁、对局结束、房间销毁或新会议开启时立即取消，且 `HandleVotingCompleteAsync` 幂等防重入；投票与放逐事件处理补充空引用保护，彻底消除房间解散后仍触发 `OnPlayerVoted` `NullReferenceException` 的问题。
- 玩家离房时立即销毁生成超时定时器（`DisposeSpawnTimeout`）并在回调前复核玩家仍在房内；延迟欢迎语发出前增加在线状态与大厅状态复核，不再向已离开的玩家发送欢迎语。

### Max-821.3-20261227

上一版本：Max-821.2-20261226。可在面板「自动更新」一键升级。升级不会改动 config.json 和 webadmin_*.json。

#### 📊 `/api/status` 房号可见性改造与网页订阅支持

- 房间列表中房号、房主与备注的可见性（`hidden`）改为**仅由 `#m on` / `#m off`（`broadcast`）决定**，不再因为房间设为私密而隐藏房号（私密房开启广播时 `hidden: false`，公开房关闭广播时 `hidden: true`）；`current.listedRooms` 同步统计所有开启广播的房间数。
- `rooms[]` 每个房间新增两个字段（支持 `?history=false` 轻量高频轮询）：
  - `id`：12 位小写十六进制稳定房间标识，不含房号信息，同一房间生命周期内不变，重用房号或重启后唯一。
  - `lastEndedAt`：该房间最近一次对局结束的 Unix 秒级时间戳（尚未结束过对局时为 `0`），由 `IGameEndedEvent` 实时更新，供外部状态页实现浏览器系统通知与铃声提醒。

#### 🤖 移除 QQ 群订阅功能（迁移至网页端）

- 服务端、Web 面板及配置移除 `#订阅` / `#退订` 命令、`webadmin_subscriptions.json` 与对局结束 QQ 群提醒（旧 `webadmin_monitor.json` 中的残留配置字段会被自动忽略）；保留 `#在线状态`、`#会话ID`、`#帮助` 及游戏内 `#m` / `/cdj send` 房间推送。
- 配套 AstrBot 插件 `astrbot_plugin_fmpostor` 同步更新至 `v1.0.2`，默认清空前缀订阅命令并在服务端下发空列表时同步清空缓存。

### Max-821.2-20261226

上一版本：Max-821.1-20261213。可在面板「自动更新」一键升级。升级不会改动 config.json 和 webadmin_*.json。

#### 🔌 NOS 断线重连：服务端权威确认帧（`kind=17`）

- 服务端在收到房主的 `kind=9`（`RoomCapability`）能力声明时，记录进程哈希与载体并向房间内客户端广播 `kind=17` 确认帧 `[17, protocolVersion, serverFlags, gracePeriodSeconds]`（状态或人数变化立即下发，常规每 8 秒刷新一次），告知客户端当前为 Fmpostor 服务端以及断线重连开关、房主重连开关与实际保槽秒数。
- 房主离场清空房间能力声明时，同步广播 `flags=0` 清除客户端缓存。
- 配合 **NebulaResume v3.1**，确保客户端断线重连提示**仅在 Fmpostor 服务端对局中发生真实网络掉线时**追加在原生报错下方；非 Fmpostor 服务端、房主/服务器踢出、封禁、房间解散、大厅/结算退出和手动退出均不再误弹，同时修复多条提示叠加遮挡按钮的问题。

### Max-821.1-20261213

上一版本：Max-821.0-20261206。可在面板「自动更新」一键升级。升级不会改动 config.json 和 webadmin_*.json。

#### 🤖 修复 QQ 群订阅房间检查与自动清理

- 修复在 QQ 群发送 `#订阅`（或自定义订阅命令）输入不存在或已关闭的房间号时仍回复「已订阅房间」的问题：现在会在 `_gameManager.Games` 中校验对应房间存在且状态不为 `Destroyed`，不存在时回复「房间不存在或已关闭」并提示发送 `#在线状态` 查看在线房间，不会写入订阅记录。
- 房间销毁（`OnGameDestroyed`）时立即清理该房间的订阅记录，服务端启动时也会自动清理 `webadmin_subscriptions.json` 中已不存在的残留订阅，防止自定义房间码池复用房间号时误发结束提醒。
- 订阅字典统一使用忽略大小写比较器（读取持久化 JSON 时兼容大小写并归一化），补充空会话 ID 校验与订阅者名称兜底。
- 配套 AstrBot 插件 `astrbot_plugin_fmpostor` 同步升级至 `v1.0.1`，英文命令及自定义别名匹配与服务端一致忽略大小写。

### Max-821.0-20261206

上一版本：Max-820.0-20261206。可在面板「自动更新」一键升级。升级不会改动 config.json 和 webadmin_*.json。

#### 🪪 修复好友代码偶尔识别不到

- 登录时向网关查好友代码失败（网关慢或短暂连不上）后，在后台重试（5 秒、20 秒、1 分钟、3 分钟后），查到后立即补到玩家当前的连接和身份记录上，不用重启游戏。以前查一次失败，这名玩家直到下次重新登录（重启游戏）都没有好友代码。
- 后来的开房、搜房、按房号加入不再沿用失败时的占位代码，会先取本地缓存里已查到的真实代码。
- 玩家进入和离开时都会给身份续期：长对局后断线、直接重连（不重新登录）也能认出身份。
- 加入房间时客户端自己带的 PUID / 好友代码只用来补空，不能覆盖服务端登录时拿到的身份。
- 没开多端口分配时只能按 IP 对应身份：登录和游戏连接走了不同出口 IP（移动网络、IPv6）的玩家仍可能对不上，建议开启多端口分配（放行 UDP 22024-22223）。

#### 📊 `/api/status` 显示广播开关

- 每个房间带 `public`（是否公开）和 `broadcast`（广播开关，房主发 `#m on` / `#m off` 后立即变化）；`current` 里新增 `broadcastOffRooms`（关掉广播的房间数）和 `listedRooms`（给出房号的房间数）。字段说明见 [docs/API.md](docs/API.md)。

#### 🎛 面板：房间公开 / 私密与 QQ 广播开关

- 「游戏房间」页每个房间显示是公开还是私密、QQ 广播是开是关，管理员可以直接切换：
  - 「设为公开 / 设为私密」与房主在大厅里切换相同，房间里的玩家会同步看到。
  - 「开启广播 / 关闭广播」与房主的 `#m on` / `#m off` 相同，`/api/status` 立即跟着变。
- 普通账号只能看状态，看不到切换按钮。新接口 `/webadmin/api/games/visibility` 和 `/webadmin/api/games/broadcast`（仅管理员）。

### Max-820.0-20261206

上一版本：Max-810.0-20261205。可在面板「自动更新」一键升级。升级不会改动 config.json 和 webadmin_*.json。

#### 🆕 支持 Among Us 19.1

- 电脑版 19.1（2026.8.17）和手机版 19.0.1 / 19.1（2026.9.11）可以连接，和 19.0 玩家互通。面板「在线玩家」的版本列显示为 19.1。
- Microsoft Store（Win10）版玩家的平台数据按官方格式读写（多一个 Xbox 账号 ID）。

#### 📊 公开状态接口 `/api/status` 扩展

- 新增：等待中 / 对局中房间数、游戏流量（每秒收发包数和带宽）、当前房间列表、服务器资源（CPU、内存、网卡带宽）、最近 36 小时每 5 分钟一行的历史（人数、房间、流量、CPU、内存）。
- 房间列表里，私密房间和房主用 `#m off` 关掉广播的房间不给出房号、房主和备注，只有人数和状态。
- 历史保存在 `logs/status-history.json`，重启后保留；服务端没运行的时段没有记录，可以据此算在线率。加 `?history=false` 可以不返回历史。
- 删除 `/api/counts`：同样的数据在 `/api/status` 的 `current` 和 `totals` 里。字段说明见 [docs/API.md](docs/API.md)。

#### ⌨️ 游戏内命令改用 `#` 开头

- 所有游戏内命令从 `/` 改成 `#`：`#help`、`#m`、`#report`、`#players`、`#title`、`#auto`、`#nexthost`、`#d`、`#maxplayers`、`#aichat`、`#kick`、`#ban` 等，用法不变。以 `/` 开头的消息按普通聊天处理（房主模组自己的 `/` 命令不受影响）。
- 例外：新增 `/cdj send [备注]`，作用同 `#m [备注]`，房主把房间推送到 QQ 群，可带备注。
- 面板、帮助文字、QQ 消息里的命令提示同步改为 `#`。

#### 🖥 终端输出单独保存

- 服务端窗口打印的全部内容（启动横幅和每一行日志）按天另存到 `logs/console/yyyy-MM-dd.log`，去掉颜色代码，窗口显示不变。
- 面板「日志中心」新增「终端输出」：按日期查看最近的输出、按关键字搜索、下载当天文件。接口见 [docs/API.md](docs/API.md)。

#### 🧹 其他

- 握手数据不完整的连接（端口扫描、探测等）只记一行警告并断开，不再打印整段错误。

### Max-810.0-20261205

上一版本：Max-800.3-20261202。可在面板「自动更新」一键升级。升级不会改动 config.json 和 webadmin_*.json。

#### 🗂 日志中心：玩家进出、房间、聊天三类日志

- 三类日志分开存放，每天一个文件：`logs/players/`（玩家进出）、`logs/rooms/`（房间创建、开局、结束、关闭）、`logs/chat/`（聊天），文件名是日期，例如 `2026-12-05.jsonl`，一行一条 JSON。
- 每条记录都带当时的完整信息：玩家的好友码、PUID、FID、IP 和端口、连接端口、平台、版本、延迟、模组、颜色和装扮、等级、身份、任务进度；房间记录带房间设置和全部玩家。
- 玩家离开记录原因（主动退出 / 网络断开 / 被踢 / 被封禁 / 反作弊移出）和在房间里待了多久；对局结束记录结束原因、胜方和时长。
- 面板新增「日志中心」页，替换原来的「连接日志」：按日期、事件、房间码、玩家、关键字筛选，点一行看全部字段，可下载当天的 JSONL 文件。原来的「行为日志」改名为「对局行为」。
- 旧的 `chatlog`、`connectlog` 目录不再写入，已有文件保留在磁盘上。

#### 💬 聊天记录看不到新消息

旧版按「房间码_房主_游戏状态」分目录保存聊天，同一个房间开局前后被拆到不同目录，自动刷新又只盯着最初打开的文件，所以新消息看不到；命令和被违禁词拦截的消息也没有记录。现在聊天中心按日期和房间直接查看当天全部聊天，命令、拦截、服务器公告、面板发出的消息都有标注。

#### 🖥 数据大屏：系统监控

CPU 型号和核心数、内存总量、系统版本、运行时长；实时 CPU 和内存使用率、服务端进程占用、网络速度、近 3 分钟曲线、每块磁盘的使用情况，每 3 秒刷新。Windows 和 Linux 都支持。

#### 🎨 面板改版

- 新外观：线条图标替换 emoji，表格和表单更规整。主题可选经典浅色、石墨深色、午夜蓝、护眼米色、跟随系统。
- 每张设置卡片的标题栏标明它保存在哪个文件（如 `webadmin_ai.json`），每个设置项下有说明；每张卡片只有一个「保存全部」，在标题栏右上角。AI 设置合并成一张卡片。
- 「在线玩家」的端口列改为「连接端口」：每位玩家都显示实际连进来的服务器端口，并标出是专属端口还是主端口。多端口分配卡片新增「端口使用情况」：已分配的端口、对应玩家和房间、可用数量、无法监听的端口。
- QQ 消息模板改为完整编辑器，排版完全由你自己写：
  - 三个模板：房间报告、状态命令回复，以及新增的「房间行模板」（`{rooms}` 里每个房间按它写一遍，可以多行；房间没有备注时，含 `{remark}` 的行整行不显示），另可设置没有房间时显示的文字。
  - 占位符只填原始数据，不带表情和格式：消息里 `{server}` `{count}` `{time}` `{date}` `{rooms}`；房间行里 `{code}`（如 ABCDEF）`{players}` `{max}` `{host}` `{state}` `{public}` `{map}` `{impostors}` `{remark}`。旧的 `{summary}` 仍可用。
  - Markdown 工具栏（标题、加粗、斜体、删除线、引用、列表、分割线、撤销、重做）、一键插入占位符、全屏编辑，右侧实时预览群里看到的样子（与实际发送同一套渲染，有在线房间时用真实房间）。
  - 内置默认模板重写：去掉表情，每行都很短，房间信息分行显示（人数、状态、房主、地图、备注各占一行）；以前没改过模板的服务器自动换成新默认，改过的保持原样。
- 游戏内 `/help` 重新排版：按「所有人 / 房主 / 房主 · QQ 群」分组，每行一条命令加简短说明，适合游戏聊天框的宽度。

#### 📊 公开状态接口

- `GET /api/status`：当前房间数、玩家数、公开房间数、对局中房间数，本次启动以来的连接总数和开房总数，启动时间和运行时长。
- `GET /api/counts`：只返回 `games`、`players`、`totalConnectedClients`、`totalGames`，字段和旧版服务端的状态接口相同，旧状态页只要改接口地址就能用。
- 不用登录，只有数量、不含玩家信息，任何网站都能直接读取。

#### 📖 接口文档

新增 [docs/API.md](docs/API.md)：全部 HTTP 接口的地址、权限、参数和返回格式，以及登录方式、日志查询和 QQ 消息模板占位符。

#### 🔌 新接口

`GET /api/status`、`GET /api/counts`、`GET /webadmin/api/eventlogs/dates`、`POST /webadmin/api/eventlogs/query`、`GET /webadmin/api/eventlogs/chatrooms`、`GET /webadmin/api/eventlogs/download`、`GET /webadmin/api/system/monitor`、`POST /webadmin/api/monitor/preview`。`/webadmin/api/monitor` 新增 `roomLineTemplate`、`emptyRoomsText`。`/webadmin/api/players` 新增 `serverPort`、`remotePort`；`/webadmin/api/settings/delta-ports` 新增端口池使用情况。

### Max-800.3-20261202

上一版本：Max-800.2-20261129-fix2。可在面板「自动更新」一键升级。

#### 🧩 修复：TONE、EHR 等房主模组开房提示「创建游戏连线区失败」

- 新版房主模组（如 TONE 2.2、EHR）开房时会发 Among Us 官方新增的「模组开房」消息（编号 25，后面带模组 GUID），旧版服务端不认识这条消息，直接丢掉，客户端等了十几秒没有回应就提示「创建游戏连线区失败，请稍后再试」，日志里是 `Server received unknown flag 25.`，接着 `reason: GameNotFound`。
- 现在服务端按官方格式处理这条消息，正常建房并记下模组 GUID，日志里会出现 `[开房] … 创建了模组房间 …，模组 GUID …`。
- 带模组 GUID 的房间按官方规则处理：不进公开房间列表，反作弊不检查这类房间（房间里的人都装了同一个模组）。
- 房主模组还需要 config.json 里 `Compatibility.AllowHostAuthority` 为 `true`，否则会被提示服务器不支持房主权限。

#### 📦 Release 附带默认配置，升级不会覆盖本地配置

- Release 里单独提供 `config.json`（默认配置，不含任何密钥）；Windows / Linux 压缩包里是同样内容的 `config.example.json`，仓库里也有一份。首次部署时把它改名为 `config.json`，或者直接下载单独的 `config.json`。
- 压缩包里故意不放 `config.json`：升级时直接解压覆盖、或用面板「自动更新」，都不会替换你自己的配置。自动更新还会额外跳过更新包里的 `config.json`、`config.*.json` 和 `webadmin_*.json`，以后不管更新包里带了什么，本地配置和面板数据都不会被换掉。
- 默认值：允许房主模组（`AllowHostAuthority: true`）、反作弊关闭、断线重连开启、多端口分配关闭（先在防火墙 / 安全组放行 UDP 22024–22223，再打开 `DeltaPortsEnabled` 或在面板里开启）。
- 对外开服前，请把 `Server.PublicIp` 改成服务器的公网 IP。`127.0.0.1` 只能本机连，其他玩家会提示连接中断（`Reliable packet 0 … was not ack'd`）。

#### 🪪 面板里玩家的好友码 / PUID 不再显示为空

玩家登录时（HTTPS 拿令牌）服务端记下好友码和 PUID，进房时（UDP 直连服务端）再对回到这个玩家身上。UDP 握手里没有任何身份信息，只能按 IP 或专属端口对应。以前下面几种情况都会对不上，面板「在线玩家」里好友码、FID、PUID 全是「-」，日志里是 `PUID:(none)`：

- **服务器套了 CDN（如腾讯 EdgeOne）再经过 nginx**：以前读到的是 CDN 节点 IP。现在优先读取 CDN 写入的真实访客 IP：`EO-Connecting-IP`（腾讯 EdgeOne）、`Ali-CDN-Real-IP`（阿里云 CDN）、`True-Client-IP`，原有的 `CF-Connecting-IP`（Cloudflare）保留，然后才是 `X-Real-IP` / `X-Forwarded-For`。前提是 config.json 的 `WebAdmin` 里开启了 `TrustAllProxies`，或在 `TrustedProxies` 里填了前一跳代理（如本机 nginx 的 `127.0.0.1`），两者默认都没开。面板「操作日志」里的登录 IP 也会变成真实 IP。
- **服务端重启后、或者玩家的令牌是很久以前拿的**：游戏客户端会缓存登录令牌，很久都不再请求 `/api/user`，而服务端记下的身份只保留 10 分钟、重启就清空。现在玩家每次开房、按房间号进房、看房间列表（`/api/games`，请求里带着他自己的令牌）时，服务端都按令牌里的 PUID 重新登记身份，好友码从本地缓存里取，不需要联网。
- **多端口分配下用旧令牌的玩家**：专属端口闲置 5 分钟就会回收，以前这类玩家只能退回主端口按 IP 对。现在每次 `/api/games` 都会续上或重新分配专属端口并启动监听。
- **IPv6 和运营商大内网**：这类玩家登录（HTTPS）和游戏（UDP）的 IP 本来就不一样，按 IP 无法对应，只能靠多端口分配按端口对。

> 套 CDN 或有 IPv6 / 移动网络玩家的服务器，请在防火墙 / 安全组放行多端口分配的 UDP 端口范围（默认 22024–22223），再在「服务器选项 → 多端口分配」里开启。

- 日志：拿令牌时记录身份登记在哪个 IP 下（`[Token] Identity … registered for IP …`）；按令牌恢复身份时记录 IP 和分到的端口（`[Token] Identity … restored from matchmaking token …`）；进房对不上时说明原因。

#### 🧹 其他

- 面板静态文件缓存版本号更新，升级后浏览器不会继续用旧的脚本。

### Max-800.2-20261129-fix2

上一版本：Max-800.2-fix1-20261129。可在面板「自动更新」一键升级。

#### 💬 QQ 群命令全部可自定义

- 状态、帮助、订阅、退订、会话 ID 五组命令都能在面板「QQ 群房间广播」里改，每组可以填多个（逗号分隔），比如把帮助改成 `菜单`、订阅改成 `订阅`。英文不区分大小写；订阅 / 退订后面跟房间号，可以不加空格。
- 保存时检查冲突：同一条命令出现在两组里，或某条命令以订阅 / 退订命令开头（会被误当成订阅），都会直接提示，不会存进去。
- 帮助里显示的命令、各条回复里提示的命令都跟着自定义走。AstrBot 插件不用更新，改完最多 60 秒自动生效。

#### 🎨 QQ 消息全部重新排版

- AstrBot 给 QQ 官方机器人发消息默认按 QQ 原生 Markdown 渲染，以前帮助里每行开头的 `#` 被当成大标题、`#` 本身也看不见。现在所有发到 QQ 的消息都按 Markdown 重新设计：小标题 + 列表 + 引用，命令加粗，段落之间空行。
- 帮助：一行一个命令，带别名（如 **#帮助** / **#help**），最后用引用写游戏内 `/m` 的用法。
- 房间报告 / 在线房间：标题下先一句概况（共几个房间 · 更新时间），每个房间一行：房间号、人数、状态（🟢 等待中 / 🎮 游戏中）、公开 / 私密、房主、备注。
- 订阅、退订、房间号写错、订阅提醒、会话 ID、测试消息的回复也都统一了格式；重复订阅会说明「已经订阅过」。
- 玩家名、服务器名、备注里的 `*` `_` `~` 等符号自动换成全角，不会把消息排乱。
- 新增「QQ 消息排版」选项：Markdown（QQ 官方机器人，默认）/ 纯文本（不渲染 Markdown 的平台），两种排版都有专门的默认格式。消息模板新增占位符 `{summary}`；以前没改过模板的会自动用上新格式，改过的保持不变。

#### 🔄 自动更新

- 版本比较认识中间带构建日期的修复版标签（如 `Max-800.2-20261129-fix2`）。

### Max-800.2-fix1-20261129

上一版本：Max-800.2-20261127。可在面板「自动更新」一键升级。

#### 📢 QQ 群房间广播（AstrBot）

- 🆔 新增群命令 `#会话ID`（也可以发 `#sid`）：在群里 @机器人 发送，机器人回复本群完整的会话 ID（UMO），复制到面板「推送会话」即可。QQ 官方机器人的群里 AstrBot 自带的 `/sid` 不一定有回复，现在不用再依赖它。广播未启用时也能用，方便先配置再开启。AstrBot 插件不用更新，新命令会自动下发。
- ➕ 面板「推送会话」下方列出最近发过命令的群，点「添加」直接加入列表。
- 🧭 AstrBot 地址填错时直接说明原因：填成本服务端地址（带 `/webadmin`，或本机 + 本服务端端口）、没写 `http://`，保存和发送时都会提示，不再向自己发请求；误粘贴的接口路径（`…/api/v1/im/messages`）自动去掉。
- 🔑 API Key：位数不够（只复制到 AstrBot 列表里显示的前 12 位）时提醒；输入框里打码内容（`****`）和新 Key 混在一起时不再悄悄沿用旧 Key，而是提示重新粘贴；点击输入框自动全选。
- 💬 AstrBot 的报错翻译成看得懂的说明：Key 无效（401，含"地址指向本机而 AstrBot 在别的机器上"的提醒）、缺少 im 权限（403）、会话 ID 格式不对或只填了群号、会话 ID 的机器人 ID 对不上（第一段要和 AstrBot 里机器人的 ID 一致，QQ 官方机器人的群 ID 也不是群号）。保存时只填了群号的会话会直接提示。
- 📝 面板与 AstrBot 插件 README 里的会话 ID 示例改正：不再给出容易照抄的 `qq_official:GroupMessage:xxxx`。

#### 🔄 自动更新

- 版本比较认识 `-fixN` 修复版后缀（Max-800.2 < Max-800.2-fix1 < Max-800.3）。

### Max-800.2-20261127

上一版本：Max-800.1-20261122。可在面板「自动更新」一键升级。

- 🐱 启动动画：控制台启动时，彩色 FANCHUAN 大字由代码猫拉出来——六行同时开拉，单数行从左往右、双数行从右往左，每行一只猫在最前面拖着字走（约 1 秒）。拉的过程中大字下方提示「按 Enter 跳过启动动画」，按 Enter 立即显示完整横幅；拉完提示消失，随后照常启动。输出被重定向（日志文件 / systemd）、控制台太窄，或设置环境变量 `FMPOSTOR_NO_ANIMATION=1` 时直接显示静态横幅。
- 🔍 面板选项搜索：顶栏新增搜索框，可以搜索所有页面里的选项（页面名、卡片标题、选项名、输入框提示、下拉选项）。点结果自动切到对应页面、滚动到该选项并高亮。快捷键 `Ctrl+K` / `/` 聚焦，`↑` `↓` 选择，`Enter` 打开，`Esc` 关闭。手机端在侧边抽屉里。非管理员搜不到仅管理员可用的页面。

#### 🤖 AI 助手

- ⚡ 面板 AI 流式输出：回复边生成边显示，联网搜索 / 模型思考阶段有状态提示，可随时点「停止」。对话框上方可开关「流式输出」「联网搜索」（只对本浏览器生效）。OpenAI 兼容接口与 Claude 接口都支持；服务端是旧版本时面板自动退回普通请求。
- 📝 面板 AI 回复支持简单排版：加粗、小标题、列表、行内代码 / 代码块、可点击链接。
- 🌐 Agent 联网：Agent 新增 `web_search`（搜索）和 `fetch_webpage`（读取网页正文）两个查询工具，需要最新资料时自己去查，结束时列出访问过的网页。Agent 的工具往返不再触发自动联网判断，省掉每轮一次多余的模型调用。
- 🧠 上下文：面板对话上下文改为按面板账号分开保存（以前所有账号共用一份），普通对话与 Agent 任务也分开，Agent 不会再清掉你的聊天记忆；Agent 会记住最近几次任务的“要求 → 结果”。对话框上方显示当前上下文条数（如 `6/20`）。
- 🎮 游戏内 AI 富文本：`/aichat` 的回复使用 Among Us 聊天支持的加粗、斜体、下划线、删除线、放大缩小、颜色、字重来排版。服务端按白名单整理：字号限定 60%~160%，不允许接近白色的颜色（聊天气泡是白底），其他标签一律去掉，标签自动配对闭合，按可见字数截断不会切坏标签。可在「AI 设置」关闭，改回纯文本。
- 🎮 游戏内上下文：每位玩家单独记忆，条数可在面板设置；闲置一段时间（默认 30 分钟）自动当作新话题；玩家发送 `/aichat clear` 可清空自己的上下文。请求失败的那一问不会留在上下文里。
- ⚙️ 「AI 设置」新增「上下文与游戏内输出」：面板上下文条数、游戏内上下文条数、游戏内闲置自动清空、游戏内富文本、游戏内联网搜索（同时受联网总开关控制）。上下文条数可以设为 0（不带上下文）。
- AI 聊天记录里，游戏内 AI 的回复按游戏里的样式预览。
- Claude 格式的端点现在也会按需联网搜索。

#### 🔌 断线重连：只接受真正的掉线

- 🛡️ 现在只有网络掉线（超时、网络错误）才会保留重连位置。服务器自己断开的连接一律不保留：踢出、封禁、反作弊、带原因的面板踢出、房主移除玩家；玩家自己退出游戏也不保留。以前带原因的面板踢出和反作弊踢出会被误当成掉线。由 `Reconnect.OnlyNetworkDrops`（默认开启）控制。
- 🧹 移除测试用配置项 `Reconnect.DevAllowKickReserve`：被踢出的人一律不保留重连位置。
- 👑 房主重连（新开关 `Reconnect.HostReconnect`，默认关闭）：房主在对局中网络掉线时，服务器保留他的座位，同时把房主交给另一名在线、装了断线重连插件的玩家（活着的优先），其他人不会看到房主离开，对局继续。原房主回来后以普通玩家身份回到原座位，房主不还给他。需要对局已经开始（不在开场动画里），并且至少有一名其他玩家装了插件；否则房主像以前一样正常离开。开启前请先实测。
- 🗳️ 会议快结束时不再放人进来：房主那边已经在展示投票结果、进入放逐动画，或投票只剩不到 10 秒时，会议中的重连 / 观战加入会被拒绝，保留的位置原样不动，散会后再输入房间号就是普通的重连。以前这时进来的人本机会议赶不上散会，一直停在投票界面，全房卡在散会结算上，带自动踢人的插件会把他踢掉，位置也跟着没了。这个问题与是不是房主无关，所有玩家都会遇到。
- 🔌 配合 NebulaResume v3.0（会议中重连玩家的“已投票”标记修复、NOS 对局记录 / 地图动态复盘里重连玩家的轨迹接续、插件性能优化）。

### Max-800.1-20261122

上一版本：Max-800.0-20261122。可在面板「自动更新」一键升级。

- 🪪 修复好友代码获取失败：默认网关地址由 `http://backend.playerinfo.impwm.fcaugame.cn:58080` 改为 `http://backend.playerinfo.impwm.fcaugame.cn`（80 端口）。在 `config.json` 里自己设置过 `WebAdmin:InnerslothApiBaseUrl` 的不受影响。
- 🔓 好友代码网关程序开源：源码和自建教程在仓库的 `InnerslothGateway/` 目录，Release 附 Windows / Linux 编译版。公共网关不可用时可以自己搭建。

### Max-800.0-20261122

上一版本：Turbo-700.0-20261024。700 服务器可在面板「自动更新」一键升级。版本号从 Turbo 系列进入 **Max** 系列。

#### 🔌 断线重连完整版（配合 NebulaResume v2.0）

- **会议中重连**：会议进行中也能进房。重连者以原身份继续投票，会议（含放逐动画）结束后自动续局；原身份若在这场会议里被投出，回来就是灵魂。需要房主装有 NebulaResume v2.0，旧版插件维持“会议中不放行、会后开放”。
- **观战者中途加入**：允许观战时，新玩家可在对局中途以中立观战者身份进入，不参与胜负。
- **重连后正常结算**：满足胜利条件时，没有回来的旧身份和已被新身份接替的旧身份都会被清理，不再出现“满足条件却不结算”。
- **结算总结**：同一个人重连多次只显示一行，不再出现占位用的船员职业；重连过的玩家标注「重连玩家」。
- 修复重连后附加的「紧急会议」技能重复出现。
- 修复中途生成的身体在每帧更新里反复触发空引用（造成卡顿）。

#### 🖥️ 启动界面

- 控制台启动界面改为与「帆船AmongUs服务器工具箱」同一风格：彩色 FANCHUAN 大字、标题、版本号、监听端口 / 公网地址 / HTTP 服务 / 配置文件状态；窗口标题显示版本。

#### 🧾 面板对话框

- 面板里所有确认（删除、封禁、清空等）和踢人原因输入都改为面板自绘的对话框，不再使用浏览器自带弹窗。
- 修复：踢人时点「取消」仍然会踢出。现在取消、按 Esc、点空白处都不会执行。
- 危险操作的确认按钮显示为红色；支持回车确认。

#### ⚡ 性能与稳定性（不影响功能）

- 改用工作站 GC（后台回收），常驻内存与线程数明显降低；启用 TieredPGO。
- 空引用防护：连接在注册前断开、AI 返回空回复、手改 JSON 把列表写成 null、增量端口在主端口就绪前启动等情况不再抛异常。

#### 🍾 一言（每小时的漂流瓶）回归

- 全服共用一句「当前一言」，按间隔自动刷新（默认每小时，可改）；每次发欢迎语时按概率（默认 5%）改用一条自定义一言，内置的「帆船」那条始终在自定义池里。
- 欢迎语里写 `{HITOKOTO}` / `{HITOKOTO_FROM}`，旧写法 `<YY>` / `<ZZ>` 同样有效；没写的话可以自动加在欢迎语末尾。
- 接口不通时用自定义一言兜底，不会出现空行。
- 面板「欢迎语」页新增一言卡片：开关、刷新间隔、自定义概率、接口地址、自定义一言（`句子|出处`，一行一条）、「立即换一句」。
- 首次启动自动导入旧的 `Fanchuan.Hitokoto.Config.json`。

#### 👥 新命令：`/players`、`/maxplayers`

- `/players`（也可用 `/list`、`#players`）：任何人可用，私聊返回本房间玩家列表：房间码、房主、人数/上限，每人的编号、名字、好友代码、延迟。人多时自动分段发送。
- `/maxplayers <人数>`（也可用 `/maxplayer`、`/max`、`#maxplayers`）：房主在大厅修改最大人数（5~127，不能少于当前人数），改完同步给全房间。
- 两条命令已加入 `/help`。

#### 📢 接入游戏自带的举报按钮

- 原版和模组玩家点聊天框旁边的举报按钮，举报都会进入面板「举报处理」，与 `/report` 在同一个列表（内容标注「游戏内举报按钮」和原因）。
- 游戏里会正常提示「已举报」；同一人 60 秒内重复举报同一个人、或 1 分钟内超过 5 次，提示「举报太频繁」。
- `/report` 交互式举报保留不变。

#### 🤖 QQ 机器人改用 AstrBot（替换 OneBot）

- 删除 OneBot/NapCat 连接，改为通过 **AstrBot** 收发 QQ 消息。AstrBot 可以直接接入 **QQ 官方机器人**。
- 发送：`/m` 房间报告、定时公告、订阅提醒通过 AstrBot 的 OpenAPI（`POST /api/v1/im/messages`，兼容旧版 `/im/message`）发到面板里填的会话（UMO）。
- 接收群命令：新增配套 AstrBot 插件 [`astrbot_plugin_fmpostor`](https://github.com/SailingBoat-ovo/astrbot_plugin_fmpostor)（发布包里也附带），把 `#在线状态` / `#订阅` / `#退订` / `#帮助` 转发给服务端，用桥接口令校验。
- `#订阅` 的提醒改为发回订阅时所在的群（QQ 官方机器人不能私聊只在群里出现过的成员）。
- QQ 官方机器人在群里主动发言需要群主在群设置里打开「机器人主动在群聊内发言」；群命令的回复不受影响。
- ⚠️ 升级后需要在面板重新填写 QQ 设置（AstrBot 地址、API Key、推送会话），旧的 OneBot 地址与群号不再使用；旧的订阅记录不会迁移。

#### 📱 面板手机竖屏界面

- 宽度 ≤ 760px 时自动切换：☰ 抽屉式菜单、底部导航（房间 / 玩家 / 聊天 / 举报 / 更多）、精简顶栏。
- 表格自动变成卡片（每行一张卡，带列名），表单单列排布，按钮和输入框加大，输入框不再触发 iOS 自动放大，弹窗全屏。
- 桌面端不受影响。

### Turbo-700.0-20261024

上一版本：Turbo-650.0-20260905。650 服务器可在面板「自动更新」一键升级。

本版三大重点：**支持 Among Us 19.0**、**NOS 断线重连**、**常用插件功能全部内置**。

---

#### 🎮 一、支持 Among Us 19.0（2026.9.29）

- 新增 19.0 版本兼容组（PC build 7489 / 移动端 build 7492），19.0 客户端可以正常进服、建房、加入。
- 新职业 **Spirit Guide**（RoleTypes = 21）及其职业选项。
- 新 RPC `SpiritGuideMessage`（67）带反作弊校验：只有该职业能发送，消息图片数量必须是 1~3 张。
- 游戏选项版本升至 12；StringNames / RpcCalls / 外观数据同步更新。
- 反作弊新增类别 `ItemLimits`（数量越界，开关 `EnableItemLimitChecks`，默认开启）；另预留 `Identifiers` 类别与 `EnableIdentifierChecks` 开关，暂无检查使用。
- 关门 RPC 的发送者没有角色时不再空引用。

---

#### 🔌 二、断线重连 + 观战席（NOS 模组，默认关闭）

掉线的玩家用同一个房间号重新加入，就能回到原来的对局，**职业 / 幽灵职业 / 附加职业 / 位置 / 任务 / 生死** 全部恢复。

**怎么用**

1. 服务端 `config.json` 加上下面这段（整段不写 = 功能完全关闭，行为与旧版一致）：

   ```json
   "Reconnect": {
     "Enabled": true,
     "GracePeriodSeconds": 45,
     "EnableSpectator": false,
     "MaxSpectators": 3,
     "MeetingJoinGraceSeconds": 17,
     "ResumeConfirmSeconds": 10
   }
   ```

2. 玩家安装配套的 NOS 客户端插件 **NebulaResume**，源码与安装说明见独立仓库 👉 [SailingBoat-ovo/NebulaResume](https://github.com/SailingBoat-ovo/NebulaResume)。
3. 掉线后回主菜单，用「输入房间号」重新进入同一个房间即可。

**服务端做了什么**

- **保槽**：玩家意外掉线后保留位置 `GracePeriodSeconds` 秒（默认 45）。同一身份（好友码 / PUID）在窗口内回来即可续局；被踢出、被封禁不保槽。
- **新身份续局**：回来的人以新的 PlayerId 进场，旧身份由服务端干净地移除并销毁，不会留下"残影"。服务端**不创建、不序列化角色**——身体由房主客户端生成，服务端只负责登记和下发指令。
- **两阶段确认**：身体就位并稳定连接 `ResumeConfirmSeconds` 秒（默认 10）后才真正消费保槽；在此之前再次掉线，保槽和模组状态原样还回去，下一次仍能恢复。
- **会议闸门**：会议进行中（会议开始 → 投票结束 → 放逐动画 → 重生选点）拒绝重连和观战加入，**不消耗保槽**。会议结束优先以房主模组上报的状态为准，会后 2 秒重新开放；兜底为投票结束 + `MeetingJoinGraceSeconds`（默认 17 秒）。
- **模组状态容器**：客户端上报的模组状态当作不透明字节存储和转发，服务端不解析——模组升级后服务端不用改。
- **观战席**（`EnableSpectator`）：全新玩家可以在对局中途以中立观战者身份加入，不计入任何阵营、不影响胜负，上限 `MaxSpectators`。
- **面板「断线重连」页**：重连统计、当前等待重连的玩家、重连事件记录（谁掉线、谁回来了、在哪个房间、隔了多久），支持一键清空。新接口：`api/reconnect/logs` · `stats` · `events` · `current` · `clear`。
- 原版客户端也能重连（恢复原版状态）；**模组状态的恢复需要 NebulaResume 插件**。
- `DevAllowKickReserve` / `DevAllowHostReserve` 仅供测试（让"踢出"或房主掉线也保槽），生产环境请保持 `false`。

**客户端插件这一版修好的问题**

- 重连后，场上其他玩家在重连者眼里全变成船员 → 重连者进场后向房主同步全场职业。
- 别人眼里重连者是没有职业的白板船员 → 重连者恢复的职业连同参数广播给全场。
- 会议期间重连后回到会议桌而不是原位置 → 位置取自本人身体，会议中冻结为会前位置。
- 会议后重连提示"服务器没有保留位置"、任务列表消失 → 服务端身体生成后再下发续局信号。
- 会议投票格只显示名字、没有外观；紧急会议按钮冷却被重置。
- 旧身份身体销毁后，日志每帧刷 `SEHException`（几 MB）→ 自动把失效玩家标记为掉线。

---

#### 🧩 三、常用插件功能全部内置（不用再单独装插件）

以前需要另外安装的几个插件，功能已全部并入服务端，开箱即用，并可在面板管理。其中部分功能在之前的版本里已经内置，但从未写进更新日志，这里一并补记。

| 原插件 | 内置后的功能 |
|---|---|
| 欢迎语插件 | 玩家进房后私聊欢迎语；区分**首次来本服的新玩家**与**老玩家**（老玩家显示上次登录时间、累计游玩时长）；可设置**进房后延迟**（默认 3 秒，0~30）；文案在面板编辑，占位符 `{PLAYER_NAME}` `{Room}` `{LAST_LOGIN_TIME}` `{TIME_SINCE_LAST_LOGIN}` `{PLAY_TIME}`。 |
| 房间解散插件 | `/d [原因]`：房主解散房间。 |
| 房主转让插件 | `/nexthost`：房主选择玩家编号，把房主转让给他。 |
| 称号插件 | 昵称旁显示自定义称号，面板管理称号与玩家；`/title help`、`/title set 1 true/false`（启用/禁用）、`/title set 2 true/false`（是否带 `[]`）、`/title set 3 left/right`（显示在名字前/后）。 |
| 自动开局插件 | `/auto on/off`：人满自动开局；`/auto starttime <1~60>` 人满后倒计时；`/auto coldtime <0~300>` 一局结束后的冷却；`/auto help`。 |
| 房间监控插件（QQ 群） | 开房 / 满员推送到 QQ 群；`/m on/off` 房主开关本房间广播；`/m [备注]` 立即推送房间报告；群内 `#在线状态` 查询（命令可自定义）、`#订阅` / `#退订` / `#帮助`。 |

游戏内输入 `/help` 可查看全部命令。

本版对这些功能的改进：

- **欢迎语**：默认文案更新；新增「进房后延迟」和「新玩家欢迎语」（留空则与普通列表共用）。
- 修复：上次登录时间在欢迎语生成之前就被覆盖，老玩家看到的"上次登录"总是本次。
- 修复：欢迎语里的名字为空（身体刚生成时游戏内名字还没同步；现在延迟结束后再读，读不到就用账号名）。
- 旧版 `{Name}` 写法的默认文案自动升级为新默认。
- 原来写死在代码里的房主提示（`/m off` 说明）并入欢迎语默认文案，不再重复发送两条。

---

#### 🪪 大厅社交面板显示好友代码

- 等待大厅右上角社交面板（手机按钮）里，现在能像官方服务器一样看到所有玩家的好友代码，原版和模组客户端都适用。
- 原因：服务端生成的玩家资料对象里，好友代码和 PUID 一直写的是空字符串。现在写入服务端登录时换取到的真实代码。
- 占位代码（含取码失败时生成的 `failauth#xxxx`）不再下发给客户端，避免玩家拿假代码去加好友；面板里照常显示。
- 房主声明的代码只在服务端自己不知道时才采用，不能覆盖服务端的权威值。

#### 📶 面板延迟显示真实值（低于 50ms 也能显示）

- 旧版延迟来自 Hazel 的平滑值，内部被 `Math.Max(50, …)` 钳住，永远显示 ≥ 50ms。
- 现在每个连接每 2 秒发一个 Hazel Ping 包并精确计时它的确认（ACK），不受下限影响；探测不可用时依次回退到 ICMP、Hazel。

#### 🖥 其他

- 启动面板重做：一次画完（不再逐句等待约 12 秒），版本、端口、公网 IP、配置状态从配置读取，中文对齐正确。
- 修复玩家行为日志 JSONL 格式误判（650 性能优化引入的回归），混合格式文件也能正确读取。
- 面板样式重做（同一套 class，不影响功能）。
- 全局版本号更新至 Turbo-700.0-20261024。

---

## English

### Max-830.0-20270102

Previous version: Max-821.4-20270101. Upgrade in one click from the panel's auto-update page. Upgrading never touches config.json or webadmin_*.json.

#### 🛡️ Risk Control: duplicate-IP join blocking (error code `C01`)

- Added a **Duplicate IP Check (`C01`)** toggle in WebAdmin (**Server Options → Risk Control**, persisted in `webadmin_settings.json`, off by default, takes effect immediately; API: `GET/POST /webadmin/api/settings/risk-control`).
- When enabled, if any live connected player from the same IP (normalizing IPv4-mapped IPv6) is already in any active room on the server, a second player from that IP—regardless of account—is refused with error code `C01`.
- Reserved reconnect slots and closed connections are ignored; every block is recorded in console logs, event logs, and player logs (`risk`). See [docs/RISK_CONTROL.md](docs/RISK_CONTROL.md).

#### 🏟️ Native Large Room ("100-player room", 16–127 players) support

- **MTU-safe chunking**: `JoinedGame` keeps the host and initial slice within `<= 950` bytes and delivers remaining existing players in `<= 950`-byte `JoinGame` reliable chunks (standard `<= 15`-player rooms remain single-packet); `SyncServerObjectsAsync` batches server-owned spawns into `<= 950`-byte `GameDataTo` packets; `QueryPlatformIds` chunks at 15 entries per packet.
- **Large-room color & packet-size relaxation**: rooms with `MaxPlayers > 15` (or `>= 18` players) allow duplicate/extended colors without `ColorLimits`/`ProtocolExtension` kicks and dynamically raise `PacketSizeLimit` (default `16384` bytes, lock-free hot path).
- **Built-in Reactor V3 handshake & `Rpc255` pass-through**: sends `ModdedHandshakeS2C`, passes through Reactor custom RPC `255` (e.g. CrowdedMod `SetColorRpc`), and optionally validates `RequireOnAllClients` mods on join without affecting host-only mods (EHR/TONE/TOHE).
- **Controls & commands**: configurable via WebAdmin **Server Options → Large Room Support** (`GET/POST /webadmin/api/settings/large-room`), room-level max-player editor (`POST /webadmin/api/games/max-players`), and in-game `#maxplayers` / `#impostors` commands. See [docs/LARGE_ROOM.md](docs/LARGE_ROOM.md).

### Max-821.4-20270101

Previous version: Max-821.3-20261227. Upgrade in one click from the panel's auto-update page. Upgrading never touches config.json or webadmin_*.json.

#### 🔧 Fixed H-series host-only mod (EHR / TONE / TOHE / TONX) disconnects & protocol compatibility

- **Fixed `PackedGameDataTo` (Tag 26) crash & silent packet drops**: host-only mods encode the outer `GameId` with `WritePacked` in Tag 26 packets; previously `IsPacketAllowed` read a fixed 4-byte int and implicitly converted it to `GameCode`, crashing `GameCodeParser.IntToGameNameV2` on ~34% of v2 room codes and silently dropping the entire batch on the remaining ~66%. Tag 26 now parses packed `GameId` first (with safe fixed-int fallback), compares raw `int` values everywhere (`IsPacketAllowed` included), and skips individual invalid-target submessages without aborting subsequent submessages in the same batch.
- **Hardened `InnerLobbyBehaviour`, `InnerPlayerInfo`, and `InnerGameManager`**:
  - `InnerLobbyBehaviour` no longer throws `NotImplementedException` on `SerializeAsync`/`DeserializeAsync` and safely handles `LobbyTimeExpiring` (RPC 60) and `ExtendLobbyTimer` (RPC 61, both empty and boolean payloads).
  - `InnerPlayerInfo.DeserializeAsync` now consumes all `taskCount` task entries while preserving existing task metadata so trailing `FriendCode`/`Puid` strings never misalign; `InnerPlayerControl.HandleCompleteTask` looks up tasks by `Id`.
  - Fixed the off-by-one bounds check (`tag >= _logicComponents.Count`) in `InnerGameManager.DeserializeAsync`.

#### 🛡️ Fixed `HazelRttProbe` causing `Reliable packet (size=3)` timeout disconnects

- `EventLogService` snapshots now read cached ping passively (`startProbe: false`) instead of starting active 2-second probes for every player; active panel probes automatically stop after 30 seconds of panel inactivity.
- Each 3-byte Ping probe waits at most `DisconnectTimeout / 2` (capped at 1.8s) and is atomically removed from `reliableDataPacketsSent` and recycled if unacknowledged, ensuring RTT probes can never trigger Hazel's 5-second reliable packet disconnect timeout.

#### 🧹 Fixed lobby sync collisions, zombie meeting timers & post-leave tasks

- Restricted host-owned `InnerPlayerInfo` backfill on `SceneChangeFlag` to active rounds (`Starting`/`Started`) while skipping server-owned objects, preventing duplicate-spawn collisions in lobbies while preserving mid-game reconnect/spectator sync; targeted `GameDataTo` duplicate-registration logs were lowered to `Trace`.
- Cancelled `InnerMeetingHud` timers immediately on `VotingComplete`, `CloseMeeting`, object destruction, game end, room destruction, or replacement, made `HandleVotingCompleteAsync` idempotent, and added null-safety guards in vote/exile event listeners to eliminate post-destroy `NullReferenceException`s.
- Disposed player spawn-timeout timers on leave (`DisposeSpawnTimeout`) with active-membership guards in `RunSpawnTimeout`, and verified the player is still connected in the lobby before sending delayed welcome messages.

### Max-821.3-20261227

Previous version: Max-821.2-20261226. Upgrade in one click from the panel's auto-update page. Upgrading never touches config.json or webadmin_*.json.

#### 📊 `/api/status` room visibility & web subscription fields

- Room code, host, and remark visibility (`hidden`) in `/api/status` now depends **solely on `#m on` / `#m off` (`broadcast`)**, regardless of whether the room is public or private (`hidden = !broadcast`). `current.listedRooms` counts all rooms with broadcast enabled.
- Added two fields to every object in `rooms[]` (alongside existing `?history=false` lightweight polling):
  - `id`: 12-character lowercase hex opaque room identifier that never leaks the room code, stays stable for the room's lifetime, and differs across room-code reuse or restarts.
  - `lastEndedAt`: Unix timestamp in seconds (`0` if the room has not ended a round yet), updated on `IGameEndedEvent` to power web-based round-end notifications.

#### 🤖 Removed QQ bot room subscriptions (moved to web)

- Removed `#订阅` / `#退订`, `webadmin_subscriptions.json`, QQ round-end subscription reminders, and the corresponding panel fields (legacy keys in existing `webadmin_monitor.json` files are ignored cleanly); `#在线状态`, `#会话ID`, `#帮助`, and in-game `#m` / `/cdj send` pushes remain intact.
- Companion AstrBot plugin `astrbot_plugin_fmpostor` updated to `v1.0.2` with empty default prefix commands and proper clearing when the server returns an empty `prefixCommands` list.

### Max-821.2-20261226

Previous version: Max-821.1-20261213. Upgrade in one click from the panel's auto-update page. Upgrading never touches config.json or webadmin_*.json.

#### 🔌 NOS disconnect-reconnect: authoritative server confirmation (`kind=17`)

- When the server receives the host's `kind=9` (`RoomCapability`) declaration, it records the wire info and broadcasts a `kind=17` confirmation frame `[17, protocolVersion, serverFlags, gracePeriodSeconds]` to all players in the room (immediately on flag/grace/player-count changes, refreshed every 8 seconds), reporting whether reconnect and host-reconnect are active plus the grace period.
- When the host leaves and room capability is cleared (`ForgetRoomCapability`), the server broadcasts `flags=0` so clients immediately clear stale confirmation state.
- Pairs with **NebulaResume v3.1** so reconnect prompts appear **only on genuine network drops during an active round on a Fmpostor server**, never on other servers, host/server kicks, bans, disbands, lobby/end-game exits, or manual exits, while fixing stacked popup messages.

### Max-821.1-20261213

Previous version: Max-821.0-20261206. Upgrade in one click from the panel's auto-update page. Upgrading never touches config.json or webadmin_*.json.

#### 🤖 Fixed QQ group room subscription validation and cleanup

- Fixed `#订阅` (and custom subscribe aliases) replying "subscribed" when given a non-existent or destroyed room code: `RoomMonitorService` now checks `_gameManager.Games` for an active room before saving, and replies that the room does not exist or has closed (hinting the status command) without persisting anything.
- Added `OnGameDestroyed` cleanup and startup pruning of `webadmin_subscriptions.json` so stale subscriptions never trigger false notifications if a room code is later reused.
- Normalized subscription storage keys case-insensitively (with case-insensitive JSON deserialization), added empty-session rejection, and added a fallback display name when both sender name and ID are blank.
- Companion AstrBot plugin `astrbot_plugin_fmpostor` updated to `v1.0.1` so command forwarding matches case-insensitively like the server.

### Max-821.0-20261206

Previous version: Max-820.0-20261206. Upgrade in one click from the panel's auto-update page. Upgrading never touches config.json or webadmin_*.json.

#### 🪪 Fixed friend codes occasionally missing

- When the friend-code lookup at login fails (gateway slow or briefly unreachable), it is retried in the background (after 5 s, 20 s, 1 min and 3 min) and the code is put on the player's live connection and identity as soon as it arrives, no game restart needed. Before, one failed lookup left the player without a friend code until the next login (game restart).
- Later create / search / join-by-code calls no longer keep the placeholder from the failed lookup; they take the real code from the local cache when it is there.
- Identities are renewed when a player joins and when it leaves, so a direct reconnect after a long game (no new login) is still recognised.
- The PUID / friend code a client sends with its join request only fill gaps; they can no longer replace the identity the server got at login.
- Without delta ports identities can only be matched by IP: players whose login and game connection leave from different addresses (mobile networks, IPv6) may still be missed. Enable delta ports (open UDP 22024-22223).

#### 📊 `/api/status` shows the broadcast switch

- Every room carries `public` and `broadcast` (the broadcast switch, changes as soon as the host sends `#m on` / `#m off`); `current` adds `broadcastOffRooms` and `listedRooms`. See [docs/API.md](docs/API.md).

#### 🎛 Panel: room public / private and QQ broadcast switches

- The Games page shows whether each room is public or private and whether its QQ broadcast is on, and admins can switch both:
  - Make public / Make private works like the host's lobby switch; players in the room see it change.
  - Turn on / Turn off works like the host's `#m on` / `#m off`; `/api/status` follows at once.
- Other accounts see the state only, without the buttons. New admin-only endpoints `/webadmin/api/games/visibility` and `/webadmin/api/games/broadcast`.

### Max-820.0-20261206

Previous version: Max-810.0-20261205. Upgrade in one click from the panel's auto-update page. Upgrading never touches config.json or webadmin_*.json.

#### 🆕 Among Us 19.1 support

- PC 19.1 (2026.8.17) and mobile 19.0.1 / 19.1 (2026.9.11) can connect and play with 19.0 players. The panel's Online players version column shows 19.1.
- Platform data of Microsoft Store (Win10) players is read and written in the official format (it carries an Xbox account ID).

#### 📊 Public status endpoint `/api/status` extended

- New: waiting / playing room counts, game traffic (packets per second and bandwidth), the current room list, machine load (CPU, memory, network) and the last 36 hours, one row per 5 minutes (players, rooms, traffic, CPU, memory).
- Private rooms and rooms whose host turned broadcasts off (`#m off`) are listed without code, host or remark: only players and state.
- The history is kept in `logs/status-history.json` across restarts; periods when the server was not running have no rows, so uptime can be derived. `?history=false` leaves it out.
- `/api/counts` is removed: the same numbers are in `current` and `totals` of `/api/status`. See [docs/API.md](docs/API.md).

#### ⌨️ In-game commands start with `#`

- Every in-game command moves from `/` to `#`: `#help`, `#m`, `#report`, `#players`, `#title`, `#auto`, `#nexthost`, `#d`, `#maxplayers`, `#aichat`, `#kick`, `#ban` and so on, same arguments. Messages starting with `/` are ordinary chat (host mods' own `/` commands are unaffected).
- One exception: the new `/cdj send [note]` does what `#m [note]` does, the host pushes the room to the QQ groups, with an optional note.
- The panel, help text and QQ messages show the `#` commands.

#### 🖥 Terminal output saved on its own

- Everything the server window prints (the start-up banner and every log line) is also saved daily in `logs/console/yyyy-MM-dd.log`, without colour codes. The window itself is unchanged.
- The panel's Log center gets a 终端输出 (terminal output) view: recent output by date, keyword search and a download of the day's file. Endpoints in [docs/API.md](docs/API.md).

#### 🧹 Other

- Connections with a truncated handshake (port scanners, probes) now get one warning line and are dropped, instead of an error with a stack trace.

### Max-810.0-20261205

Previous version: Max-800.3-20261202. Upgrade in one click from the panel's auto-update page. Upgrading never touches config.json or webadmin_*.json.

#### 🗂 Log center: player, room and chat logs

- Three logs stored separately, one file per day: `logs/players/` (joins and leaves), `logs/rooms/` (created, started, ended, closed) and `logs/chat/`, named by date (e.g. `2026-12-05.jsonl`), one JSON record per line.
- Every record carries the full picture at that moment: the player's friend code, PUID, FID, IP and port, connection port, platform, version, ping, mods, colour and cosmetics, level, role and task progress; room records carry the room settings and every player.
- Leaves record the reason (left / network drop / kicked / banned / anti-cheat) and how long the player stayed; game ends record the reason, the winner and the duration.
- New panel page "Log center" replaces "Connection logs": filter by date, event, room code, player and text, open any row to see every field, and download the day's JSONL file. "Behavior logs" is renamed "In-game actions".
- The old `chatlog` and `connectlog` folders are no longer written; existing files stay on disk.

#### 💬 New chat messages not showing

Chat used to be saved per "room code_host_game state" folder, so a room was split into different folders before and after the game started, and auto-refresh kept watching the file first opened; commands and filtered messages were never saved. The chat center now shows a whole day's chat per room, with commands, filtered messages, server notices and panel messages labelled.

#### 🖥 Dashboard: system monitor

CPU model and cores, total memory, OS and uptime; live CPU and memory usage, server process usage, network speed, a 3-minute chart and every disk's usage, refreshed every 3 seconds. Works on Windows and Linux.

#### 🎨 Panel redesign

- New look: line icons instead of emoji, tidier tables and forms. Themes: classic light, graphite dark, midnight blue, paper and follow system.
- Every settings card names the file it is saved in (e.g. `webadmin_ai.json`) and explains each setting; each card has a single "Save all" in its header. AI settings are merged into one card.
- The Online players port column is now "Connection port": every player shows the server port they actually connected through, tagged as a delta port or the main port. The delta-port card gains a "Port usage" view: leased ports with their player and room, free ports, and ports that could not be bound.
- The QQ message templates get a full editor and the layout is entirely yours:
  - Three templates: room report, status reply, and a new "room line" template (`{rooms}` writes it once per room, several lines allowed; lines containing `{remark}` are skipped for rooms without a remark), plus the text shown when there are no rooms.
  - Placeholders carry raw values only, with no emoji or formatting: `{server}` `{count}` `{time}` `{date}` `{rooms}` in messages; `{code}` (e.g. ABCDEF) `{players}` `{max}` `{host}` `{state}` `{public}` `{map}` `{impostors}` `{remark}` in the room line. The old `{summary}` still works.
  - A Markdown toolbar (heading, bold, italic, strikethrough, quote, list, divider, undo, redo), one-click placeholders, full-screen editing and a live preview of what the group will see (the same rendering as the real message, using live rooms when there are any).
  - The built-in default templates are rewritten: no emoji, short lines, each room spread over several lines (players, state, host, map, remark); servers that never changed a template switch to the new default, customised templates are kept.
- The in-game `/help` is laid out again: grouped into everyone / host / host · QQ group, one command and a short description per line, sized for the game's chat box.

#### 📊 Public status endpoints

- `GET /api/status`: current rooms, players, public rooms and rooms in progress, connections and rooms created since this start, start time and uptime.
- `GET /api/counts`: just `games`, `players`, `totalConnectedClients` and `totalGames`, named like the older server's status endpoint, so an existing status page only needs its URL changed.
- No login, counts only (no player data), readable from any website.

#### 📖 API reference

New [docs/API.md](docs/API.md): every HTTP endpoint with its path, access level, parameters and response, plus login, log queries and the QQ template placeholders.

#### 🔌 New endpoints

`GET /api/status`, `GET /api/counts`, `GET /webadmin/api/eventlogs/dates`, `POST /webadmin/api/eventlogs/query`, `GET /webadmin/api/eventlogs/chatrooms`, `GET /webadmin/api/eventlogs/download`, `GET /webadmin/api/system/monitor`, `POST /webadmin/api/monitor/preview`. `/webadmin/api/monitor` adds `roomLineTemplate` and `emptyRoomsText`. `/webadmin/api/players` adds `serverPort` and `remotePort`; `/webadmin/api/settings/delta-ports` adds pool usage.

### Max-800.3-20261202

Previous version: Max-800.2-20261129-fix2. Upgrade in one click from the panel's auto-update page.

#### 🧩 Fix: host-only mods such as TONE and EHR failed to create rooms

- Recent host-only mods (e.g. TONE 2.2, EHR) host with Among Us's newer "host modded game" message (tag 25, followed by the mod's GUID). The server did not know this message and dropped it, so after about 15 seconds without a reply the client showed "failed to create game session"; the log said `Server received unknown flag 25.` followed by `reason: GameNotFound`.
- The server now handles this message in the official format, creates the room and records the mod GUID. The log shows `[开房] … 创建了模组房间 …，模组 GUID …`.
- Rooms with a mod GUID follow the official rules: they stay out of the public room list and anti-cheat does not check them (everyone in them runs the same mod).
- Host-only mods also need `Compatibility.AllowHostAuthority` set to `true` in config.json, otherwise players are told the server does not support host authority.

#### 📦 Default configuration attached to the release; upgrades never replace your configuration

- The release has a standalone `config.json` (default settings, no keys); the Windows / Linux archives contain the same file as `config.example.json`, and so does the repository. On a first install rename it to `config.json`, or download the standalone `config.json`.
- The archives deliberately contain no `config.json`: unpacking an upgrade over the server folder, or the panel's auto-update, never replaces your configuration. Auto-update also skips any `config.json`, `config.*.json` and `webadmin_*.json` in the update package, so whatever a package contains, local configuration and panel data are never replaced.
- Defaults: host-only mods allowed (`AllowHostAuthority: true`), anti-cheat off, reconnect on, delta ports off (open UDP 22024–22223 in the firewall / security group first, then set `DeltaPortsEnabled` or turn it on in the panel).
- Before opening the server to others, set `Server.PublicIp` to the server's public IP. With `127.0.0.1` only the server machine itself can connect; other players get a disconnect (`Reliable packet 0 … was not ack'd`).

#### 🪪 Player friend codes / PUIDs no longer show up empty in the panel

When a player logs in (HTTPS token request) the server records their friend code and PUID, then matches them again when they join (UDP, straight to the server). The UDP handshake carries no identity, so the match is by IP or by dedicated port. In each of the cases below the join used to go unmatched: friend code, FID and PUID showed as "-" under Online players and the log said `PUID:(none)`.

- **Server behind a CDN (e.g. Tencent EdgeOne) and then nginx**: the server used to read the CDN node's IP. The real visitor IP is now read first from headers CDNs write themselves: `EO-Connecting-IP` (Tencent EdgeOne), `Ali-CDN-Real-IP` (Aliyun CDN) and `True-Client-IP`, alongside the existing `CF-Connecting-IP` (Cloudflare), before `X-Real-IP` / `X-Forwarded-For`. This needs `TrustAllProxies` enabled under `WebAdmin` in config.json, or the previous hop (e.g. `127.0.0.1` for a local nginx) listed in `TrustedProxies`; both are off by default. Login IPs in the panel's audit log become real IPs too.
- **After a server restart, or with an old token**: game clients cache their login token and may not call `/api/user` again for a long time, while the recorded identity was kept for 10 minutes and lost on restart. Every create, join-by-code and room listing (`/api/games`, which carries the player's own token) now re-registers the identity from the token's PUID, taking the friend code from the local cache without any network call.
- **Delta ports with an old token**: an idle delta port is freed after 5 minutes, so such players used to fall back to the main port and IP matching. Every `/api/games` call now renews or re-allocates the delta port and starts its listener.
- **IPv6 and carrier-grade NAT**: these players log in (HTTPS) and play (UDP) from different IPs, so IP matching cannot work; only delta ports (matching by port) can.

> Servers behind a CDN, or with IPv6 / mobile-network players, should open the delta-port UDP range (default 22024–22223) in the firewall / security group, then enable Server options → Delta ports.

- Logging: the token request logs which IP the identity was registered under (`[Token] Identity … registered for IP …`); identities restored from a token log the IP and the port (`[Token] Identity … restored from matchmaking token …`); unmatched joins explain why.

#### 🧹 Other

- The panel's static-file cache version was bumped so browsers stop using the old script after an upgrade.

### Max-800.2-20261129-fix2

Previous version: Max-800.2-fix1-20261129. Upgrade in one click from the panel's auto-update page.

#### 💬 Every QQ group command is customisable

- The status, help, subscribe, unsubscribe and session ID commands can all be changed under the panel's QQ group broadcast settings, several per group (comma-separated), e.g. help as `菜单` or subscribe as `订阅`. Latin letters are case-insensitive; subscribe and unsubscribe take a room code, with or without a space.
- Conflicts are caught on save: the same command in two groups, or a command starting with a subscribe / unsubscribe command (which would be read as a subscription), is rejected with an explanation.
- The help text and every hint in the replies follow the custom commands. The AstrBot plugin needs no update; changes take effect within 60 seconds.

#### 🎨 Every QQ message redesigned

- AstrBot sends messages to the official QQ bot as QQ-native Markdown, so the `#` at the start of each help line used to become a large heading and the `#` itself disappeared. All QQ messages are now designed for Markdown: a small heading, lists and a quote, bold commands, blank lines between paragraphs.
- Help: one command per line with aliases (e.g. **#帮助** / **#help**), and the in-game `/m` usage as a quote at the end.
- Room report / online rooms: a one-line summary under the heading (room count · updated at), then one line per room: code, players, state (🟢 waiting / 🎮 in game), public / private, host and note.
- Subscribe, unsubscribe, invalid room codes, game-end reminders, session ID and the test message share the same style; subscribing twice now says you are already subscribed.
- `*` `_` `~` and similar characters in player names, the server name and notes are turned into full-width forms so they cannot break the layout.
- New "QQ message layout" option: Markdown (official QQ bot, default) or plain text (platforms that do not render Markdown), each with its own default layout. Templates gain a `{summary}` placeholder; templates you never edited switch to the new layout automatically, edited ones are kept.

#### 🔄 Auto-update

- Version comparison understands fix tags with a build date in the middle (e.g. `Max-800.2-20261129-fix2`).

### Max-800.2-fix1-20261129

Previous version: Max-800.2-20261127. Upgrade in one click from the panel's auto-update page.

#### 📢 QQ group room broadcasts (AstrBot)

- 🆔 New group command `#会话ID` (or `#sid`): @ the bot in a group and it replies with that group's full session ID (UMO) to paste into the panel's target sessions. AstrBot's built-in `/sid` may not answer in QQ official bot groups, so it is no longer needed. Works while broadcasts are still disabled, so you can configure first. The AstrBot plugin needs no update; the new command is delivered automatically.
- ➕ The panel lists groups that recently sent a command under the target sessions box, each with an Add button.
- 🧭 A wrong AstrBot address is explained right away: pointing it at this server (a `/webadmin` path, or localhost plus this server's port) or leaving out `http://` is reported on save and on send, and no request is sent to the server itself; an accidentally pasted API path (`…/api/v1/im/messages`) is stripped.
- 🔑 API key: a key that is too short (only the 12-character prefix AstrBot shows in its list) is flagged; a masked value (`****`) mixed with a new key no longer silently keeps the old key but asks you to paste again; clicking the field selects it.
- 💬 AstrBot errors are translated: invalid key (401, with a hint when the address points at this machine but AstrBot runs elsewhere), missing im scope (403), a malformed session ID or a bare group number, and an unknown bot ID (the first part must match the bot's ID in AstrBot, and a QQ official bot's group ID is not the group number). Saving a bare group number is flagged.
- 📝 Corrected the session ID example in the panel and in the AstrBot plugin README: no more copy-ready `qq_official:GroupMessage:xxxx`.

#### 🔄 Auto-update

- Version comparison understands the `-fixN` suffix (Max-800.2 < Max-800.2-fix1 < Max-800.3).

### Max-800.2-20261127

Previous version: Max-800.1-20261122. Upgrade in one click from the panel's **Auto Update** page.

- 🐱 Startup animation: code cats pull the coloured FANCHUAN banner into view. All six rows start together; odd rows are pulled left to right, even rows right to left, each by a cat walking at the front (about 1 second). While it plays, a hint under the banner says Enter skips it; pressing Enter shows the full banner at once. The hint disappears when the animation ends and startup carries on as usual. When output is redirected (log file / systemd), the console is too narrow, or `FMPOSTOR_NO_ANIMATION=1` is set, the static banner is shown instead.
- 🔍 Settings search in the panel: a new search box in the top bar finds settings on every page (page names, section titles, setting names, input hints, dropdown options). Picking a result switches to that page, scrolls to the setting and highlights it. `Ctrl+K` / `/` to focus, `↑` `↓` to choose, `Enter` to open, `Esc` to close. On phones it lives in the side drawer. Non-admins don't see settings from admin-only pages.

#### 🤖 AI assistant

- ⚡ Streaming replies in the panel AI: text appears as it is generated, with status hints while it searches the web or the model is reasoning, and a **Stop** button. Toggles above the chat turn streaming and web search on or off (saved in this browser only). Works with OpenAI-compatible and Claude endpoints; against an older server the panel falls back to normal requests.
- 📝 Panel AI replies get simple formatting: bold, headings, lists, inline code and code blocks, clickable links.
- 🌐 Web access for the Agent: two new query tools, `web_search` and `fetch_webpage`, let it look things up when it needs current information, and the pages it visited are listed at the end. Agent tool rounds no longer go through the automatic web-search check, which saves one model call per round.
- 🧠 Context: panel chat context is now kept per panel account (all accounts used to share one), and chat and Agent tasks are kept apart, so running the Agent no longer wipes your chat memory. The Agent remembers the request and result of its last few tasks. The chat shows how many messages are in context (for example `6/20`).
- 🎮 Rich text for in-game AI: `/aichat` replies are formatted with the bold, italic, underline, strikethrough, size, colour and font-weight tags Among Us chat supports. The server filters them against an allowlist: sizes are limited to 60%–160%, near-white colours are dropped (chat bubbles are white), any other tag is removed, tags are closed automatically, and truncation never cuts a tag in half. Can be switched off in AI Settings to go back to plain text.
- 🎮 In-game context: kept per player, with the message count set in the panel. After a period of inactivity (30 minutes by default) it starts a new topic, and players can send `/aichat clear` to reset their own context. A question that failed is not left in the context.
- ⚙️ New **Context & in-game output** section in AI Settings: panel context messages, in-game context messages, in-game idle reset, in-game rich text, in-game web search (also needs the web-search master switch). Context can be set to 0 (no context).
- In AI chat history, in-game AI replies are previewed the way they look in game.
- Claude-format endpoints now also search the web when needed.

#### 🔌 Reconnect: real network drops only

- 🛡️ Only network drops (timeouts, network errors) keep a reconnect slot now. Nothing the server disconnects on purpose does: kicks, bans, anti-cheat, panel kicks with a reason, the host removing a player; neither does a player who quits on their own. Panel kicks with a reason and anti-cheat kicks used to be taken for drops. Controlled by `Reconnect.OnlyNetworkDrops` (on by default).
- 🧹 Removed the testing option `Reconnect.DevAllowKickReserve`: kicked players never keep a reconnect slot.
- 👑 Host reconnect (new switch `Reconnect.HostReconnect`, off by default): when the host drops from the network during a round, the server keeps their seat and hands the host role to another connected player who has the reconnect add-on (alive players first). The others never see the host leave, and the round goes on. The old host comes back into their seat as a normal player; the host role is not handed back. The round must have started (not in the intro) and at least one other player must have the add-on; otherwise the host leaves as before. Test it before turning it on in production.
- 🗳️ No more joins at the very end of a meeting: once the host is showing the vote results, is in the exile scene, or voting has less than 10 seconds left, reconnects and spectator joins during the meeting are refused and the reserved slot is left untouched; entering the room code after the meeting is an ordinary reconnect. Before, a player who came in at that point never caught up with the meeting: their screen stayed on voting, the whole room got stuck settling the meeting, and add-ons that auto-kick players removed them, slot and all. This affected every player, not just the host.
- 🔌 Pairs with NebulaResume v3.0 (vote-state fix for players who rejoin during a meeting, continuous tracks for reconnected players in NOS game records / the map replay, add-on performance work).

### Max-800.1-20261122

Previous version: Max-800.0-20261122. Upgrade in one click from the panel's **Auto Update** page.

- 🪪 Fixed friend-code lookups failing: the default gateway address changed from `http://backend.playerinfo.impwm.fcaugame.cn:58080` to `http://backend.playerinfo.impwm.fcaugame.cn` (port 80). Servers that set `WebAdmin:InnerslothApiBaseUrl` in `config.json` themselves are not affected.
- 🔓 The friend-code gateway is now open source: source and a self-hosting guide live in `InnerslothGateway/`, and the release includes Windows / Linux builds. Host your own if the public gateway is unavailable.

### Max-800.0-20261122

Previous version: Turbo-700.0-20261024. A 700 server can upgrade in one click from the panel's **Auto Update** page. Version numbers move from the Turbo series to the **Max** series.

#### 🔌 Reconnect, complete (with NebulaResume v2.0)

- **Rejoin during meetings**: players can now enter while a meeting is running. They vote under their original identity, and the round resumes once the meeting (including the ejection) ends; if that identity was voted out, they come back as a ghost. Needs the host to run NebulaResume v2.0; with older add-ons, joins stay closed during meetings and reopen afterwards.
- **Spectators mid-round**: when spectating is allowed, new players can join a running round as neutral spectators who cannot win or lose.
- **Games end normally after reconnects**: once a win condition is met, old identities that never came back, and old identities already replaced by a new one, are cleaned up, so the game no longer hangs without ending.
- **End-of-game summary**: a player who reconnected several times is listed once, without the placeholder crewmate role, and tagged "reconnected".
- Fixed the extra "Emergency meeting" modifier after reconnecting.
- Fixed bodies spawned mid-round throwing a null reference on every physics frame (stutter).

#### 🖥️ Startup screen

- The console startup screen now matches the "帆船AmongUs服务器" toolbox style: coloured FANCHUAN banner, title, version, listen port / public address / HTTP / config status, and the version in the window title.

#### 🧾 Panel dialogs

- Every panel confirmation (delete, ban, clear…) and the kick-reason input now use an in-page dialog instead of the browser's own popups.
- Fixed: pressing Cancel on a kick still kicked the player. Cancel, Esc or clicking outside the dialog now does nothing.
- Dangerous confirmations use a red button; Enter confirms.

#### ⚡ Performance and stability (no functional changes)

- Switched to workstation (background) GC: noticeably lower resident memory and fewer threads. TieredPGO enabled.
- Null-reference guards for a connection that drops before it is registered, an empty AI reply, JSON files edited to contain null lists, and a delta port starting before the main port is ready.

#### 🍾 Hitokoto ("the hourly drift bottle") is back

- One shared quote for the whole server, refreshed on an interval (hourly by default, configurable). Each welcome message has a chance (5% by default) to use a custom quote instead; the built-in "帆船" line is always in the custom pool.
- Use `{HITOKOTO}` / `{HITOKOTO_FROM}` in welcome texts; the old `<YY>` / `<ZZ>` placeholders still work. Without a placeholder, the quote can be appended automatically.
- When the quote API is unreachable a custom quote is used, so the line is never empty.
- New Hitokoto card on the panel's Welcome page: on/off, refresh interval, custom chance, API URL, custom quotes (`text|source`, one per line), "new quote now".
- The old `Fanchuan.Hitokoto.Config.json` is imported automatically on first start.

#### 👥 New commands: `/players`, `/maxplayers`

- `/players` (also `/list`, `#players`): anyone can use it. It privately lists the room: code, host, players/limit, and each player's number, name, friend code and latency. Long lists are split into several messages.
- `/maxplayers <n>` (also `/maxplayer`, `/max`, `#maxplayers`): the host changes the room size in the lobby (5–127, not below the current player count), and the change is synced to the whole room.
- Both are listed in `/help`.

#### 📢 The game's own report button now reaches the server

- When vanilla or modded players use the report button next to the chat box, the report lands in the panel's "Reports" page, in the same list as `/report` (marked "in-game report button" with the reason).
- The game shows "reported" as usual. Reporting the same player again within 60 s, or more than 5 times a minute, answers "rate limited".
- The interactive `/report` command is unchanged.

#### 🤖 QQ bot now runs through AstrBot (OneBot removed)

- The OneBot/NapCat connection is gone; QQ messages now go through **AstrBot**, which can connect to the **official QQ bot** platform directly.
- Sending: `/m` room reports, scheduled announcements and subscription reminders go out through AstrBot's OpenAPI (`POST /api/v1/im/messages`, with the older `/im/message` as a fallback) to the sessions (UMOs) entered in the panel.
- Group commands: a companion AstrBot plugin, [`astrbot_plugin_fmpostor`](https://github.com/SailingBoat-ovo/astrbot_plugin_fmpostor) (also included in the release), forwards `#在线状态` / `#订阅` / `#退订` / `#帮助` to the server, authenticated with a bridge token.
- `#订阅` reminders are now sent back to the group where the user subscribed (the official QQ bot cannot DM members it only knows from a group).
- For the official QQ bot to post on its own in a group, the group owner must enable "allow the bot to speak proactively in group chat". Replies to group commands are not affected.
- ⚠️ After upgrading, re-enter the QQ settings in the panel (AstrBot address, API key, target sessions). The old OneBot address and group numbers are no longer used, and old subscriptions are not migrated.

#### 📱 Phone (portrait) layout for the panel

- At widths of 760 px or less the panel switches to a phone layout: ☰ slide-out menu, bottom navigation (Rooms / Players / Chat / Reports / More) and a compact top bar.
- Tables become cards (one card per row, with column names), forms use one column, buttons and inputs are bigger, inputs no longer trigger iOS auto-zoom, and dialogs are full-screen.
- The desktop layout is unchanged.

### Turbo-700.0-20261024

Previous version: Turbo-650.0-20260905. A 650 server can upgrade in one click from the panel's **Auto Update** page.

The three headline changes: **Among Us 19.0 support**, **disconnect & reconnect for the NOS mod**, and **all the common plugins built in**.

---

#### 🎮 1. Among Us 19.0 (2026.9.29) support

- New 19.0 compatibility group (PC build 7489 / mobile build 7492): 19.0 clients can connect, host and join normally.
- New role **Spirit Guide** (RoleTypes = 21) and its role options.
- New RPC `SpiritGuideMessage` (67) with anticheat validation: only that role may send it, and the message must carry 1–3 images.
- Game options version bumped to 12; StringNames / RpcCalls / cosmetics data updated.
- New anticheat category `ItemLimits` (counts out of range; switch `EnableItemLimitChecks`, on by default). An `Identifiers` category and its `EnableIdentifierChecks` switch are reserved, but no check uses them yet.
- The close-doors RPC no longer throws a null reference when the sender has no character.

---

#### 🔌 2. Disconnect & reconnect + spectator seats (NOS mod, off by default)

A player who drops can rejoin the same room code and return to the round they were in, with **role / ghost role / modifiers / position / tasks / alive-or-dead state** all restored.

**How to use it**

1. Add this section to the server's `config.json`. Leaving the whole section out turns the feature off completely and keeps the old behaviour:

   ```json
   "Reconnect": {
     "Enabled": true,
     "GracePeriodSeconds": 45,
     "EnableSpectator": false,
     "MaxSpectators": 3,
     "MeetingJoinGraceSeconds": 17,
     "ResumeConfirmSeconds": 10
   }
   ```

2. Players install the companion NOS client add-on **NebulaResume**. Source and install guide: 👉 [SailingBoat-ovo/NebulaResume](https://github.com/SailingBoat-ovo/NebulaResume).
3. After a drop, go back to the main menu and rejoin the same room with "Enter code".

**What the server does**

- **Slot reservation**: when a player drops unexpectedly, the server keeps their slot for `GracePeriodSeconds` (default 45). The same identity (friend code / PUID) can resume within that window. Kicks and bans never reserve a slot.
- **Resume as a new identity**: the returning player enters with a new PlayerId, and the old identity is removed and despawned cleanly, leaving no ghost body. The server **never creates or serialises a character**: the host client spawns the body, and the server only registers it and sends the instructions.
- **Two-phase confirmation**: the slot is only spent once the body is in place and the connection has stayed up for `ResumeConfirmSeconds` (default 10). If the player drops again before that, the slot and its mod state are handed back, so the next attempt can still restore them.
- **Meeting gate**: during a meeting (meeting start → end of voting → exile animation → respawn pick), reconnects and spectator joins are refused **without consuming the slot**. The end of the meeting is taken from the state reported by the host's mod, and joins reopen 2 s later. The fallback is end of voting + `MeetingJoinGraceSeconds` (default 17 s).
- **Mod-state container**: client-reported mod state is stored and forwarded as opaque bytes and never interpreted, so mod updates need no server change.
- **Spectator seats** (`EnableSpectator`): a brand-new player may join a running round as a neutral spectator. Spectators belong to no team and never affect the result. The limit is set by `MaxSpectators`.
- **"Reconnect" page in the panel**: reconnect statistics, players waiting to reconnect, and the reconnect event log (who dropped, who came back, which room, after how long). The log can be cleared in one click. New endpoints: `api/reconnect/logs` · `stats` · `events` · `current` · `clear`.
- Vanilla clients can reconnect too, with vanilla state restored. **Restoring mod state needs the NebulaResume add-on.**
- `DevAllowKickReserve` / `DevAllowHostReserve` are for testing only: they make kicks or host drops reserve a slot. Keep them `false` in production.

**Fixed in the client add-on this release**

- After a reconnect, every other player looked like a crewmate to the reconnecter. The reconnecter now syncs everyone's roles from the host.
- Others saw the reconnecter as a blank crewmate. The restored role is now broadcast to everyone, together with its parameters.
- A reconnect during a meeting put the player back at the meeting table. Position now comes from the player's own body and is frozen to the pre-meeting spot during a meeting.
- A reconnect after a meeting said "no reserved slot" and lost the task list. The resume signal is now sent only after the body has spawned.
- Meeting vote areas showed only names without cosmetics, and the emergency button cooldown was reset.
- After the old body was despawned, the log filled with `SEHException` every frame (several MB). Stale players are now marked as disconnected automatically.

---

#### 🧩 3. Common plugins built in (no separate install)

The plugins that used to be installed separately are now part of the server, work out of the box, and can be managed from the panel. Some of them were already built into earlier versions but never made it into a changelog, so they are recorded here as well.

| Former plugin | Built-in feature |
|---|---|
| Welcome | Private welcome message after joining, with separate texts for **first-time visitors** and **returning players**. Returning players see their last login and total play time. Configurable **delay after joining** (default 3 s, 0–30). Texts are edited in the panel. Placeholders: `{PLAYER_NAME}` `{Room}` `{LAST_LOGIN_TIME}` `{TIME_SINCE_LAST_LOGIN}` `{PLAY_TIME}`. |
| Room adjourn | `/d [reason]`: the host closes the room. |
| Host transfer | `/nexthost`: the host picks a player number and hands the host role over. |
| Titles | A custom title next to the player name; titles and players are managed in the panel. Commands: `/title help`; `/title set 1 true/false` turns titles on or off; `/title set 2 true/false` wraps the title in `[]`; `/title set 3 left/right` puts it before or after the name. |
| Auto start | `/auto on/off`: start automatically when the room is full. `/auto starttime <1–60>` sets the countdown once full; `/auto coldtime <0–300>` sets the cool-down after a round; `/auto help`. |
| Room monitor (QQ groups) | New and full rooms are pushed to QQ groups. `/m on/off` lets the host switch this room's broadcast; `/m [note]` pushes a room report now. In the group: `#在线状态` (customisable), `#订阅` / `#退订` / `#帮助`. |

Type `/help` in game to list every command.

Improvements to these features in this release:

- **Welcome**: new default text, plus a new **delay after joining** and **first-time player message** (leave it empty to share the normal list).
- Fixed the last-login time being overwritten before the welcome was built, so returning players always saw "this session" as their last login.
- Fixed an empty player name in the welcome. The in-game name is not synced yet when the body first spawns, so it is now read after the delay, falling back to the account name.
- Default texts using the old `{Name}` placeholder are migrated to the new default automatically.
- The host hint (the `/m off` explanation), which used to be hard-coded, is now part of the default welcome text and is no longer sent twice.

---

#### 🪪 Friend codes in the lobby social panel

- The social panel in the lobby (the phone button at the top right) now shows every player's friend code, as on the official servers, for vanilla and modded clients alike.
- Cause: the player info objects the server creates always carried an empty friend code and PUID. They now carry the real code obtained at login.
- Placeholder codes, including the `failauth#xxxx` generated when the lookup fails, are no longer sent to clients, so players never try to add a fake code. The panel still shows them.
- A code the host claims is only used when the server has none of its own; it never overrides the server's value.

#### 📶 Real latency in the panel (values below 50 ms now show)

- The old value came from Hazel's smoothed ping, which is clamped internally by `Math.Max(50, …)`, so it never showed less than 50 ms.
- Every connection now gets a Hazel Ping packet every 2 s, and the server times its acknowledgement exactly, with no floor. If probing is unavailable the server falls back to ICMP, then to Hazel.

#### 🖥 Other

- Startup panel redone: drawn in one go (no more ~12 s of line-by-line waiting), with version, port, public IP and config status read from the configuration, and correct alignment for Chinese text.
- Fixed JSONL format misdetection in the player activity log, a regression from the 650 performance work. Mixed-format files are now read correctly.
- Panel restyled (same class names, no functional change).
- Global version string updated to Turbo-700.0-20261024.

---

Older versions: see `Turbo650更新日志.txt` and `Turbo640更新日志.txt`. 更早版本见对应的更新日志文件。
