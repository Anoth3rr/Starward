# AGENTS.md

## 项目概述
Starward 是面向 HoYoverse（米哈游）全系列 PC 游戏的开源第三方启动器（Windows 桌面端），集成游戏安装/更新、多账号切换、游戏时长统计、抽卡记录管理、游戏战绩/实时便笺、HDR 截图与手柄控制等功能。当前仓库为**个人 Fork / 二次开发**分支（基于上游 `0.19.6`），注重本地开发体验与灵活的功能迭代。

## 技术栈
- **语言与运行时**：.NET 11（`global.json` 锁定 SDK `11.0.101`，`LangVersion=preview`，`Nullable=enable`）；C++20（`PlatformToolset=v145`，仅 `Starward.Launcher`）。
- **UI 与客户端框架**：WinUI 3（`Microsoft.WindowsAppSDK 1.8.260921001`，非打包自包含 `WindowsPackageType=None`）、`CommunityToolkit.Mvvm 8.4.2`、`CommunityToolkit.WinUI.*`、`ComputeSharp.D2D1.WinUI`、`Starward.Win2D`、`H.NotifyIcon.WinUI`；安装器 `Starward.Setup` 采用 NativeAOT + `Aprillz.MewUI`。
- **数据、通信与缓存**：SQLite（`Microsoft.Data.Sqlite` + `Dapper`）、`ZiggyCreatures.FusionCache`（底层 `SqliteCache`）、gRPC over Windows Named Pipes（`Grpc.AspNetCore` + `Google.Protobuf`）、`Serilog`。
- **解决方案与构建**：`Starward.slnx`、`dotnet` CLI、MSBuild（C++ Launcher）、`build.ps1`、`publish.cs`（.NET 文件式发布脚本）、GitHub Actions（`.github/workflows/`）。

## 常用命令
```powershell
# 编译核心类库（无 WinUI/XAML 依赖，改动 Core/GameInstall/Language 时可优先快速验证）
dotnet build src/Starward.Core/Starward.Core.csproj
dotnet build src/Starward.GameInstall/Starward.GameInstall.csproj

# 编译主程序（WinUI 3 必须指定具体平台，推荐 x64）
dotnet build src/Starward/Starward.csproj -c Debug -p:Platform=x64

# 发布主程序（与 CI 一致，x64 / arm64）
dotnet publish src/Starward -c Release -r win-x64 -o build/Starward/app-dev -p:Platform=x64 -p:Version=0.0.1-dev

# 编译 C++ 外壳启动器（需在 Developer PowerShell 或 MSBuild 已加入 PATH 的环境下执行）
msbuild src/Starward.Launcher/Starward.Launcher.vcxproj -property:Configuration=Release;Platform=x64

# 一键打包主程序 + Launcher（本地完整发布验证）
.\build.ps1 -Architecture x64 -Version 1.0.0 -Output build/Starward

# 发布脚本子命令（仅在明确处理发布流程时使用：res / compile / pack / manifest / merge）
dotnet run publish.cs -- compile --version 0.0.1-dev --arch x64
```

## 目录与架构边界

### 目录与职责
- `src/Starward/`：WinUI 3 主程序（`net11.0-windows10.0.26100.0`，`OutputType=WinExe`）。
  - `Program.cs` / `App.xaml.cs`：自定义入口（`DISABLE_XAML_GENERATED_MAIN`）、单实例激活与命令行模式分发。
  - `AppConfig.*.cs`：环境初始化、注册表/便携配置读写、DI 容器与 Serilog 配置、设置项定义。
  - `Features/`：按业务垂直拆分的 23 个功能模块（`GameLauncher/`、`GameInstall/`、`Gacha/`、`GameRecord/`、`Screenshot/`、`PlayTime/`、`Passport/`、`GameAccount/`、`RPC/`、`Database/`、`ViewHost/`、`Setting/` 等）及基类 `PageBase.cs`、`WindowBase.cs`、`ContentDialogBase.cs`、`GameFeatureConfig.cs`。
  - `Controls/`、`Converters/`、`Helpers/`：跨模块通用 WinUI 控件、值转换器与系统辅助工具。
- `src/Starward.Core/`：纯 .NET 11 核心类库（跨平台无 UI 依赖），封装 HoYoPlay、Hyperion/HoYoLAB、Gacha、Passport、DeviceFp、SelfQuery 等 API 客户端、数据模型与 `GameBiz`。
- `src/Starward.GameInstall/`：游戏下载、分块/整包安装、预下载、热更新（`HotUpdate/`）、硬链接与校验管线（`Step/`、`Service/`、`*.proto`、`GameFileDatabase.cs`）。
- `src/Starward.Language/`：主程序多语言资源（`Lang.resx` 及各区域 `.resx`）与支持语言清单 `Localization.cs`。
- `src/Starward.Launcher/`：轻量级 C++20 外壳 `Starward.exe`，读取 `version.ini` 启动 `app-<version>/Starward.exe` 并清理旧版本目录。
- `src/Starward.Setup/` & `src/Starward.Setup.Core/`：NativeAOT 安装/更新/卸载程序及发布清单、下载元数据核心库。
- `docs/`：多语言 README、隐私声明、URL 协议（`docs/UrlProtocol.md`）与本地化指南（`docs/Localization.md`）。

### 架构规则
- **项目依赖方向**：
  - `Starward` → `Starward.Core`、`Starward.GameInstall`、`Starward.Language`、`Starward.Setup.Core`。
  - `Starward.GameInstall` → `Starward.Core`、`Starward.Setup.Core`。
  - `Starward.Setup` → `Starward.Setup.Core`；`Starward.Launcher` 为独立 C++ 工程，不依赖 .NET 项目。
  - 严禁反向引用；`Starward.Core` 与 `Starward.Setup.Core` 不得引入 WinUI / Windows UI 依赖。
- **模块通信与依赖注入**：服务统一注册于 `src/Starward/AppConfig.ServiceProvider.cs`，UI 层通过 `AppConfig.GetService<T>()` / `AppConfig.GetLogger<T>()` 获取实例；跨视图事件统一使用 `WeakReferenceMessenger.Default` 发送消息类（如 `MainViewNavigateMessage`）。
- **权限隔离**：需要管理员权限的游戏安装/卸载操作运行在独立提权进程（`Starward.exe rpc ...`），由主进程通过 gRPC Named Pipes 调用，不要求主 UI 进程常驻管理员权限。

## 代码规范与复用规则
- **工具兜底**：诊断级别以根目录 `.editorconfig` 为准（已关闭 `CS8618`、`MVVMTK0049`、`CS9264` 告警），启用 `<Nullable>enable</Nullable>` 与 C# `preview` 语法（如 `field` 关键字）。
- **UI 与 MVVM 组织**：
  - 业务页面继承 `PageBase`（自动处理 `CurrentGameId`/`CurrentGameBiz` 与 `UnloadCancellationToken`），窗口继承 `WindowBase`，弹窗继承 `ContentDialogBase`。
  - 视图类使用 `[INotifyPropertyChanged]` 与 `CommunityToolkit.Mvvm` 源生成器（`[ObservableProperty]`、`[RelayCommand]`），优先 `x:Bind`。
  - 新页面按业务域放入 `src/Starward/Features/<Feature>/`，并在 `GameFeatureConfig.cs` 声明适用游戏。
- **复用与放置边界**：
  - 协议/API 模型与 `JsonSerializerContext` 放 `src/Starward.Core/`；通用 WinUI 控件、转换器、Win32/文件/剪贴板工具分别放 `src/Starward/Controls/`、`Converters/`、`Helpers/`。
  - 新增通用逻辑前先检索 `Helpers/` 与 `Starward.Core/`，避免重复实现；全局可复用工具出现 ≥ 2 次时抽取沉淀。

## 接口、数据与错误处理
- **外部 API 约定**：米哈游系接口统一经 `miHoYoApiWrapper<T>`（`retcode` / `message` / `data`）反序列化，非 0 返回码抛出 `miHoYoApiException`；`Starward.Core` 中新模型尽量配合源生成 `JsonSerializerContext`。
- **本地 gRPC 通信**：契约定义位于 `src/Starward.GameInstall/GameInstall.proto`、`Sophon.proto`、`HotUpdate/Dispatch.proto`；由 `RpcRunner.cs` 托管 Kestrel Named Pipe（HTTP/2）并校验进程级随机 `Authorization` 头，客户端在 `RpcService.cs` 中显式设置 `UseProxy = false` 以绕过系统代理。
- **数据库与持久化**：
  - 主数据库 `StarwardDatabase.db` 由 `src/Starward/Features/Database/DatabaseService.cs` 管理（WAL 模式、`busy_timeout = 5000`），通过 `DatabaseSqls` 列表按 `PRAGMA USER_VERSION` 顺序递增迁移（当前为 `Sql_v24`）。
  - 游戏文件索引库 `GameFile.db` 由 `src/Starward.GameInstall/GameFileDatabase.cs` 管理，采用相同版本迁移机制。
  - 应用配置项集中定义于 `src/Starward/AppConfig.Setting.cs`（存入 `Setting` 表并带内存缓存）；废弃设置项须保留并标注 `[Obsolete("Obsolete Setting", true)]` 而非直接删除键语义。
- **错误处理与日志脱敏**：
  - 使用 `ILogger<T>`（Serilog 输出至 `<CacheFolder>/log/Starward_yyMMdd.log`）；用户可见错误使用 `InAppToast.MainWindow` 提示，禁止静默吞掉影响业务状态的异常。
  - 全局崩溃捕获位于 `Program.cs` 与 `App.xaml.cs`。**严禁**在日志或报错提示中输出 `Cookie`、`Stoken`、账号二进制 `Value`、抽卡鉴权 URL 完整凭证或 RPC `Authorization`。

## 测试与验证要求
- **当前现状**：解决方案 `Starward.slnx` **未包含自动化单元测试项目**，质量门禁以编译构建与本地手工验证为主。
- **必跑验证命令**：
  - 修改 C# 业务代码后，**必须**至少运行受影响项目的 `dotnet build`（涉及主程序时执行 `dotnet build src/Starward/Starward.csproj -c Debug -p:Platform=x64`）并确保 0 Error。
  - 修改 `src/Starward.Launcher/` 时，必须额外运行 `msbuild src/Starward.Launcher/Starward.Launcher.vcxproj -property:Configuration=Release;Platform=x64`。
  - 修改 `build.ps1`、`publish.cs` 或打包逻辑时，必须验证 `.\build.ps1 -Architecture x64 -Version 0.0.1-dev`（或对应 `publish.cs` 子命令）。
- **交付说明**：如实报告已执行的编译命令与结果，并列出需人工在本地启动 App 验证的 UI/运行时场景（如涉及真实数据库、提权 RPC 或游戏启动链路）。

## 环境配置与依赖管理
- **本地开发前提**：Windows 10 1809+（17763），已安装 `.NET 11 SDK`（见 `global.json`）、Visual Studio（含 .NET Desktop、C++ Desktop `v145`、Windows App SDK 工作负载）及 WebView2 Runtime。
- **运行环境隔离**：
  - `Debug` 构建读写注册表 `HKCU\Software\Starward.Debug`，且退出时跳过 `DatabaseService.AutoBackupToAppDataLocal()`；`Release` 读写 `HKCU\Software\Starward`。
  - 便携模式（上级目录存在 `Starward.exe` 或 `version.ini`）优先读取同级 `config.ini`；WebView2 数据目录固定重定向至 `<CacheFolder>/webview`。
- **NuGet 依赖策略**：
  - 允许 AI 引入**轻量、维护活跃**的官方或社区 NuGet 包，但必须在交付汇报中明确说明新增包名、版本、引入原因及替代评估。
  - 优先复用仓库已有生态（`CommunityToolkit.*`、`Dapper`、`Vanara.PInvoke.*`、`FusionCache`、`Polly`）；向 `Starward.Setup` 添加依赖时必须确保兼容 `PublishAot=true`。

## 禁止事项与安全边界
- **需人工确认的高风险范围（未经明确确认不得直接改动）**：
  1. **SQLite Schema 变更**：严禁修改 `DatabaseService.cs` 中已发布的 `Sql_v1`~`Sql_v24` 或 `GameFileDatabase.cs` 历史迁移；新增版本迁移前须先确认表结构与回滚/备份影响。
  2. **发布流水线与安装器**：`publish.cs`、`build.ps1`、`.github/workflows/*`、`src/Starward.Setup/`、`src/Starward.Launcher/`。
  3. **提权 RPC 与账号凭据**：`src/Starward/Features/RPC/`、`src/Starward/Features/Passport/`、`src/Starward/Features/GameAccount/`。
  4. **Crowdin 管理的非源语言翻译文件**：`**/*.*.resx`（见 `crowdin.yml`）；默认只修改源语言 `.resx`，除非明确要求手工同步多语言。
- **安全与仓库红线**：
  - 严禁向仓库提交任何密钥、OSS/SignPath Token、真实用户 Cookie/Stoken 或个人 `StarwardDatabase.db`。
  - 严禁在未获指示时创建/推送 Git Tag（会触发 `.github/workflows/publish_preview*.yml` 发布流水线）或执行强推。
  - 避免向仓库提交大量大体积二进制图片素材（遵循 `docs/Localization.md` 约定）。

## 常见任务指南

### 新增一个游戏功能页面
1. 在 `src/Starward/Features/<Feature>/` 创建页面（继承 `PageBase`）及配套 Service。
2. 在 `src/Starward/AppConfig.ServiceProvider.cs` 注册 Service，并在 `src/Starward/Features/GameFeatureConfig.cs` 将页面名加入对应游戏的 `SupportedPages`。
3. 在 `src/Starward/Features/ViewHost/MainView.xaml` 与 `MainView.xaml.cs` 接入导航项与跳转映射。
4. 在 `src/Starward.Language/Lang.resx` 添加英文源文案键，最后运行 `dotnet build src/Starward/Starward.csproj -c Debug -p:Platform=x64` 验证。

### 新增一个应用配置项
1. 在 `src/Starward/AppConfig.Setting.cs` 的 `#region Static Setting`（全局）或 `#region Dynamic Setting`（按 `GameId`/`GameBiz`/`ServerRegion` 区分）添加属性或 `Get*/Set*` 方法。
2. 在 `src/Starward/Features/Setting/` 对应设置分组控件中绑定读写逻辑，如需通知其他模块同步发送 `WeakReferenceMessenger` 消息。

### 新增或修改本地化文本
1. 仅编辑对应项目的默认源资源文件：`src/Starward.Language/Lang.resx`、`src/Starward.Core/Localization/CoreLang.resx` 或 `src/Starward.Setup/Locale/Lang.resx`，并确保生成的 `*.Designer.cs` 同步更新。
2. 非源语言 `*.*.resx` 由 Crowdin 维护，需人工确认后再手动修改；新增语言须同步更新 `src/Starward.Language/Localization.cs`。

## 提交、协作与文档规范
- **Commit 风格**：个人二次开发推荐使用清晰的 Conventional Commits（如 `feat(gacha): ...`、`fix(setting): ...`、`chore: ...`），单次提交聚焦单一改动，不混杂无关格式化。
- **同步文档**：变更 URL 协议、启动参数、构建流程或目录边界时，同步更新 `docs/UrlProtocol.md`、`README.md` 或本文件。

## Agent 工作约定
- **先方案后编码**：涉及跨项目改动、新增功能模块或命中上述高风险范围时，先输出简明实现方案与影响文件列表，确认后再动手。
- **严格限定范围**：只改与当前任务直接相关的代码，不顺手重构相邻旧代码或调整无关 XAML/格式。
- **改后必验证**：按「测试与验证要求」执行对应编译命令，如实汇报通过情况与需人工实测的交互路径。
- **不确定先询问**：遇到多游戏区服差异（如 `bh3_global` 多子服、`hk4e_bilibili` 渠道服）、兼容性取舍或需求歧义时先询问，不自行猜测。

## 已知问题与注意事项
- **自定义程序入口**：`Starward.csproj` 定义了 `DISABLE_XAML_GENERATED_MAIN`，由 `src/Starward/Program.cs` 接管启动；新增命令行参数或协议唤起须在 `HandleStartupAsync` 中处理并注意与单实例重定向（`App.xaml.cs`）的交互。
- **AOT 裁剪限制**：`src/Starward.Setup/Starward.Setup.csproj` 启用 `PublishAot=true` 且 Release 关闭 `StackTraceSupport` 与 `IlcScanReflection`，新增序列化模型必须注册到 `ReleaseJsonContext.cs`，禁止依赖运行时反射。
- **MSBuild 路径硬编码**：`build.ps1` 与 `publish.cs` 将 `C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\` 追加到 `PATH`；若本机 VS 版本或安装路径不同，运行前需使用对应 Developer PowerShell 或调整本地 `PATH`。
- **开发期数据风险**：使用开发构建直连个人真实 `UserDataFolder` 可能修改或损坏 `StarwardDatabase.db`，调试前应先备份数据库或使用独立测试目录。

## 规则维护
- **同步更新**：当解决方案结构、SDK 版本、常用命令、高风险边界或个人协作习惯变化时，在同一次变更中同步更新本文件。
- **篇幅控制**：保持在 300 行以内；若某个大型子模块（如 `Starward.GameInstall`）演化出复杂独立规范，可在对应子目录拆分局部 `AGENTS.md`。
- **冲突优先级**：**用户当次显式指令 > 就近子目录 `AGENTS.md` > 根目录 `AGENTS.md`**。
