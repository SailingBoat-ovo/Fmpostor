# 插件开发 / Plugin development

[中文](#中文) · [English](#english)

---

## 中文

Fmpostor 服务端可以加载插件：插件是一个 .NET 8 类库（DLL），放进服务端的 `plugins` 文件夹，服务端启动时自动加载。插件能监听游戏里发生的事（开房、进房、聊天、开会、击杀……），调用服务端的接口（改名、私聊、踢人、发自定义消息……），读取自己在 `config.json` 里的配置，还能在服务端的 HTTP 端口上加自己的接口。

完整可运行的示例在 [`samples/HelloPlugin`](../samples/HelloPlugin)，本文的代码都出自它。

### 目录

1. [准备工作](#1-准备工作)
2. [创建插件项目](#2-创建插件项目)
3. [最小插件](#3-最小插件)
4. [编译、安装、加载](#4-编译安装加载)
5. [监听事件](#5-监听事件)
6. [事件一览](#6-事件一览)
7. [常用接口](#7-常用接口)
8. [读取配置](#8-读取配置)
9. [添加 HTTP 接口](#9-添加-http-接口)
10. [自定义消息与 RPC](#10-自定义消息与-rpc)
11. [插件之间的依赖](#11-插件之间的依赖)
12. [注意事项](#12-注意事项)
13. [从 Impostor 插件迁移](#13-从-impostor-插件迁移)

### 1. 准备工作

- 安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。插件必须以 `net8.0` 为目标框架。
- 克隆本仓库：插件编译时要引用 `src/Fmpostor.Api`（Fmpostor.Api 目前没有发布到 NuGet）。

```bash
git clone https://github.com/SailingBoat-ovo/Fmpostor.git
```

- 插件引用的 Fmpostor.Api 最好和服务器上运行的 Fmpostor 是同一个版本。服务端升级后，如果插件报找不到方法或类型，用新版源码重新编译插件。

### 2. 创建插件项目

新建一个类库项目，比如放在仓库的 `samples/` 下（放在别处也行，改一下引用路径）：

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <Version>1.0.0</Version>
    <Authors>YourName</Authors>
  </PropertyGroup>

  <ItemGroup>
    <!-- 服务端自带 Fmpostor.Api：编译时引用，但不要复制到输出目录 -->
    <ProjectReference Include="..\..\src\Fmpostor.Api\Fmpostor.Api.csproj">
      <Private>false</Private>
      <ExcludeAssets>runtime</ExcludeAssets>
    </ProjectReference>
  </ItemGroup>

  <ItemGroup>
    <!-- 只有要加 HTTP 接口（第 9 节）时才需要 -->
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>

</Project>
```

- `<Version>` 和 `<Authors>` 会显示在服务端的加载日志里。
- 即使不小心把 `Fmpostor.Api.dll` 复制到 `plugins` 文件夹，服务端也会忽略它，始终使用自带的版本。

### 3. 最小插件

```csharp
using System.Threading.Tasks;
using Fmpostor.Api.Plugins;
using Microsoft.Extensions.Logging;

[FmpostorPlugin("com.example.hello")]
public sealed class HelloPlugin : PluginBase
{
    private readonly ILogger<HelloPlugin> _logger;

    public HelloPlugin(ILogger<HelloPlugin> logger)
    {
        _logger = logger;
    }

    public override ValueTask EnableAsync()
    {
        _logger.LogInformation("HelloPlugin enabled");
        return default;
    }

    public override ValueTask DisableAsync()
    {
        _logger.LogInformation("HelloPlugin disabled");
        return default;
    }
}
```

规则：

- 每个插件 DLL 里**恰好一个**插件类：非抽象、继承 `PluginBase`（或实现 `IPlugin`）、带 `[FmpostorPlugin("唯一ID")]`。ID 建议用反向域名格式，其他插件声明依赖时用的就是它。
- 每个 DLL 里**最多一个**启动类，实现 `IPluginStartup`（或 `IPluginHttpStartup`），用来注册服务、读配置、加 HTTP 接口。启动类需要有无参构造函数。
- 不满足这两条的 DLL 会被跳过，日志里有警告。
- 插件类由依赖注入创建，构造函数可以直接要服务端的服务（见第 7 节）和你在启动类里注册的服务。
- `EnableAsync` 在服务端启动时调用，`DisableAsync` 在服务端正常关闭时调用。目前不支持热重载：更新插件要重启服务端。

### 4. 编译、安装、加载

```bash
dotnet build -c Release
```

把 `bin/Release/net8.0/` 里的插件 DLL（`.pdb` 可选，方便看报错行号）复制到服务端的 `plugins` 文件夹，然后重启服务端。

- `plugins` 文件夹在服务端的**工作目录**下，也就是 `config.json` 所在的目录：Windows 下双击 exe 时是 exe 所在目录；Linux 下用 systemd 时是 `WorkingDirectory`。文件夹不存在就自己建。
- 插件自己引用的第三方库（NuGet 包的 DLL）放进同一工作目录下的 `libraries` 文件夹，不要放进 `plugins`：`plugins` 里的每个 DLL 都会被当成插件检查。
- 也可以在 `config.json` 里额外指定目录：

```json
"PluginLoader": {
  "Paths": [ "/opt/fmpostor-plugins" ],
  "LibraryPaths": [ "/opt/fmpostor-libs" ]
}
```

加载成功时日志是这样的：

```
[INF] Loading plugins.
[INF] Enabling plugin com.example.hello HelloPlugin (1.0.0) by YourName.
[INF] HelloPlugin enabled
[INF] Loaded 1 plugin.
```

### 5. 监听事件

事件处理方法写在实现了 `IEventListener` 的类里，方法上加 `[EventListener]`，第一个参数是事件接口。有两种注册方式。

**方式一：单独的监听类，在启动类里注册（推荐）**

```csharp
public sealed class HelloStartup : IPluginStartup
{
    public void ConfigureHost(IHostBuilder host) { }

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IEventListener, ChatListener>();
    }
}

public sealed class ChatListener : IEventListener
{
    [EventListener]
    public async ValueTask OnPlayerChat(IPlayerChatEvent e)
    {
        if (e.Message.Trim() == "/ping")
        {
            e.IsCancelled = true; // 其他玩家看不到这条消息
            await e.PlayerControl.SendChatToPlayerAsync("pong", e.PlayerControl);
        }
    }
}
```

**方式二：在插件类里写，启用时把自己注册上**

> ⚠️ 插件类虽然也是 `IEventListener`，但服务端**不会**自动注册它。只在插件类上写 `[EventListener]` 方法而不注册，这些方法永远不会被调用。

```csharp
[FmpostorPlugin("com.example.hello")]
public sealed class HelloPlugin : PluginBase
{
    private readonly IEventManager _eventManager;
    private IDisposable? _registration;

    public HelloPlugin(IEventManager eventManager) => _eventManager = eventManager;

    public override ValueTask EnableAsync()
    {
        _registration = _eventManager.RegisterListener(this);
        return default;
    }

    public override ValueTask DisableAsync()
    {
        _registration?.Dispose();
        return default;
    }

    [EventListener]
    public void OnGameCreated(IGameCreatedEvent e) { /* ... */ }
}
```

细节：

- 处理方法只能返回 `void` 或 `ValueTask`。返回 `Task` 或其他类型会在注册时抛异常。需要 `await` 时写 `async ValueTask`，不要写 `async void`。
- 第一个参数之后还可以加参数，服务端会从依赖注入容器里取对应的服务传进来，例如 `public void OnStart(IGameStartedEvent e, IGameManager games)`。
- 参数可以写父接口：`IGameEvent` 会收到所有游戏事件，`IPlayerEvent` 会收到所有玩家事件。
- **优先级**：`[EventListener(EventPriority.High)]`。数值大的先执行，顺序是 `Monitor` → `Highest` → `High` → `Normal`（默认）→ `Low` → `Lowest`。
- **可取消的事件**（实现了 `IEventCancelable`）：把 `e.IsCancelled = true` 就取消了。事件被前面的处理方法取消后，后面的处理方法默认不再调用；要照样收到，写 `[EventListener(IgnoreCancelled = true)]`。
- 同一个事件的处理方法按顺序一个一个执行，其中一个抛出异常，后面的都不会再执行，日志里会有 `Invocation of event … threw an exception`。处理方法里请自己 `try/catch`。
- 服务端自带的功能（面板、违禁词、欢迎语、断线重连等）也是事件监听者，和插件一起参与排序。

### 6. 事件一览

命名空间：`Fmpostor.Api.Events`（游戏事件）、`Fmpostor.Api.Events.Player`、`Fmpostor.Api.Events.Meeting`、`Fmpostor.Api.Events.Client`。

| 事件 | 什么时候触发 | 主要属性 |
|---|---|---|
| `IClientConnectionEvent` | 客户端连上 UDP，刚收到握手 | `Connection`, `HandshakeData` |
| `IClientConnectedEvent` | 客户端握手完成 | `Connection`, `Client` |
| `IGameCreationEvent` | 有人要开房，房间还没建（可取消） | `Client`, `GameCode`（可改，指定房间号） |
| `IGameCreatedEvent` | 房间已建好 | `Game`, `Host` |
| `IGamePlayerJoiningEvent` | 玩家正在进房 | `Player`, `JoinResult`（可设置，拒绝进房） |
| `IGamePlayerJoinedEvent` | 玩家已进房 | `Player` |
| `IGamePlayerLeftEvent` | 玩家离开 | `Player`, `IsBan` |
| `IGameHostChangedEvent` | 房主变了 | `PreviousHost`, `NewHost` |
| `IGameOptionsChangedEvent` | 房间设置变了 | `ChangedBy` |
| `IGameAlterEvent` | 房间公开 / 私密切换 | `IsPublic` |
| `IGameStartingEvent` | 房主点了开始 | |
| `IGameStartedEvent` | 游戏开始，角色已分配 | |
| `IGameEndedEvent` | 本局结束 | `GameOverReason` |
| `IGameDestroyedEvent` | 房间销毁 | |
| `IGamePlayerReportEvent` | 玩家用游戏自带的举报菜单举报别人 | `Reporter`, `Reported`, `Reason`, `Outcome`（可设置） |
| `IPlayerSpawnedEvent` | 玩家角色生成（进房后） | |
| `IPlayerDestroyedEvent` | 玩家角色销毁 | |
| `IPlayerChatEvent` | 玩家发聊天消息（可取消） | `Message`, `SendToAllPlayers`（可改） |
| `IPlayerSetStartCounterEvent` | 大厅开始倒计时变化 | `SecondsLeft` |
| `IPlayerMovementEvent` | 玩家移动（非常频繁，处理要快） | |
| `IPlayerEnterVentEvent` / `IPlayerExitVentEvent` / `IPlayerVentEvent` | 进管道 / 出管道 / 在管道间移动 | `Vent` / `NewVent` |
| `IPlayerCheckMurderEvent` | 有人要击杀，服务端检查时（可取消） | `Victim`, `Result`（可改） |
| `IPlayerMurderEvent` | 击杀发生 | `Victim`, `Result` |
| `IPlayerCompletedTaskEvent` | 完成任务 | `Task` |
| `IPlayerStartMeetingEvent` | 有人拍桌子或报告尸体 | `Body`（拍桌子时为 null） |
| `IPlayerVotedEvent` | 投票 | `VotedFor`, `VoteType` |
| `IPlayerExileEvent` | 被投出去 | |
| `IMeetingStartedEvent` | 会议开始 | `MeetingHud` |
| `IMeetingEndedEvent` | 会议结束 | `Exiled`, `IsTie` |

所有玩家事件都有 `Game`、`ClientPlayer`、`PlayerControl`；所有游戏事件都有 `Game`。

### 7. 常用接口

下面这些服务可以直接写进插件类、监听类或启动类注册的服务的构造函数：

| 服务 | 用途 |
|---|---|
| `IGameManager` | `Games` 所有房间，`Find(code)` 按房间号找，`CreateAsync(...)` 由插件开房，`RemoveAsync(code)` |
| `IClientManager` | `Clients` 所有在线客户端（包括还没进房的） |
| `IEventManager` | `RegisterListener(...)` 注册监听，`CallAsync(...)` 触发事件 |
| `ICustomMessageManager<ICustomRpc>` / `ICustomMessageManager<ICustomRootMessage>` | 注册自定义 RPC / 根消息（第 10 节） |
| `ILogger<T>` | 写日志，和服务端日志在一起 |
| `IOptions<T>` | 读配置（第 8 节） |
| `IHttpClientFactory` | 发 HTTP 请求 |

常用对象：

- `IGame`：`Code` 房间号、`Players`、`Host`、`GameState`、`Options` 房间设置、`IsPublic`、`DisplayName`、`IsHostAuthoritive`（房主是否用了 +25 房主权限）、`ModGuid`（模组开房时登记的模组 GUID）、`Items`（插件可以存自己的数据）；方法 `SetPrivacyAsync`、`SyncSettingsAsync`、`BanIp`、`GetClientPlayer(clientId)`、`SendToAllAsync`、`StartRpc` / `FinishRpcAsync`。
- `IClientPlayer`（房间里的一个玩家）：`Client`、`Game`、`Character`（他的 `IInnerPlayerControl`，刚进房时可能为 null）、`IsHost`；方法 `KickAsync`、`BanAsync`。
- `IClient`（一个连接）：`Name`、`FriendCode`、`Puid`、`GameVersion`、`Language`、`Connection`（`EndPoint` IP 和端口、`AveragePing`）、`Items`；方法 `DisconnectAsync(DisconnectReason.Custom, "提示文字")`。
- `IInnerPlayerControl`（游戏里的角色）：`PlayerId`、`PlayerInfo`（`PlayerName`、`RoleType`、`IsImpostor`、`IsDead`、`Tasks`、`CurrentOutfit`）；方法 `SetNameAsync`、`SetColorAsync`、`SetHatAsync` 等换装、`SendChatAsync`（以他的名义对所有人说话）、`SendChatToPlayerAsync(text, target)`（只让 target 看到）、`MurderPlayerAsync`、`ExileAsync` 等。

例子：玩家进房后私聊欢迎语、给房主名字加前缀：

```csharp
[EventListener]
public async ValueTask OnPlayerSpawned(IPlayerSpawnedEvent e)
{
    await e.PlayerControl.SendChatToPlayerAsync("欢迎！输入 /ping 试试", e.PlayerControl);

    if (e.ClientPlayer.IsHost && e.PlayerControl.PlayerInfo is { } info && !info.PlayerName.StartsWith("[房主]"))
    {
        await e.PlayerControl.SetNameAsync("[房主]" + info.PlayerName);
    }
}
```

### 8. 读取配置

插件可以在服务端的 `config.json` 里加一段自己的配置：

```json
"HelloPlugin": {
  "Greeting": "欢迎来到本服务器！",
  "PingCommand": "/ping"
}
```

在启动类的 `ConfigureHost` 里绑定，然后在任何地方注入 `IOptions<HelloConfig>`：

```csharp
public sealed class HelloConfig
{
    public string Greeting { get; set; } = "Welcome!";
    public string PingCommand { get; set; } = "/ping";
}

public void ConfigureHost(IHostBuilder host)
{
    host.ConfigureServices((context, services) =>
        services.Configure<HelloConfig>(context.Configuration.GetSection("HelloPlugin")));
}
```

配置段名不要和服务端已有的段重名（`Server`、`HttpServer`、`AntiCheat`、`Compatibility`、`Timeout`、`Debug`、`WebAdmin`、`Reconnect`、`PluginLoader`）。改配置后要重启服务端。

### 9. 添加 HTTP 接口

启动类改为实现 `IPluginHttpStartup`，在 `ConfigureWebApplication` 里挂自己的路径。接口和游戏、面板共用同一个 HTTP 端口（默认 22023），需要 `config.json` 里 `HttpServer.Enabled` 为 `true`（默认就是）。

```csharp
public void ConfigureWebApplication(IApplicationBuilder app)
{
    // GET http://服务器:22023/hello-plugin/status
    app.Map("/hello-plugin/status", branch => branch.Run(async context =>
    {
        var games = context.RequestServices.GetRequiredService<IGameManager>().Games.ToList();
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            rooms = games.Count,
            players = games.Sum(g => g.PlayerCount),
        }));
    }));
}
```

- 用自己插件名开头的路径，不要占用服务端的 `/api`、`/webadmin`（面板接口前缀，可在 `WebAdmin.PathPrefix` 改）以及根路径 `/`。
- 插件的 HTTP 接口**没有任何登录校验**，谁都能访问。会改动数据的接口请自己加密钥校验。

### 10. 自定义消息与 RPC

模组客户端和服务端之间可以收发自己的消息：

- `ICustomRpc`：房间内对某个网络对象发的自定义 RPC。实现 `Id` 和 `HandleRpcAsync(...)`（返回 `true` 表示照常转发给其他玩家，返回 `false` 表示由服务端处理掉，不转发），然后注入 `ICustomMessageManager<ICustomRpc>` 调用 `Register(...)`。
- `ICustomRootMessage`：顶层自定义消息（和开房、进房同一层）。实现 `Id` 和 `HandleMessageAsync(client, reader, messageType)`，注册到 `ICustomMessageManager<ICustomRootMessage>`。

注意：

- RPC 编号 **128** 已被断线重连（NebulaResume）占用，请不要使用。
- 顶层消息编号 0–26 是 Among Us 官方消息，不要使用。
- `Register(...)` 返回的 `IDisposable` 在 `DisableAsync` 里释放。

### 11. 插件之间的依赖

```csharp
[FmpostorPlugin("com.example.addon")]
[FmpostorDependency("com.example.hello", DependencyType.HardDependency)]
public sealed class AddonPlugin : PluginBase { }
```

| 类型 | 含义 |
|---|---|
| `HardDependency` | 必须有这个插件，没有就不加载本插件；有的话先加载它 |
| `SoftDependency` | 有这个插件的话先加载它，没有也照常加载本插件 |
| `LoadBefore` | 本插件要在这个插件之前加载 |

### 12. 注意事项

- **不要阻塞**：事件处理在服务端的网络处理流程里执行，不要 `Thread.Sleep`、不要同步等待网络请求（`.Result` / `.Wait()`）。耗时操作用 `async ValueTask`，或者丢到后台任务里。
- **频繁事件**：`IPlayerMovementEvent` 每秒触发很多次，里面只做很轻的事。
- **角色可能为空**：`IClientPlayer.Character`、`IInnerPlayerControl.PlayerInfo` 在玩家刚进房、还没生成角色时为 null，用之前判断。
- **房主模组房间**：`IGame.IsHostAuthoritive` 为 `true` 时游戏逻辑大多由房主模组控制，服务端改名、击杀之类的操作可能会被房主模组覆盖。
- **断线重连**：开启断线重连时，玩家掉线后位置会保留一段时间，`IClientPlayer.IsAwaitingReconnect` 为 `true`；不要把这种状态当成玩家已经离开。
- **调试**：可以用源码直接运行 Debug 版服务端（`dotnet run --project src/Fmpostor.Server`），在 `config.json` 的 `PluginLoader.Paths` 里填插件的 `bin/Debug/net8.0` 目录，改完插件重新编译、重启服务端即可。
- 仓库里的 `src/Fmpostor.Plugins.Example` 是另一个示例，演示了各类事件监听。

### 13. 从 Impostor 插件迁移

Fmpostor 基于 [Impostor](https://github.com/Impostor/Impostor)，插件接口基本一致，但命名空间和特性名改了，现成的 Impostor 插件 DLL 不能直接加载，需要改一下源码重新编译：

| Impostor | Fmpostor |
|---|---|
| `Impostor.Api.*` 命名空间 | `Fmpostor.Api.*` |
| `[ImpostorPlugin(...)]` | `[FmpostorPlugin(...)]` |
| `[ImpostorDependency(...)]` | `[FmpostorDependency(...)]` |
| NuGet 包 `Impostor.Api` | 引用本仓库的 `src/Fmpostor.Api` |

`Impostor.Hazel` 命名空间（消息读写）没有改名，保持不变。

---

## English

The Fmpostor server can load plugins. A plugin is a .NET 8 class library (DLL) placed in the server's `plugins` folder and loaded when the server starts. Plugins can listen to what happens in game (rooms created, players joining, chat, meetings, kills…), call the server's API (rename, private messages, kicks, custom messages…), read their own section of `config.json`, and add their own endpoints on the server's HTTP port.

A complete, working example lives in [`samples/HelloPlugin`](../samples/HelloPlugin); the code below comes from it.

### Contents

1. [Prerequisites](#1-prerequisites)
2. [Create the plugin project](#2-create-the-plugin-project)
3. [A minimal plugin](#3-a-minimal-plugin)
4. [Build, install, load](#4-build-install-load)
5. [Listening to events](#5-listening-to-events)
6. [Event reference](#6-event-reference)
7. [Common API](#7-common-api)
8. [Configuration](#8-configuration)
9. [HTTP endpoints](#9-http-endpoints)
10. [Custom messages and RPCs](#10-custom-messages-and-rpcs)
11. [Dependencies between plugins](#11-dependencies-between-plugins)
12. [Things to keep in mind](#12-things-to-keep-in-mind)
13. [Porting Impostor plugins](#13-porting-impostor-plugins)

### 1. Prerequisites

- Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Plugins must target `net8.0`.
- Clone this repository: plugins compile against `src/Fmpostor.Api` (Fmpostor.Api is not published on NuGet yet).

```bash
git clone https://github.com/SailingBoat-ovo/Fmpostor.git
```

- Build against the same Fmpostor version the server runs. If a plugin reports missing methods or types after a server upgrade, rebuild it against the new source.

### 2. Create the plugin project

Create a class library, for example under `samples/` in the repository (anywhere works; adjust the reference path):

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <Nullable>enable</Nullable>
    <Version>1.0.0</Version>
    <Authors>YourName</Authors>
  </PropertyGroup>

  <ItemGroup>
    <!-- The server ships Fmpostor.Api: compile against it, but do not copy it into the output -->
    <ProjectReference Include="..\..\src\Fmpostor.Api\Fmpostor.Api.csproj">
      <Private>false</Private>
      <ExcludeAssets>runtime</ExcludeAssets>
    </ProjectReference>
  </ItemGroup>

  <ItemGroup>
    <!-- Only needed for HTTP endpoints (section 9) -->
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
  </ItemGroup>

</Project>
```

- `<Version>` and `<Authors>` show up in the server's load log.
- A `Fmpostor.Api.dll` copied into `plugins` by mistake is ignored; the server always uses its own.

### 3. A minimal plugin

```csharp
using System.Threading.Tasks;
using Fmpostor.Api.Plugins;
using Microsoft.Extensions.Logging;

[FmpostorPlugin("com.example.hello")]
public sealed class HelloPlugin : PluginBase
{
    private readonly ILogger<HelloPlugin> _logger;

    public HelloPlugin(ILogger<HelloPlugin> logger)
    {
        _logger = logger;
    }

    public override ValueTask EnableAsync()
    {
        _logger.LogInformation("HelloPlugin enabled");
        return default;
    }

    public override ValueTask DisableAsync()
    {
        _logger.LogInformation("HelloPlugin disabled");
        return default;
    }
}
```

Rules:

- Each plugin DLL has **exactly one** plugin class: non-abstract, deriving from `PluginBase` (or implementing `IPlugin`), marked `[FmpostorPlugin("unique-id")]`. Reverse-domain IDs are recommended; other plugins use this ID to declare dependencies.
- Each DLL has **at most one** startup class implementing `IPluginStartup` (or `IPluginHttpStartup`), used to register services, read configuration and add HTTP endpoints. It needs a parameterless constructor.
- DLLs that break either rule are skipped with a warning in the log.
- The plugin class is created through dependency injection, so its constructor can ask for server services (section 7) and for services registered in your startup class.
- `EnableAsync` runs when the server starts and `DisableAsync` when it shuts down cleanly. There is no hot reload: restart the server to update a plugin.

### 4. Build, install, load

```bash
dotnet build -c Release
```

Copy the plugin DLL from `bin/Release/net8.0/` (plus the `.pdb` if you want line numbers in stack traces) into the server's `plugins` folder and restart the server.

- `plugins` lives in the server's **working directory**, the one holding `config.json`: on Windows, the exe's folder when you double-click it; on Linux with systemd, the `WorkingDirectory`. Create the folder if it does not exist.
- Third-party libraries your plugin uses (DLLs from NuGet packages) go into a `libraries` folder in the same working directory, not into `plugins`: every DLL in `plugins` is inspected as a plugin.
- Extra folders can be listed in `config.json`:

```json
"PluginLoader": {
  "Paths": [ "/opt/fmpostor-plugins" ],
  "LibraryPaths": [ "/opt/fmpostor-libs" ]
}
```

A successful load looks like this:

```
[INF] Loading plugins.
[INF] Enabling plugin com.example.hello HelloPlugin (1.0.0) by YourName.
[INF] HelloPlugin enabled
[INF] Loaded 1 plugin.
```

### 5. Listening to events

Event handlers are methods marked `[EventListener]` on a class implementing `IEventListener`; the first parameter is the event interface. There are two ways to register them.

**Option 1: a separate listener class registered in the startup class (recommended)**

```csharp
public sealed class HelloStartup : IPluginStartup
{
    public void ConfigureHost(IHostBuilder host) { }

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<IEventListener, ChatListener>();
    }
}

public sealed class ChatListener : IEventListener
{
    [EventListener]
    public async ValueTask OnPlayerChat(IPlayerChatEvent e)
    {
        if (e.Message.Trim() == "/ping")
        {
            e.IsCancelled = true; // other players never see the message
            await e.PlayerControl.SendChatToPlayerAsync("pong", e.PlayerControl);
        }
    }
}
```

**Option 2: handlers on the plugin class, which registers itself when enabled**

> ⚠️ The plugin class is an `IEventListener`, but the server does **not** register it automatically. `[EventListener]` methods on an unregistered plugin class are never called.

```csharp
[FmpostorPlugin("com.example.hello")]
public sealed class HelloPlugin : PluginBase
{
    private readonly IEventManager _eventManager;
    private IDisposable? _registration;

    public HelloPlugin(IEventManager eventManager) => _eventManager = eventManager;

    public override ValueTask EnableAsync()
    {
        _registration = _eventManager.RegisterListener(this);
        return default;
    }

    public override ValueTask DisableAsync()
    {
        _registration?.Dispose();
        return default;
    }

    [EventListener]
    public void OnGameCreated(IGameCreatedEvent e) { /* ... */ }
}
```

Details:

- Handlers must return `void` or `ValueTask`; `Task` or anything else throws at registration. Use `async ValueTask` when you need `await`, never `async void`.
- Parameters after the first are resolved from the dependency-injection container, e.g. `public void OnStart(IGameStartedEvent e, IGameManager games)`.
- A parent interface works as the parameter type: `IGameEvent` receives every game event, `IPlayerEvent` every player event.
- **Priority**: `[EventListener(EventPriority.High)]`. Higher values run first: `Monitor` → `Highest` → `High` → `Normal` (default) → `Low` → `Lowest`.
- **Cancellable events** (implementing `IEventCancelable`): set `e.IsCancelled = true`. Once an earlier handler cancels the event, later handlers are skipped by default; use `[EventListener(IgnoreCancelled = true)]` to receive it anyway.
- Handlers of one event run one after another, and an exception in one stops all the remaining ones (the log says `Invocation of event … threw an exception`). Catch your own exceptions.
- The server's built-in features (panel, word filter, welcome messages, reconnect…) are event listeners too and are ordered together with plugins.

### 6. Event reference

Namespaces: `Fmpostor.Api.Events` (game events), `Fmpostor.Api.Events.Player`, `Fmpostor.Api.Events.Meeting`, `Fmpostor.Api.Events.Client`.

| Event | When | Main properties |
|---|---|---|
| `IClientConnectionEvent` | A client reaches the UDP port; handshake just received | `Connection`, `HandshakeData` |
| `IClientConnectedEvent` | Handshake completed | `Connection`, `Client` |
| `IGameCreationEvent` | Someone asks to create a room, before it exists (cancellable) | `Client`, `GameCode` (settable: pick the code) |
| `IGameCreatedEvent` | Room created | `Game`, `Host` |
| `IGamePlayerJoiningEvent` | A player is joining | `Player`, `JoinResult` (settable: refuse the join) |
| `IGamePlayerJoinedEvent` | A player joined | `Player` |
| `IGamePlayerLeftEvent` | A player left | `Player`, `IsBan` |
| `IGameHostChangedEvent` | The host changed | `PreviousHost`, `NewHost` |
| `IGameOptionsChangedEvent` | Room settings changed | `ChangedBy` |
| `IGameAlterEvent` | Room switched public / private | `IsPublic` |
| `IGameStartingEvent` | The host pressed start | |
| `IGameStartedEvent` | The game started, roles assigned | |
| `IGameEndedEvent` | The round ended | `GameOverReason` |
| `IGameDestroyedEvent` | Room destroyed | |
| `IGamePlayerReportEvent` | A player used the in-game report menu | `Reporter`, `Reported`, `Reason`, `Outcome` (settable) |
| `IPlayerSpawnedEvent` | A player's character spawned (after joining) | |
| `IPlayerDestroyedEvent` | A player's character was destroyed | |
| `IPlayerChatEvent` | A player sent a chat message (cancellable) | `Message`, `SendToAllPlayers` (settable) |
| `IPlayerSetStartCounterEvent` | The lobby start countdown changed | `SecondsLeft` |
| `IPlayerMovementEvent` | A player moved (very frequent, keep it fast) | |
| `IPlayerEnterVentEvent` / `IPlayerExitVentEvent` / `IPlayerVentEvent` | Entered / left / moved between vents | `Vent` / `NewVent` |
| `IPlayerCheckMurderEvent` | The server checks a kill attempt (cancellable) | `Victim`, `Result` (settable) |
| `IPlayerMurderEvent` | A kill happened | `Victim`, `Result` |
| `IPlayerCompletedTaskEvent` | A task was completed | `Task` |
| `IPlayerStartMeetingEvent` | Emergency button or body report | `Body` (null for the button) |
| `IPlayerVotedEvent` | A vote was cast | `VotedFor`, `VoteType` |
| `IPlayerExileEvent` | A player was voted out | |
| `IMeetingStartedEvent` | A meeting started | `MeetingHud` |
| `IMeetingEndedEvent` | A meeting ended | `Exiled`, `IsTie` |

Every player event has `Game`, `ClientPlayer` and `PlayerControl`; every game event has `Game`.

### 7. Common API

These services can be requested in the constructor of the plugin class, a listener class, or any service registered by your startup class:

| Service | Use |
|---|---|
| `IGameManager` | `Games` all rooms, `Find(code)`, `CreateAsync(...)` to create a room from a plugin, `RemoveAsync(code)` |
| `IClientManager` | `Clients` every connected client (including those not in a room yet) |
| `IEventManager` | `RegisterListener(...)`, `CallAsync(...)` |
| `ICustomMessageManager<ICustomRpc>` / `ICustomMessageManager<ICustomRootMessage>` | Register custom RPCs / root messages (section 10) |
| `ILogger<T>` | Logging, into the server's log |
| `IOptions<T>` | Configuration (section 8) |
| `IHttpClientFactory` | Outgoing HTTP requests |

Common objects:

- `IGame`: `Code`, `Players`, `Host`, `GameState`, `Options` (room settings), `IsPublic`, `DisplayName`, `IsHostAuthoritive` (the host uses +25 host authority), `ModGuid` (mod GUID registered when a mod hosted the room), `Items` (store your own data); methods `SetPrivacyAsync`, `SyncSettingsAsync`, `BanIp`, `GetClientPlayer(clientId)`, `SendToAllAsync`, `StartRpc` / `FinishRpcAsync`.
- `IClientPlayer` (a player in a room): `Client`, `Game`, `Character` (their `IInnerPlayerControl`, may be null right after joining), `IsHost`; methods `KickAsync`, `BanAsync`.
- `IClient` (a connection): `Name`, `FriendCode`, `Puid`, `GameVersion`, `Language`, `Connection` (`EndPoint` IP and port, `AveragePing`), `Items`; method `DisconnectAsync(DisconnectReason.Custom, "message")`.
- `IInnerPlayerControl` (the in-game character): `PlayerId`, `PlayerInfo` (`PlayerName`, `RoleType`, `IsImpostor`, `IsDead`, `Tasks`, `CurrentOutfit`); methods `SetNameAsync`, `SetColorAsync`, `SetHatAsync` and other cosmetics, `SendChatAsync` (speak to everyone as this player), `SendChatToPlayerAsync(text, target)` (only `target` sees it), `MurderPlayerAsync`, `ExileAsync` and more.

Example: whisper a welcome after joining and prefix the host's name:

```csharp
[EventListener]
public async ValueTask OnPlayerSpawned(IPlayerSpawnedEvent e)
{
    await e.PlayerControl.SendChatToPlayerAsync("Welcome! Try /ping", e.PlayerControl);

    if (e.ClientPlayer.IsHost && e.PlayerControl.PlayerInfo is { } info && !info.PlayerName.StartsWith("[Host]"))
    {
        await e.PlayerControl.SetNameAsync("[Host]" + info.PlayerName);
    }
}
```

### 8. Configuration

A plugin can add its own section to the server's `config.json`:

```json
"HelloPlugin": {
  "Greeting": "Welcome to this server!",
  "PingCommand": "/ping"
}
```

Bind it in the startup class's `ConfigureHost`, then inject `IOptions<HelloConfig>` anywhere:

```csharp
public sealed class HelloConfig
{
    public string Greeting { get; set; } = "Welcome!";
    public string PingCommand { get; set; } = "/ping";
}

public void ConfigureHost(IHostBuilder host)
{
    host.ConfigureServices((context, services) =>
        services.Configure<HelloConfig>(context.Configuration.GetSection("HelloPlugin")));
}
```

Do not reuse a section name the server already has (`Server`, `HttpServer`, `AntiCheat`, `Compatibility`, `Timeout`, `Debug`, `WebAdmin`, `Reconnect`, `PluginLoader`). Restart the server after changing the configuration.

### 9. HTTP endpoints

Make the startup class implement `IPluginHttpStartup` and map your paths in `ConfigureWebApplication`. Endpoints share the HTTP port with the game and the panel (22023 by default) and need `HttpServer.Enabled` set to `true` in `config.json` (the default).

```csharp
public void ConfigureWebApplication(IApplicationBuilder app)
{
    // GET http://server:22023/hello-plugin/status
    app.Map("/hello-plugin/status", branch => branch.Run(async context =>
    {
        var games = context.RequestServices.GetRequiredService<IGameManager>().Games.ToList();
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(JsonSerializer.Serialize(new
        {
            rooms = games.Count,
            players = games.Sum(g => g.PlayerCount),
        }));
    }));
}
```

- Prefix paths with your plugin's name; leave `/api`, `/webadmin` (the panel API prefix, configurable as `WebAdmin.PathPrefix`) and the root `/` to the server.
- Plugin endpoints have **no authentication** and are open to everyone. Add your own key check to anything that changes data.

### 10. Custom messages and RPCs

Modded clients and the server can exchange their own messages:

- `ICustomRpc`: a custom RPC sent to a network object in a room. Implement `Id` and `HandleRpcAsync(...)` (return `true` to forward it to the other players as usual, `false` to consume it on the server), then inject `ICustomMessageManager<ICustomRpc>` and call `Register(...)`.
- `ICustomRootMessage`: a top-level custom message (the same level as host / join). Implement `Id` and `HandleMessageAsync(client, reader, messageType)` and register it with `ICustomMessageManager<ICustomRootMessage>`.

Notes:

- RPC id **128** is taken by disconnect & reconnect (NebulaResume); do not use it.
- Top-level ids 0–26 are Among Us's own messages; do not use them.
- Dispose the `IDisposable` returned by `Register(...)` in `DisableAsync`.

### 11. Dependencies between plugins

```csharp
[FmpostorPlugin("com.example.addon")]
[FmpostorDependency("com.example.hello", DependencyType.HardDependency)]
public sealed class AddonPlugin : PluginBase { }
```

| Type | Meaning |
|---|---|
| `HardDependency` | The other plugin is required: without it this plugin is not loaded; with it, it loads first |
| `SoftDependency` | If the other plugin is present it loads first; this plugin loads either way |
| `LoadBefore` | This plugin loads before the other one |

### 12. Things to keep in mind

- **Never block**: handlers run inside the server's network processing. No `Thread.Sleep`, no synchronous waits on network calls (`.Result` / `.Wait()`). Use `async ValueTask` for slow work, or hand it to a background task.
- **Hot events**: `IPlayerMovementEvent` fires many times per second; keep its handler tiny.
- **Missing characters**: `IClientPlayer.Character` and `IInnerPlayerControl.PlayerInfo` are null right after a player joins, before their character spawns. Check before use.
- **Host-only mod rooms**: when `IGame.IsHostAuthoritive` is `true`, the host's mod controls most of the game logic and may override server-side renames, kills and the like.
- **Reconnect**: with disconnect & reconnect enabled, a dropped player's slot is kept for a while and `IClientPlayer.IsAwaitingReconnect` is `true`; do not treat that as the player having left.
- **Debugging**: run the Debug server from source (`dotnet run --project src/Fmpostor.Server`), list your plugin's `bin/Debug/net8.0` folder under `PluginLoader.Paths` in `config.json`, then rebuild the plugin and restart the server after each change.
- `src/Fmpostor.Plugins.Example` in the repository is another example covering many event listeners.

### 13. Porting Impostor plugins

Fmpostor is based on [Impostor](https://github.com/Impostor/Impostor) and the plugin API is largely the same, but namespaces and attribute names differ, so existing Impostor plugin DLLs cannot be loaded as they are. Change the source and rebuild:

| Impostor | Fmpostor |
|---|---|
| `Impostor.Api.*` namespaces | `Fmpostor.Api.*` |
| `[ImpostorPlugin(...)]` | `[FmpostorPlugin(...)]` |
| `[ImpostorDependency(...)]` | `[FmpostorDependency(...)]` |
| NuGet package `Impostor.Api` | Reference `src/Fmpostor.Api` from this repository |

The `Impostor.Hazel` namespace (message reading and writing) is unchanged.
