# Fmpostor

![Introducing Fmpostor Max830.0 — 100 Player Lobbies](docs/images/fmpostor-max830-banner.jpg)

[中文](#中文) · [English](#english)

---

## 中文

**帆船的 Impostor 服务端** —— 面向私服运营者的 All-in-one Among Us 服务端。基于 [Impostor](https://github.com/Impostor/Impostor)（GPL-3.0）二次开发，内置 Web 管理面板与全套自动化运营能力。

> [!IMPORTANT]
> **好友代码依靠网关获取。** 玩家进服时，服务端要用玩家的令牌向 Innersloth 官方接口查询好友代码。Fmpostor 默认通过公共网关 `http://backend.playerinfo.impwm.fcaugame.cn` 查询。
> 公共网关可能限流、需要密钥或暂时不可用 —— **如果你的服务器取不到好友代码（显示占位符），请自己搭建网关**：网关程序已开源，源码和搭建教程见 👉 **[InnerslothGateway/](InnerslothGateway/)**，搭好后在 `config.json` 的 `WebAdmin` 里填 `InnerslothApiBaseUrl`（网关地址）和 `InnerslothProxyKey`（网关密钥）即可。

> 当前版本：**Max-830.0** · 支持 Among Us **19.1** · 完整更新日志见 [CHANGELOG.md](CHANGELOG.md)

### ✨ 核心优势

- 🎮 **支持最新 Among Us 19.1**（含 19.0 新职业 Spirit Guide）
- 🔌 **断线重连**（NOS 模组）— 掉线后重进同一房间，职业 / 位置 / 任务 / 生死全部恢复；会议中也能重连回来投票；新玩家可中途观战
- 🪪 **真实好友码** — 通过网关直连官方（[网关开源，可自建](InnerslothGateway/)），好友码 / PUID 非占位符；大厅社交面板（手机按钮）像官方服一样显示所有人的好友代码
- 🤖 **AI 管家** — 一句话查数据；Agent 自动执行面板操作；游戏内 `#aichat`
- 📼 **对局复盘** — 身份分配 / 击杀链 / 投票时间线全存档
- ⏰ **定时任务 + AI** — 定时发消息、清数据，还能定时让 AI 干活
- 🛡️ **全链路审计** — 举报 / 进出服 / 聊天 / IP 足迹留痕，一键封禁
- 📣 **QQ 群联动**（AstrBot，可直接接入 QQ 官方机器人）— `#在线状态` 查房间、`#m` / `/cdj send` 推送房间报告、`#会话ID` 获取群会话 ID；群命令全部可自定义，消息按 QQ Markdown 排版；配套插件 👉 [astrbot_plugin_fmpostor](https://github.com/SailingBoat-ovo/astrbot_plugin_fmpostor)
- 🧩 **常用插件全部内置** — 欢迎语（含一言）、解散房间、房主转让、称号、自动开局、房间监控，无需另装
- 📱 **手机竖屏面板** — 抽屉菜单 + 底部导航，表格自动变卡片
- 📶 **真实延迟** — 面板延迟精确到个位毫秒（不再被钳在 50ms 以上）
- 🛡️ **风控系统（错误码 C01）** — 管理后台可一键开启「同 IP 重复登录检查」，详见 👉 **[docs/RISK_CONTROL.md](docs/RISK_CONTROL.md)**
- 🏟️ **百人房 / 超大房间支持（16~127 人）** — 内置 MTU 安全分片、Reactor V3 握手与 `Rpc255` 透传、大房间颜色/包体自适应，搭配 CrowdedMod 即可开百人房，详见 👉 **[docs/LARGE_ROOM.md](docs/LARGE_ROOM.md)**

### 🔌 断线重连（NOS）

掉线的玩家用同一个房间号重新加入，就能回到原对局：**职业 / 幽灵职业 / 附加职业 / 位置 / 任务 / 生死** 全部恢复。会议进行中也能进房：重连者以原身份继续投票，散会后自动续局（房主装有 NebulaResume v2.0 时启用；旧版插件维持“会议中不放行、会后自动开放”，保槽不会被浪费）。

- 服务端部分就在本仓库（`src/Fmpostor.Server/Net/State/Game.Reconnect.cs`、`Game.MeetingGate.cs`、`Game.MeetingJoin.cs`、`Net/Reconnect/`、`Net/Custom/NebulaResumeRpc.cs`）。
- **NOS 客户端插件的源码、安装方法和实现说明**在独立仓库 👉 **[SailingBoat-ovo/NebulaResume](https://github.com/SailingBoat-ovo/NebulaResume)**。

开启方法：在 `config.json` 加入（整段不写 = 功能关闭，行为与旧版一致）：

```json
"Reconnect": {
  "Enabled": true,
  "GracePeriodSeconds": 45,
  "EnableSpectator": false,
  "MaxSpectators": 3
}
```

| 配置项 | 默认 | 说明 |
|---|---|---|
| `Enabled` | `false` | 总开关 |
| `GracePeriodSeconds` | `45` | 掉线后保留位置的秒数 |
| `EnableSpectator` | `false` | 允许新玩家中途以观战者加入 |
| `MaxSpectators` | `3` | 每房观战人数上限 |
| `MeetingJoinGraceSeconds` | `17` | 会议结束后的兜底等待秒数 |
| `ResumeConfirmSeconds` | `10` | 回来后稳定连接多久才算真正用掉保槽 |
| `RequireSameIp` | `false` | 要求从同一 IP 回来 |

### 🧩 内置命令

| 命令 | 说明 |
|---|---|
| `#help` | 显示全部命令 |
| `#d [原因]` | 房主解散房间 |
| `#nexthost` | 房主转让 |
| `#auto on/off` · `#auto starttime <秒>` · `#auto coldtime <秒>` | 人满自动开局 |
| `#title help` · `#title set 1/2/3 …` | 称号系统 |
| `#m on/off` · `#m [备注]` | 房间广播开关（控制 QQ 群与网页状态页房号显示）/ 立即推送 |
| `#players` | 查看本房间玩家列表（好友代码、延迟） |
| `#maxplayers <人数>` | 房主在大厅修改最大人数（5~127） |
| `#report` | 交互式举报（也可直接用游戏聊天框旁的举报按钮） |
| `#aichat <内容>` | 与 AI 聊天（需管理员开启） |
| `/cdj send [备注]` | 同 `#m [备注]`：把房间推送到 QQ 群 |

游戏内命令以 `#` 开头（`#help`、`#m` …）；以 `/` 开头的消息按普通聊天处理，`/cdj send` 除外。

### 🧠 AI 管家

- 面板对话带上下文记忆，可对服务器数据做自然语言分析
- **Agent 模式**：AI 自动调用面板接口执行操作（仅管理员可用）
- 游戏内 `#aichat` 私聊 AI（可开关）
- **按需联网**：AI 自行判断何时联网，消息里带网址时直接访问该网页
- 支持任意 OpenAI 兼容端点（智谱 / DeepSeek / Moonshot / OpenAI…）与 Claude API
- **开源版不内置任何 API Key**，服主在面板「AI 设置」自行配置即可启用

### 🛠 更多能力

房间码池 · 多端口池 · 违禁词过滤（含触发统计）· 欢迎语（新老玩家分开、延迟发送）· 称号 · 断线重连记录页 · 数据大屏 · 玩家足迹与时长统计 · 操作日志审计 · 面板三语（简体中文 / 繁體中文 / English）

### 🚀 部署

**Windows**

1. 从 [Releases](https://github.com/SailingBoat-ovo/Fmpostor/releases) 下载 `Fmpostor.Server-win-x64.zip` 并解压
2. 首次部署：把压缩包里的 `config.example.json` 改名为 `config.json`（或从 Release 单独下载 `config.json`），把 `Server.PublicIp` 改成服务器公网 IP（只在本机测试可保持 `127.0.0.1`）；其他项默认即可。升级时直接覆盖程序即可，压缩包里没有 `config.json`，不会动你的配置
3. 双击 `Fmpostor.Server.exe`，在防火墙放行 UDP 22023
4. 游戏内添加服务器：`你的公网IP:22023`

**Linux**

```bash
tar -xzf Fmpostor.Server-linux-x64.tar.gz
chmod +x Fmpostor.Server
[ -f config.json ] || cp config.example.json config.json   # 首次部署，之后改 Server.PublicIp
./Fmpostor.Server
```

开机自启（systemd）——新建 `/etc/systemd/system/fmpostor.service`：

```ini
[Unit]
Description=Fmpostor Among Us Server
After=network.target

[Service]
WorkingDirectory=/opt/fmpostor
ExecStart=/opt/fmpostor/Fmpostor.Server
Restart=always
RestartSec=5

[Install]
WantedBy=multi-user.target
```

然后 `systemctl daemon-reload && systemctl enable --now fmpostor`。

**从源码编译**

```bash
git clone https://github.com/SailingBoat-ovo/Fmpostor.git
cd Fmpostor
dotnet publish src/Fmpostor.Server/Fmpostor.Server.csproj -c Release -r linux-x64 --self-contained false -p:PublishSingleFile=true -o out
# Windows 用 -r win-x64；另支持 linux-arm / linux-arm64 / osx-x64
```

标准 `dotnet publish`，无任何混淆。

**Web 管理面板**

- **官方面板（推荐）**：直接打开 [https://impwm.fcaugame.cn/](https://impwm.fcaugame.cn/)，填入你的服务器地址即可管理 —— 可连接任何 Fmpostor 服务器，无需任何配置
- **自托管**：把仓库 `panel/` 目录上传到任意 PHP 8.0+ 主机即可（同样可连接任何服务器，无白名单限制）

**HTTPS（游戏 16.0.5+ 要求）**

用 Nginx / Caddy 将 443 反代到服务端 22023 端口即可，详见上游文档 [docs/Http-server.md](https://github.com/Impostor/Impostor/blob/master/docs/Http-server.md)。

### 🔧 插件开发

服务端支持 .NET 8 插件：监听开房、进房、聊天、开会、击杀等事件，调用服务端接口，读取自己的配置，添加 HTTP 接口。教程见 👉 **[docs/PLUGIN_DEVELOPMENT.md](docs/PLUGIN_DEVELOPMENT.md)**，可运行的示例在 [samples/HelloPlugin](samples/HelloPlugin)。

全部 HTTP 接口（状态查询、面板、AstrBot 桥接）见 👉 **[docs/API.md](docs/API.md)**；风控错误码（`C01`）见 👉 **[docs/RISK_CONTROL.md](docs/RISK_CONTROL.md)**；百人房部署说明见 👉 **[docs/LARGE_ROOM.md](docs/LARGE_ROOM.md)**。

### 📝 更新日志

**Max-830.0-20270102**（最新）

- 🛡️ 新增风控系统「同 IP 重复登录检查」（错误码 **`C01`**，管理面板「服务器选项」一键开关，默认关闭）：开启后同一公网 IP 不允许第二个在线玩家（不论账号）加入房间并提示 `C01`，自动兼容 IPv4-mapped IPv6、不误伤断线重连保槽，完整说明见 [docs/RISK_CONTROL.md](docs/RISK_CONTROL.md)
- 🏟️ 新增百人房 / 超大房间（16~127 人）原生服务端支持：自动对 `JoinedGame` / `SyncServerObjects` / `QueryPlatformIds` 进行 MTU 安全分片、自动放宽大房间重复/扩展颜色与包体大小限制、内置 Reactor V3 握手响应与 `Rpc255` 透传及 `RequireOnAllClients` 校验、新增 `#impostors` 命令与面板大厅「改上限」功能，详见 [docs/LARGE_ROOM.md](docs/LARGE_ROOM.md)

**Max-821.4-20270101**

- 🔧 修复 H 系列主机模组（EHR / TONE / TOHE / TONX 等）开局与对局中掉线问题：修复 `PackedGameDataTo`（Tag 26）按定长 4 字节读取压缩房号导致 `IndexOutOfRangeException` 断连或整包丢弃的缺陷，并加固 `IsPacketAllowed` 与单子包异常跳过逻辑
- 🛡️ 修复 RTT 探针在网络抖动时触发 `Reliable packet (size=3) was not ack'd` 超时断连：后台事件快照改为只读缓存不再主动启探测、面板无人查看 30 秒后自动停止、单次探针超时未确认前自动从可靠队列摘除回收
- 🧹 修复大厅阶段提前补发房主 `InnerPlayerInfo` 引发的重复生成/冲突，收敛定向同步重复注册告警；修复会议定时器在投票结束或房间销毁后未取消导致 `OnPlayerVoted` 空引用，以及玩家离房后仍触发生成超时与延迟欢迎语的问题
- 🧩 补充 H 系列协议兼容性加固：`InnerLobbyBehaviour` 支持序列化/反序列化与大厅倒计时 RPC（60/61），`InnerPlayerInfo` 完整消费全部任务条目并按任务 ID 匹配完成，`InnerGameManager` 修复逻辑组件下标越界检查

**Max-821.3-20261227**

- 📊 `/api/status` 房号显示改由 `#m on` / `#m off`（`broadcast`）单独控制，不再受房间公开/私密影响；`rooms[]` 新增稳定不透明的房间唯一 `id` 与 Unix 秒级 `lastEndedAt`（对接网页端房间结束订阅提醒）
- 🤖 移除 QQ 群机器人 `#订阅` / `#退订` 功能（房间结束订阅迁移至网页端），保留 `#在线状态`、`#会话ID`、`#帮助` 与 `#m` / `/cdj send` 推送；配套 `astrbot_plugin_fmpostor` 同步更新至 `v1.0.2`

**Max-821.2-20261226**

- 🔌 NOS 断线重连新增服务端权威确认帧 `kind=17`（配合 NebulaResume v3.1）：收到房主能力声明后向房间广播服务端断线重连开关、房主重连开关与保槽时长，彻底杜绝其他服务端、踢出与手动退出误弹重连提示

**Max-821.1-20261213**

- 🤖 修复 QQ 群 `#订阅` 不存在的房间号时也会回复订阅成功：订阅前校验在线房间是否存在且未关闭，房间不存在时提示检查房间号或发送 `#在线状态`
- 🧹 房间销毁及服务端启动时自动清理失效订阅，避免房间号复用误通知；订阅表键改用忽略大小写并补全空会话校验
- 🔌 配套 `astrbot_plugin_fmpostor` 更新至 `v1.0.1`，与服务端一致不区分英文命令大小写

**Max-821.0-20261206**

- 🪪 修复好友代码偶尔识别不到：网关查询失败后自动重试并补上；身份在进出房间时续期，长对局后重连也能认出
- 📊 `/api/status` 每个房间显示是否公开和广播开关（跟随 `#m on` / `#m off`）
- 🎛 面板「游戏房间」显示并可切换每个房间的公开 / 私密和 QQ 广播开关（管理员）

**Max-820.0-20261206**

- 🆕 支持 Among Us 19.1（电脑版和手机版），与 19.0 互通
- 📊 公开状态接口 `/api/status` 新增房间列表、游戏流量、服务器资源和 36 小时历史；删除 `/api/counts`
- ⌨️ 游戏内命令改为 `#` 开头（`#help`、`#m` …）；新增 `/cdj send [备注]`，同 `#m` 推送房间到 QQ 群
- 🖥 终端输出按天保存到 `logs/console/`，面板「日志中心 → 终端输出」可查看、搜索、下载

**Max-810.0-20261205**

- 🗂 日志中心：玩家进出、房间、聊天三类日志按天存为 JSONL，每条带完整玩家和房间信息，面板里可筛选、查看详情、下载
- 💬 修复聊天记录看不到新消息；命令、被拦截的消息也会记录
- 🖥 数据大屏新增系统监控（CPU、内存、磁盘、网络）
- 🎨 面板改版：多主题；每张设置卡片标明保存文件、只有一个「保存全部」；在线玩家显示连接端口；QQ 消息模板完整编辑器（占位符只给原始数据、排版自己写、实时预览）；游戏内 /help 重新排版
- 📊 公开状态接口 `/api/status`，附完整接口文档 [docs/API.md](docs/API.md)

**Max-800.3-20261202**

- 🧩 修复 TONE、EHR 等房主模组开房提示「创建游戏连线区失败」（支持官方模组开房消息）
- 📦 Release 附带默认配置 config.json（不含任何密钥），升级（含面板自动更新）不会覆盖本地配置
- 🪪 面板里玩家的好友码 / PUID 不再显示为空：支持 CDN（腾讯 EdgeOne 等）真实 IP、服务端重启后按令牌恢复身份、多端口分配自动续期（IPv6 / 移动网络玩家请开启多端口分配）

**Max-800.2-20261129-fix2**

- 💬 QQ 群命令全部可自定义（状态 / 帮助 / 订阅 / 退订 / 会话 ID，每组可多个）；所有 QQ 消息按 QQ Markdown 重新排版，另有纯文本模式

**Max-800.2-fix1-20261129**

- 📢 QQ 群广播：新增群命令 `#会话ID` 直接查本群会话 ID，面板可一键添加最近发过命令的群；AstrBot 地址 / API Key / 会话 ID 填错时给出明确说明

**Max-800.2-20261127**

- 🐱 启动动画：代码猫把 FANCHUAN 大字左右对拉出来，按 Enter 可跳过
- 🔍 面板选项搜索：顶栏搜索框可搜所有页面的选项，点结果直接跳到该项（`Ctrl+K`）
- 🤖 AI 助手：面板流式输出、Agent 联网工具、按账号分开的上下文；游戏内 `/aichat` 用 Among Us 聊天富文本（加粗 / 字号 / 颜色 / 字重）回复，带上下文与联网，上下文条数在面板设置
- 🔌 断线重连：只有网络掉线才保留位置（踢出 / 主动退出不保留）；房主重连（`Reconnect.HostReconnect`，默认关闭）；会议快结束时不再放人进来，避免卡住散会结算
- 🔌 配合 NebulaResume v3.0

**Max-800.1-20261122**

- 🪪 修复好友代码获取：网关地址改用 80 端口（原 58080 端口已不可用）
- 🔓 好友代码网关程序开源（[InnerslothGateway/](InnerslothGateway/)），附自建教程

**Max-800.0-20261122**

- 🔌 断线重连完整版：会议中重连、观战者中途加入、重连后正常结算、结算总结里同一人只显示一次并标注“重连玩家”（需 NebulaResume v2.0）
- 🍾 一言回归；👥 新命令 `/players`、`/maxplayers`；📢 接入游戏自带举报按钮
- 🤖 QQ 机器人改用 AstrBot（可接 QQ 官方机器人），配套插件 [astrbot_plugin_fmpostor](https://github.com/SailingBoat-ovo/astrbot_plugin_fmpostor)
- 📱 面板手机竖屏界面；面板所有确认 / 踢人改用自绘对话框（点取消就真的不执行）
- 🖥️ 启动界面改为“帆船AmongUs服务器”彩色字样；内存占用更低；多处空引用防护

**Turbo-700.0-20261024**

- 🎮 支持 Among Us 19.0（2026.9.29）：新职业 Spirit Guide 与新 RPC 的反作弊校验、选项版本 12
- 🔌 NOS 断线重连 + 观战席：保槽、新身份续局、两阶段确认、会议闸门、面板重连记录页；客户端插件见 [NebulaResume](https://github.com/SailingBoat-ovo/NebulaResume)
- 🧩 常用插件全部内置：欢迎语（新老玩家 / 延迟）、`/d`、`/nexthost`、`/title`、`/auto`、QQ 房间监控（补记以往未写进日志的功能）
- 🪪 大厅社交面板显示所有玩家的好友代码
- 📶 面板延迟显示真实值（低于 50ms）
- 启动面板重做、JSONL 日志格式误判修复、面板样式重做

完整内容见 [CHANGELOG.md](CHANGELOG.md)；更早版本见 `Turbo650更新日志.txt`、`Turbo640更新日志.txt`。

### ⚠️ 声明

> 本服务端大部分源码由 AI 产出。使用中遇到任何 bug 或漏洞，欢迎反馈至 [admin@fanchuanovo.cn](mailto:admin@fanchuanovo.cn)。

### 📄 协议

本项目基于 [Impostor](https://github.com/Impostor/Impostor)（GPL-3.0）二次开发，依 [GPL-3.0](LICENSE) 开源。

---

## English

**Fanchuan's Impostor server**: an all-in-one Among Us server for private-server operators. A fork of [Impostor](https://github.com/Impostor/Impostor) (GPL-3.0) with a built-in web admin panel and a full set of automation for running a community server.

> [!IMPORTANT]
> **Friend codes are fetched through a gateway.** When a player joins, the server uses their token to look up the friend code at the official Innersloth API. By default Fmpostor goes through the public gateway `http://backend.playerinfo.impwm.fcaugame.cn`.
> The public gateway may be rate-limited, require a key or be temporarily down. **If your server can't get friend codes (placeholders are shown), host your own gateway**: it is open source, with source and a setup guide in 👉 **[InnerslothGateway/](InnerslothGateway/)**. Then set `InnerslothApiBaseUrl` (gateway address) and `InnerslothProxyKey` (gateway key) under `WebAdmin` in `config.json`.

> Current version: **Max-830.0** · supports Among Us **19.1** · full changelog in [CHANGELOG.md](CHANGELOG.md)

### ✨ Highlights

- 🎮 **Among Us 19.1 support**, including the Spirit Guide role from 19.0
- 🔌 **Disconnect & reconnect** (NOS mod): rejoin the same room after a drop and get role / position / tasks / alive-or-dead state back, even in the middle of a meeting; new players can join a running round as spectators
- 🪪 **Real friend codes**: a gateway talks to the official API ([open source, self-hostable](InnerslothGateway/)), so friend codes and PUIDs are real, not placeholders. The lobby social panel (phone button) shows everyone's friend code, just like the official servers
- 🤖 **AI assistant**: ask about your data in plain language; Agent mode runs panel actions; in-game `#aichat`
- 📼 **Match replays**: role assignment, kill chains and vote timelines are all archived
- ⏰ **Scheduled tasks + AI**: send messages, clean data, or have the AI run jobs on a schedule
- 🛡️ **Full audit trail**: reports, joins/leaves, chat and IP footprints are logged; ban in one click; optional duplicate-IP risk control (**`C01`**) documented in 👉 **[docs/RISK_CONTROL.md](docs/RISK_CONTROL.md)**
- 🏟️ **Large rooms (16–127 players)**: built-in MTU-safe `JoinedGame`/sync chunking, Reactor V3 handshake & `Rpc255` pass-through, and large-room color/packet-size relaxation for **CrowdedMod** lobbies — see 👉 **[docs/LARGE_ROOM.md](docs/LARGE_ROOM.md)**
- 📣 **QQ group integration** (through AstrBot, which connects to the official QQ bot directly): `#在线状态` room list, `#m` / `/cdj send` room reports, `#会话ID` session lookup; every group command is customisable and messages are laid out in QQ Markdown; companion plugin 👉 [astrbot_plugin_fmpostor](https://github.com/SailingBoat-ovo/astrbot_plugin_fmpostor)
- 🧩 **Common plugins built in**: welcome messages (with Hitokoto quotes), close room, host transfer, titles, auto start and room monitor, with no extra installs
- 📱 **Phone-friendly panel**: slide-out menu and bottom navigation; tables turn into cards
- 📶 **Real latency**: the panel shows latency down to single-digit milliseconds (no longer clamped at 50 ms)

### 🔌 Disconnect & reconnect (NOS)

A player who drops can rejoin the same room code and return to the round, with **role / ghost role / modifiers / position / tasks / alive-or-dead state** all restored. Players can also rejoin during a meeting: they vote under their original identity and the round resumes once the meeting ends (enabled when the host runs NebulaResume v2.0; with older add-ons, joins are refused during meetings and reopen automatically afterwards, so no reserved slot is wasted).

- The server side lives in this repository: `src/Fmpostor.Server/Net/State/Game.Reconnect.cs`, `Game.MeetingGate.cs`, `Game.MeetingJoin.cs`, `Net/Reconnect/` and `Net/Custom/NebulaResumeRpc.cs`.
- **The NOS client add-on (source, installation and how it works)** lives in its own repository: 👉 **[SailingBoat-ovo/NebulaResume](https://github.com/SailingBoat-ovo/NebulaResume)**.

To turn it on, add this to `config.json`. Leaving the section out turns the feature off and keeps the old behaviour:

```json
"Reconnect": {
  "Enabled": true,
  "GracePeriodSeconds": 45,
  "EnableSpectator": false,
  "MaxSpectators": 3
}
```

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `false` | Master switch |
| `GracePeriodSeconds` | `45` | How long a dropped player's slot is kept, in seconds |
| `EnableSpectator` | `false` | Let new players join a running round as spectators |
| `MaxSpectators` | `3` | Spectator limit per room |
| `MeetingJoinGraceSeconds` | `17` | Fallback wait after a meeting ends, in seconds |
| `ResumeConfirmSeconds` | `10` | How long a returning player must stay connected before the slot is spent |
| `RequireSameIp` | `false` | Require the player to come back from the same IP |

### 🧩 Built-in commands

| Command | What it does |
|---|---|
| `#help` | List every command |
| `#d [reason]` | Host closes the room |
| `#nexthost` | Host transfer |
| `#auto on/off` · `#auto starttime <s>` · `#auto coldtime <s>` | Auto start when the room is full |
| `#title help` · `#title set 1/2/3 …` | Title system |
| `#m on/off` · `#m [note]` | Toggle this room's broadcast (QQ groups & web status room code) / push a report now |
| `#players` | List the players in this room (friend codes, latency) |
| `#maxplayers <n>` | Host changes the room size in the lobby (5–127) |
| `#report` | Interactive player report (the game's own report button works too) |
| `#aichat <text>` | Chat with the AI (admin must enable it) |
| `/cdj send [note]` | Same as `#m [note]`: push the room to the QQ groups |

In-game commands start with `#` (`#help`, `#m` …); messages starting with `/` are ordinary chat, except `/cdj send`.

### 🧠 AI assistant

- Panel chat with conversation memory; natural-language analysis of server data
- **Agent mode**: the AI calls panel endpoints to carry out actions (admins only)
- In-game `#aichat` private chat with the AI (can be turned off)
- **Web access on demand**: the AI decides when to go online, and opens links included in a message directly
- Works with any OpenAI-compatible endpoint (Zhipu / DeepSeek / Moonshot / OpenAI…) and the Claude API
- **The open-source build ships no API key**; operators add their own under "AI Settings" in the panel

### 🛠 More

Room code pool · multi-port pool · banned-word filter with statistics · welcome messages (separate first-time / returning, delayed) · titles · reconnect log page · data dashboards · player footprints and play time · operation audit log · panel in Simplified Chinese / Traditional Chinese / English

### 🚀 Deployment

**Windows**

1. Download `Fmpostor.Server-win-x64.zip` from [Releases](https://github.com/SailingBoat-ovo/Fmpostor/releases) and unzip it
2. First install: rename the bundled `config.example.json` to `config.json` (or download the standalone `config.json` from the release) and set `Server.PublicIp` to the server's public IP (keep `127.0.0.1` for local testing only); the rest runs as is. To upgrade, just unpack over the old files: the archive has no `config.json`, so your configuration is untouched
3. Run `Fmpostor.Server.exe` and allow UDP 22023 through the firewall
4. Add the server in game: `your-public-ip:22023`

**Linux**

```bash
tar -xzf Fmpostor.Server-linux-x64.tar.gz
chmod +x Fmpostor.Server
[ -f config.json ] || cp config.example.json config.json   # first install; then set Server.PublicIp
./Fmpostor.Server
```

To start on boot, create `/etc/systemd/system/fmpostor.service` with the unit shown in the Chinese section above, then run `systemctl daemon-reload && systemctl enable --now fmpostor`.

**Build from source**

```bash
git clone https://github.com/SailingBoat-ovo/Fmpostor.git
cd Fmpostor
dotnet publish src/Fmpostor.Server/Fmpostor.Server.csproj -c Release -r linux-x64 --self-contained false -p:PublishSingleFile=true -o out
# use -r win-x64 on Windows; linux-arm / linux-arm64 / osx-x64 also work
```

A standard `dotnet publish`, with no obfuscation.

**Web admin panel**

- **Hosted panel (recommended)**: open [https://impwm.fcaugame.cn/](https://impwm.fcaugame.cn/) and enter your server address. It can manage any Fmpostor server with no setup.
- **Self-hosted**: upload the `panel/` folder to any PHP 8.0+ host. It can also connect to any server, with no whitelist.

**HTTPS (required by game 16.0.5+)**

Reverse-proxy port 443 to the server's port 22023 with Nginx or Caddy; see the upstream guide [docs/Http-server.md](https://github.com/Impostor/Impostor/blob/master/docs/Http-server.md).

### 🔧 Plugin development

The server loads .NET 8 plugins: listen to rooms being created, players joining, chat, meetings, kills and more, call the server API, read your own configuration and add HTTP endpoints. Guide: 👉 **[docs/PLUGIN_DEVELOPMENT.md](docs/PLUGIN_DEVELOPMENT.md)**; a working example is in [samples/HelloPlugin](samples/HelloPlugin).

Every HTTP endpoint (status, panel, AstrBot bridge) is documented in 👉 **[docs/API.md](docs/API.md)**. Risk control error codes (`C01`) are in 👉 **[docs/RISK_CONTROL.md](docs/RISK_CONTROL.md)**, and 16–127 player large-room setup is in 👉 **[docs/LARGE_ROOM.md](docs/LARGE_ROOM.md)**.

### 📝 Changelog

**Max-830.0-20270102** (latest)

- 🛡️ Added Risk Control duplicate-IP join blocking (error code **`C01`**, toggleable in WebAdmin Server Options, off by default): blocks a second concurrent player from the same IP regardless of account while ignoring reconnect grace slots and normalizing IPv4-mapped IPv6 — see [docs/RISK_CONTROL.md](docs/RISK_CONTROL.md)
- 🏟️ Added native 16–127 player large-room ("100-player room") server support: MTU-safe `JoinedGame` / `SyncServerObjects` / `QueryPlatformIds` chunking, automatic large-room color & packet-size relaxation, built-in Reactor V3 handshake reply + `Rpc255` pass-through + optional `RequireOnAllClients` mod validation, `#impostors` chat command, and WebAdmin room max-player controls — see [docs/LARGE_ROOM.md](docs/LARGE_ROOM.md)

**Max-821.4-20270101**

- 🔧 Fixed H-series host-only mod (EHR / TONE / TOHE / TONX) disconnects: fixed `PackedGameDataTo` (Tag 26) reading packed v2 game codes as fixed 4-byte integers (which crashed `IntToGameNameV2` or dropped entire packed batches), hardened `IsPacketAllowed`, and skipped single missing-target submessages without aborting the batch
- 🛡️ Fixed `HazelRttProbe` causing `Reliable packet (size=3) was not ack'd` timeout disconnects: background event snapshots now read cached ping passively, active probing auto-stops after 30s of panel inactivity, and unacked probe packets are atomically removed and recycled well before Hazel's 5s disconnect timeout
- 🧹 Restricted host-owned `InnerPlayerInfo` backfill to active rounds (`Starting`/`Started`), demoted expected targeted-spawn duplicate warnings to trace, cancelled `InnerMeetingHud` timers on vote completion/close/game-end/destroy with null-safe event handlers, and prevented post-leave spawn timeouts and delayed welcome messages
- 🧩 Hardened host-mod protocol handling: `InnerLobbyBehaviour` serialization/deserialization and lobby timer RPCs (60/61), full `InnerPlayerInfo` task deserialization & ID-based `CompleteTask` lookup, and `InnerGameManager` component bounds check

**Max-821.3-20261227**

- 📊 `/api/status` room code visibility now follows `#m on` / `#m off` (`broadcast`) only regardless of room public/private status; `rooms[]` adds an opaque stable room `id` and Unix-second `lastEndedAt` to power web-based round-end reminders
- 🤖 Removed QQ bot `#订阅` / `#退订` room subscriptions (moved to the web status page), keeping `#在线状态`, `#会话ID`, `#帮助` and `#m` / `/cdj send`; companion `astrbot_plugin_fmpostor` updated to `v1.0.2`

**Max-821.2-20261226**

- 🔌 Added authoritative `kind=17` server confirmation frame for NOS disconnect-reconnect (pairs with NebulaResume v3.1): broadcasts whether reconnect and host-reconnect are enabled plus the grace period, eliminating false prompts on other servers, kicks, and manual exits

**Max-821.1-20261213**

- 🤖 Fixed QQ `#订阅` reporting success for non-existent room codes: verifies an active room exists before subscribing and prompts to check `#在线状态` when missing
- 🧹 Automatically cleans up subscriptions when a room is destroyed or on server startup so reused codes never notify old subscribers; normalizes subscription keys case-insensitively and rejects empty sessions
- 🔌 Companion `astrbot_plugin_fmpostor` updated to `v1.0.1` for case-insensitive command matching

**Max-821.0-20261206**

- 🪪 Fixed friend codes occasionally missing: failed gateway lookups are retried and filled in; identities are renewed on join and leave, so reconnects after long games are recognised
- 📊 `/api/status` shows whether each room is public and its broadcast switch (follows `#m on` / `#m off`)
- 🎛 The panel's Games page shows and switches each room's public / private state and QQ broadcast (admins)

**Max-820.0-20261206**

- 🆕 Among Us 19.1 support (PC and mobile), crossplay with 19.0
- 📊 Public `/api/status` adds the room list, game traffic, machine load and a 36-hour history; `/api/counts` removed
- ⌨️ In-game commands now start with `#` (`#help`, `#m` …); new `/cdj send [note]` pushes the room to the QQ groups like `#m`
- 🖥 Terminal output is saved daily in `logs/console/`; view, search and download it in the panel (Log center → 终端输出)

**Max-810.0-20261205**

- 🗂 Log center: player, room and chat logs saved daily as JSONL with full player and room details; filter, inspect and download them in the panel
- 💬 Fixed new chat messages not showing; commands and filtered messages are saved too
- 🖥 Dashboard system monitor (CPU, memory, disks, network)
- 🎨 Panel redesign: themes; every settings card names its file and has one "Save all"; online players show their connection port; full QQ message template editor (raw placeholders, your own layout, live preview); in-game /help laid out again
- 📊 Public status endpoint `/api/status`, plus a full API reference in [docs/API.md](docs/API.md)

**Max-800.3-20261202**

- 🧩 Fixed host-only mods such as TONE and EHR failing to create rooms (official "host modded game" message supported)
- 📦 Default config.json attached to the release (no keys); upgrades, including panel auto-update, never replace your configuration
- 🪪 Player friend codes / PUIDs no longer show up empty: real client IPs behind CDNs (Tencent EdgeOne etc.), identities restored from the token after a restart, delta ports renewed automatically (enable delta ports for IPv6 / mobile-network players)

**Max-800.2-20261129-fix2**

- 💬 Every QQ group command is customisable (status / help / subscribe / unsubscribe / session ID, several each); all QQ messages redesigned for QQ Markdown, with a plain-text mode

**Max-800.2-fix1-20261129**

- 📢 QQ group broadcasts: new `#会话ID` group command shows the group's session ID, the panel adds recently seen groups in one click, and wrong AstrBot addresses, API keys or session IDs are explained clearly

**Max-800.2-20261127**

- 🐱 Startup animation: code cats pull the FANCHUAN banner in from both sides; Enter skips it
- 🔍 Settings search in the panel: the top-bar search box finds settings on every page and jumps straight to them (`Ctrl+K`)
- 🤖 AI assistant: streaming panel replies, web tools for the Agent, per-account context; in-game `/aichat` replies use Among Us chat rich text (bold / size / colour / weight), with context and web search, and the context size is set in the panel
- 🔌 Reconnect: only network drops keep a slot (kicks and leaving on purpose don't); host reconnect (`Reconnect.HostReconnect`, off by default); no joins at the very end of a meeting, so the room no longer gets stuck settling it
- 🔌 Pairs with NebulaResume v3.0

**Max-800.1-20261122**

- 🪪 Fixed friend-code lookup: the gateway is now reached on port 80 (port 58080 no longer works)
- 🔓 The friend-code gateway is now open source ([InnerslothGateway/](InnerslothGateway/)), with a self-hosting guide

**Max-800.0-20261122**

- 🔌 Reconnect, complete: rejoin during meetings, spectators joining mid-round, normal game end after reconnects, and an end-of-game summary that lists each player once with a "reconnected" tag (needs NebulaResume v2.0)
- 🍾 Hitokoto is back; 👥 new `/players` and `/maxplayers` commands; 📢 the game's own report button now reaches the panel
- 🤖 QQ bot now runs through AstrBot (works with the official QQ bot); companion plugin [astrbot_plugin_fmpostor](https://github.com/SailingBoat-ovo/astrbot_plugin_fmpostor)
- 📱 Phone layout for the panel; every panel confirmation and kick now uses an in-page dialog (Cancel really cancels)
- 🖥️ New startup screen; lower memory use; extra null-reference guards

**Turbo-700.0-20261024**

- 🎮 Among Us 19.0 (2026.9.29) support: the new Spirit Guide role, anticheat validation for its new RPC, options version 12
- 🔌 NOS disconnect & reconnect + spectator seats: slot reservation, resume as a new identity, two-phase confirmation, meeting gate and a reconnect log page in the panel. The client add-on is [NebulaResume](https://github.com/SailingBoat-ovo/NebulaResume)
- 🧩 Common plugins built in: welcome messages (first-time / returning, delay), `/d`, `/nexthost`, `/title`, `/auto` and the QQ room monitor (including features that were built in earlier but never logged)
- 🪪 The lobby social panel shows every player's friend code
- 📶 Real latency in the panel (below 50 ms)
- Startup panel redone, JSONL log format fix, panel restyle

Full details in [CHANGELOG.md](CHANGELOG.md); older versions in `Turbo650更新日志.txt` and `Turbo640更新日志.txt`.

### ⚠️ Disclaimer

> Most of this server's source code was generated by AI. If you find a bug or vulnerability, please report it to [admin@fanchuanovo.cn](mailto:admin@fanchuanovo.cn).

### 📄 License

Based on [Impostor](https://github.com/Impostor/Impostor) (GPL-3.0) and released under [GPL-3.0](LICENSE).
