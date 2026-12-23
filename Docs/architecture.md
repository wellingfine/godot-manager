# 架构

## 技术栈

| 层次 | 选型 |
| --- | --- |
| 运行时 | .NET 10（`net10.0`），C#，`Nullable=enable` |
| UI | Avalonia 12.1.6，Fluent 主题 + Inter 字体，XAML 编译绑定 |
| MVVM | `CommunityToolkit.Mvvm` 8.4.2（`ObservableObject`、`[ObservableProperty]`、`[RelayCommand]` 源生成） |
| 网络 | `HttpClient`（官网归档页 HTML、官方下载直链） |
| 持久化 | `System.Text.Json` → `state.json` |
| 压缩包 | `System.IO.Compression.ZipFile` |
| 调试 | `AvaloniaUI.DiagnosticsSupport` 2.2.3（仅 Debug，`F12` 开发者工具） |

## 分层

```mermaid
flowchart TD
    View["Views: .axaml + code-behind"] --> VM["MainWindowViewModel"]
    VM --> Services["Services"]
    Services --> Models["Models"]
    VM --> Models
    Services --> External[("官网 HTML / 下载 CDN / 本地磁盘")]
```

- **View**：`MainWindow.axaml`、`SettingsWindow.axaml`、`ConfirmWindow.axaml` 及其 code-behind。只负责布局、绑定和平台交互；设置窗口与主窗口共用同一个 ViewModel 实例。
- **ViewModel**：唯一一个 `MainWindowViewModel`，持有全部界面状态与命令，不直接引用 Avalonia 平台类型。
- **Services**：无 UI 依赖的纯逻辑（解析、下载、解压扫描、清理、配置读写）。
- **Models**：纯数据对象，其中 `AppState` 同时是持久化契约。

窗口相关的能力通过**委托注入**进入 ViewModel：`MainWindow.axaml.cs` 构造 VM 时传入文件夹选择器 `Func<string?, Task<IReadOnlyList<string>>>`（可多选，返回本地路径列表；单目录场景取第一项）和 `Func<string, string, Task<bool>>`（确认框），因此 VM 不需要持有 `Window` / `IStorageProvider`。

## 目录结构

```text
GodotManager/
├─ Program.cs                 入口、单实例守护、AppBuilder 配置
├─ App.axaml(.cs)             应用资源（FluentTheme、Godot 蓝主配色、全局样式）、生命周期
├─ MainWindow.axaml(.cs)      主界面、平台交互、双击启动、设置按钮
├─ SettingsWindow.axaml(.cs)  设置弹窗（语言 / 安装目录 / 安装包策略 / 托盘图标）
├─ AboutWindow.axaml(.cs)     关于窗口（版本 / 作者 / 仓库地址）
├─ ConfirmWindow.axaml(.cs)   卸载确认对话框
├─ GodotManager.csproj        目标框架与 NuGet 依赖
├─ app.manifest               Windows 应用清单
├─ Models/
│  ├─ GodotRelease.cs         在线发布版本
│  ├─ InstalledVersion.cs     已安装版本记录
│  ├─ MajorGroup.cs           主版本分段（全部 / 4.x / 3.x ...）
│  ├─ ReleaseCache.cs         版本列表缓存 DTO
│  ├─ ToolInfo.cs             工具链检测结果行
│  ├─ ModuleProject.cs        自定义 C++ 模块目录
│  ├─ GodotProject.cs         Godot 项目目录（双击打开）
│  └─ AppState.cs             持久化配置结构
├─ Services/
│  ├─ ToolchainService.cs     检测 Python / SCons / C++ 编译器（git 仅展示）
│  ├─ SourceService.cs        手动源码目录校验 + tag 解析 + 版本命名
│  ├─ ModuleService.cs        模块目录校验 + 编译前后链接 / 清理 modules 目录
│  ├─ ProcessRunner.cs        外部进程 / 日志流 / 取消（杀进程树）
│  ├─ ProjectService.cs       项目目录校验 + 用绑定版本打开项目 + 聚焦已有窗口 + 扫描已打开编辑器
│  ├─ ProcessCommandLineService.cs 跨平台读取进程命令行（识别外部启动的 Godot 实例）
│  ├─ ProjectVersionService.cs 从 project.godot / csproj 识别引擎版本并匹配已安装版本
│  ├─ BuildService.cs         SCons editor 编译 + 产物定位
│  ├─ GodotArchiveService.cs  归档页抓取解析 + GodotVersionComparer
│  ├─ DownloadService.cs      下载直链构造 + 流式下载进度
│  ├─ InstallService.cs       解压、扫描、安装包清理
│  ├─ ReleaseCacheService.cs  releases-cache.json 读写与容错
│  ├─ LocalizationService.cs  中英文本字典、属性通知、模板格式化
│  ├─ ShellService.cs         跨平台打开链接 / 目录（资源管理器 / Finder / xdg-open）
│  ├─ AppInfo.cs              作者、仓库地址、版本号
│  └─ AppStateService.cs      state.json 读写与容错
└─ ViewModels/
   ├─ MainWindowViewModel.cs       版本列表 / 下载 / 安装 / 启动的主状态机
   ├─ MainWindowViewModel.Build.cs 源码编译面板的分部状态机（同一个 VM）
   └─ MainWindowViewModel.Projects.cs 项目管理面板的分部状态机（同一个 VM）
```

注意：`GodotVersionComparer`（语义化版本比较、主版本提取）定义在 `Services/GodotArchiveService.cs` 文件内，与 `GodotArchiveService` 同属 `GodotManager.Services` 命名空间，没有独立文件。

## 模块职责

| 模块 | 职责 |
| --- | --- |
| `GodotArchiveService` | `FetchAsync()` 抓取归档页，`Parse()` 用正则提取版本号 / 类型 / 日期 / 下载页；去重后按版本号降序、日期降序排序 |
| `GodotVersionComparer` | 逐段数值比较版本（`4.10 > 4.9 > 4.7.2 > 4.7`），`GetMajor()` 供主版本分段筛选 |
| `DownloadLinkService` | 抓版本下载页 HTML，按目标平台分组和 Standard / .NET 按钮取真实 `href`；`Parse()` 可单独验证解析结果 |
| `DownloadService` | `DownloadAsync()` 流式写文件、节流上报进度、支持取消 |
| `InstallService` | `GetTempZipPath()` 定位 `<安装目录>\downloads`；`Install()` 解压并定位主 exe；`Scan()` 扫描已有版本；`CleanupExpiredDownloads()` 清理过期安装包 |
| `AppStateService` | 读写 `%LOCALAPPDATA%\GodotManager\state.json`，配置损坏或目录不可用时回退默认值 |
| `ReleaseCacheService` | 读写 `releases-cache.json`，在 `GodotRelease` 与缓存 DTO 之间转换；读损坏或写失败都静默降级 |
| `LocalizationService` | 单例，持有 `Zh` / `En` 文本字典；`SetLanguage()` 通知所有字符串属性刷新，`F(key, args)` 格式化带参数文案 |
| `ShellService` | 跨平台打开链接与目录：Windows `UseShellExecute` / `explorer.exe`、macOS `open`、Linux `xdg-open`；`CreateOpenCommand()` 可单独验证各平台命令 |
| `MainWindowViewModel` | 加载 / 缓存 / 刷新节流 / 筛选 / 排序 / 主版本分段 / 下载 / 安装 / 启动 / 卸载 / 换目录 / 设置项的全部状态机 |
| `SettingsWindow` | 复用主 VM 作为 DataContext，配置语言 / 安装位置 / 安装包策略 / 托盘图标显示，改动即时生效；底部可打开关于窗口 |
| `AppInfo` / `AboutWindow` | 集中保存作者、仓库地址与版本号；关于窗口复用主 VM 的本地化，仓库链接走 `ShellService` |
| `MainWindow.axaml.cs` | `StorageProvider` 文件夹多选（`AllowMultiple=true`）、`ConfirmWindow` 对话框、双击启动、打开设置窗口 |

ViewModel 命令（`[RelayCommand]` 生成）：`LoadReleasesCommand`（启动，缓存优先）、`RefreshReleasesCommand`（刷新图标，联网 + 30 秒节流）、`DownloadCommand`（接收列表项 `GodotRelease`，下载指定版本）、`CancelDownloadCommand`、`OpenNewsCommand`（打开该版本在归档页的 News 公告，缺少公告时回退到版本详情页）、`LaunchCommand`、`OpenFolderCommand`、`UninstallCommand`、`BrowseInstallDirectoryCommand`、`AddProjectCommand`（多选添加项目目录）、`RemoveProjectCommand`、`OpenProjectCommand`、`OpenProjectWithSelectedVersionCommand`（用右侧选中版本改绑并打开项目）。

## 数据流

1. **启动**：`Program.Main` 先用命名 Mutex 判重，非首个实例通过命名管道让已有窗口恢复并置前后退出（已有实例保持运行，Windows 下还会移交前台权限）；首个实例 → `App` → `MainWindow` 构造 VM（并在 UI 线程启动激活请求监听）→ VM 构造时读取 `state.json`、清理过期安装包、扫描安装目录并写入记录 → `LoadReleasesAsync()` 先读 `releases-cache.json`，缓存有效（默认 2 天内）则直接加载，否则联网拉取。
2. **在线列表 / 刷新**：联网时 `FetchAsync()` 拿 HTML → `Parse()` 得到 `GodotRelease` 列表 → **成功后写入缓存** → `SetReleases()` 重建主版本分段并筛选 → `FilteredReleases` 绑定 ListBox。点刷新图标会强制联网；若距上次「刷新触发的联网」不足 30 秒，则不发请求，直接从本地缓存重新解析。联网失败时回退到本地缓存（忽略过期），保证列表可用。
3. **下载安装**：先定平台与是否解压——主按钮传 `PlatformService.Current` 且 `extract=true`，下拉项传所点平台且 `extract=false` → `DownloadLinkService.GetDownloadUrlAsync()` 抓版本页按钮 href → `DownloadAsync()` 写入 `<安装目录>\downloads\*.zip`。`extract=true` 时：重复判断按「版本 + 类型 + 平台」比对（旧记录的 `Platform` 为空时从安装路径推断：`Godot_mono.app` → macOS、含 `linux` → Linux、其余 → Windows，避免本机 Windows 版挡住同版本 macOS 包），通过后才 `Install()` 按目标平台生成版本目录名（如 `Godot_v4.4.1-stable_mono_win64`）、解压并定位主程序，记录里写入 `Platform` 与带平台后缀的 `Id`（同一版本可装多个平台）→ 追加 `InstalledVersion` 并保存 → 按设置窗口里的安装包策略决定是否删除 zip（默认保留 30 天；取消或失败始终删除残缺文件）。`extract=false` 时：跳过重复判断，zip 始终保留，状态栏显示 `StatusDownloadedOnly` 提示保存位置，不解压、不写已安装记录。
4. **扫描已有版本**：遍历安装目录的一级子目录（跳过 `downloads`），用 `GodotNameRegex` 从目录名 / 可执行文件名的平台后缀反推目标系统，按该平台规则找主程序；目录名不规范时依次尝试三种平台。根目录直接放的可执行文件也识别。按路径去重，UI 只显示位于当前安装目录下的记录，并显示平台标签。
5. **启动 / 卸载**：先校验记录的 `Platform` 是否等于 `PlatformService.Current`，不一致则状态栏提示异平台包无法启动；Windows / Linux 用 `Process.Start` 启动记录的可执行文件（Linux 需可执行权限），macOS 用 `open -a` 打开 `.app`；卸载删除版本目录（若可执行文件就在安装目录根下，则只删该文件，避免删掉整个安装目录）。
6. **临时文件清理**：启动时以及切换安装目录时，删除 `downloads` 内修改时间超过 `TempFileRetentionDays`（默认 30 天）的 `.zip` / `.part`；安装目录根目录下的旧 zip 不动。

## 状态与持久化

配置文件：`%LOCALAPPDATA%\GodotManager\state.json`（首次运行自动创建）。

| 字段 | 类型 | 说明 |
| --- | --- | --- |
| `InstallDirectory` | string | 安装目录，默认 `%LOCALAPPDATA%\GodotManager\versions` |
| `Language` | string | 界面语言 `zh` / `en`，默认 `zh`；切换立即生效 |
| `UseMono` | bool | 主界面「.NET 版」勾选状态，默认 `true` |
| `SelectedMajor` | int? | 主版本分段 选中项（`null` = 全部），随启动恢复 |
| `MainTab` | string | 主窗口顶部当前标签：`versions`（可用版本，默认）/ `projects`（项目管理）/ `build`（源码编译），切换时立即写入，启动时恢复 |
| `DeleteArchiveAfterInstall` | bool | 安装包策略：`false` = 保留 30 天（默认），`true` = 安装完成后立即删除 |
| `ShowTrayIcon` | bool | 是否显示系统托盘图标，默认 `true`；取消勾选后关闭主窗口直接退出程序 |
| `TempFileRetentionDays` | int | 安装包保留天数，默认 `30` |
| `CacheExpirationDays` | int | 版本列表缓存有效期（天），默认 `2` |
| `RefreshCooldownSeconds` | int | 两次刷新联网的最小间隔（秒），默认 `30` |
| `ShowStable` / `ShowRc` / `ShowBeta` / `ShowDev` / `ShowAlpha` | bool | 发布类型筛选；默认前三个为 `true`，`ShowDev` / `ShowAlpha` 为 `false`，全部持久化到 `state.json` |
| `Installed` | `InstalledVersion[]` | 所有发现过的安装记录（跨目录保留，界面按当前目录过滤） |
| `Projects` | `ProjectRecord[]` | 项目管理页的项目目录及其绑定版本 Id（`Path` + `VersionId`） |
| `ProjectDirectories` | `string[]` | 旧版纯路径项目记录，启动时迁移到 `Projects` 后清空 |

版本列表缓存文件：同目录的 `releases-cache.json`，结构为 `ReleaseCache`（`CachedAt` + `CachedRelease[]`）。只在联网解析成功后写入；文件损坏按「无缓存」处理，写失败不影响主流程。

`InstalledVersion` 持久化字段：`Id`、`Version`、`Flavor`、`IsMono`、`ExecutablePath`、`InstallDirectory`、`InstalledAt`、`Source`、`Modules`、`CustomName`。`DisplayName`（自编译优先用 `CustomName`，否则 `{Version}-{Flavor}`）、`TypeText`、`InstalledAtText` 都是 `[JsonIgnore]` 计算属性；列表项单行展示：名称只显示版本号，类型用标签展示（`IsMono` 为实心 `.NET` 标签，标准版为 `TypeText` 描边标签），`InstalledAtText` 靠右显示，避免在名称里重复类型信息。

容错：配置解析失败回退默认状态；配置里的目录不可创建时回退默认目录；目录枚举遇到 IO / 权限异常时跳过，不影响启动。

## 关键规则

- 归档页条目正则：`ReleaseRegex` 匹配 `<a class="archive-version" ... href="/download/archive/{slug}">` 中的 `h4`（版本 Id）与 `span`（英文日期）；在每个条目到下一个条目之间的片段里用 `NewsRegex` 取 `btn-release-notes` 的 `/article/...` 链接，转成绝对 URL 存入 `GodotRelease.NewsUrl`（少数版本没有公告则留空），随 `releases-cache.json` 一起缓存。
- 版本号解析：`{数字版本}-{flavor}`，`flavor` 的字母前缀即发布类型（`stable` / `rc` / `beta` / `dev` / `alpha`）。
- 下载链接：从版本下载页（`GodotRelease.DownloadPageUrl`）抓「Supported platforms」区域里目标平台按钮的真实 `href`，不在本地拼参数。目标平台由这次点击决定：主按钮走 `PlatformService.Current`，下拉项用 `PlatformService.Parse(CommandParameter)` 解析枚举名；没有选中状态、不持久化，`GetPagePlatformName(platform)` 给出页面分组名（Windows / macOS / Linux），按钮 class 含 `btn-download-primary--mono` 即 .NET 版。抓到的链接仍是 `https://downloads.godotengine.org/?...`，服务端 302 到官方对象存储。
- 下载按钮：用 Avalonia 内置 `SplitButton`（继承 `ContentControl`）。主区域绑定 `DownloadCommand`，直接以 `PlatformService.Current` 下载当前系统版本；右侧箭头打开 `MenuFlyout`，三个 `MenuItem`（Windows / macOS / Linux）各自绑定 `DownloadForPlatformCommand`，`CommandParameter` 为枚举名字符串，点哪个就立即下载哪个平台。下拉里没有当前平台标记、也没有选中状态，不写 `state.json`，两个命令都汇入 `DownloadCoreAsync(release, platform)`。因 SplitButton 不是 Button，`App.axaml` 里 `.soft` 样式要单独写一份 `SplitButton.soft`。
- 排序：在线列表与已安装列表都按语义化版本号降序；在线列表同版本号内按发布日期降序。
- 主版本分段：从解析结果按 `GetMajor()` 分组动态生成，不是硬编码；位于「可用版本」页顶部，与搜索框、.NET 开关和版本类型筛选同属一个筛选区。
- 发布类型筛选：`stable` / `rc` / `beta` / `dev` / `alpha` 各有一个复选框（按此顺序），默认勾前三个；`ApplyFilter()` 统一走 `IsChannelEnabled(channel)`，勾选状态持久化到 `state.json`。旧配置缺少 `ShowStable` 时由 `AppStateService.Load()` 一次性迁移到新默认值。
- `.NET` 标签：`GodotRelease.ShowDotNetTag` 由 VM 按 `UseMono` 在 `SetReleases()` 和 `OnUseMonoChanged()` 中同步，勾选变化时重建 `FilteredReleases` 让列表项重新绑定。`.NET` 开关位于「可用版本」页的主版本分段行右侧，不再常驻顶部工具栏或搜索框左侧。
- 列表项操作区：版本 DataTemplate 里「新闻」按钮带 `rowAction` 类，`App.axaml` 的 `ListBoxItem:pointerover` 样式切换 `Opacity` / `IsHitTestVisible`（按钮始终占位，行高与列宽恒定，避免 hover 抖动）；新闻按钮把当前项作为 `CommandParameter`，避免误开旧选中项。搜索框旁的刷新按钮与版本类型筛选位于同一行，顶部标签只负责视图切换。
- 缓存判定：`DateTime.Now - CachedAt > CacheExpirationDays` 视为过期；节流计时只统计「刷新触发的联网」，启动时的自动拉取不计入，因此启动后第一次点刷新仍会立即联网。
- 国际化：`LocalizationService` 单例，XAML 绑定 `L.Xxx` 属性，状态栏等带参数文案用 `F(key, args)`；切换语言时通知所有字符串属性，并重建主版本分段 / 已安装列表以刷新动态文本。搜索关键字不持久化（临时输入）；下载平台由每次点击决定（主按钮当前系统、下拉项对应平台），没有选中状态也不持久化；其余设置项全部持久化。
- 跨平台打开：链接与目录统一走 `ShellService`；Windows 用 `UseShellExecute` 打开 URL、`explorer.exe` 打开目录，macOS 用 `open`（Finder），Linux 用 `xdg-open`；参数放 `ArgumentList`，路径含空格也安全。

## 源码编译（第一阶段：只编编辑器）

主界面顶部三个按钮按「可用版本 / 项目管理 / 源码编译」顺序切换视图（同一个 `MainWindowViewModel`，编译与项目部分分别放在分部文件 `MainWindowViewModel.Build.cs` / `MainWindowViewModel.Projects.cs`），右侧「已安装」侧栏在可用版本与项目管理页常驻，编译成功后直接看到新版本。各视图内容统一左对齐到顶部按钮的左边缘；「可用版本」页内集中放置主版本分段、搜索、.NET 开关、版本类型筛选与刷新。

| 模块 | 职责 |
| --- | --- |
| `ToolchainService` | 同步检测 Python / SCons / C++ 编译器（git 仅展示、不再必需），逐项返回版本与缺失项；Windows 只找到 MinGW 时给出 `use_mingw=yes`，并决定用 `python -m SCons` 还是 PATH 上的 `scons` 启动。只检测、不自动安装 |
| `SourceService` | 把 tag（如 `4.4.1-stable`）解析成 `GodotRelease`；按 tag 生成命名示例（`4.8.1-custom`）、校验自定义版本号并拆出 `GODOT_VERSION_STATUS`；`ValidateSourceDirectory()` 校验用户手动配置的源码目录含 `SConstruct`，不再 clone |
| `ModuleService` | 校验模块目录含 `config.py` + `SCsub`；`LinkAsync()` 在编译前把模块链接到 `<源码>/modules/<模块名>`（Windows 符号链接不可用时回退 junction），`RemoveLinks()` 在 `finally` 里只清理本次创建的链接；已存在同名真实目录或指向别处的链接一律报错 |
| `ProcessRunner` | `mklink` / `scons` 共用：`ArgumentList` 传参、异步逐行读 stdout/stderr、`IProgress<string>` 回 UI、日志落盘 `logs\build-*.log`、取消时 `Kill(entireProcessTree: true)` |
| `BuildService` | 按 target 拼 `scons platform=<当前系统> target=<editor/template_debug/template_release> -jN [use_mingw=yes] [module_mono_enabled=yes]`，模块已链接进源码 `modules/`；按退出码与 `bin/godot.<platform>.<target>.*` 定位产物，.NET 时再生成 mono glue 与 GodotSharp |
| `InstallService.InstallSourceBuild` | 复制成官方式 `Godot_v<版本号>[_mono]_<平台>` 装到**安装目录根目录**（与官网版并列），Unix 补执行权限，写入 `InstalledVersion`（`Source=SourceBuild`、`Modules`、`CustomName`） |
| `InstallService.InstallExportTemplates` | 把 `template_debug` / `template_release` 产物按 Godot 约定命名（Windows `windows_*_x86_64(.console).exe`、Linux `linux_*.x86_64`）装到 `export_templates/<version.py 版本>/`，.NET 时附带 `GodotSharp/`；macOS 暂不支持自动打包 |

数据流：切到编译视图自动检测工具链 → 指定源码目录、填自定义版本名、加模块目录 → `StartBuildCommand` 校验命名、源码与模块 → `ToolchainService.Detect()`（必要时重检）→ `SourceService.ValidateSourceDirectory()` → `ModuleService.LinkAsync()` → `BuildService.RunEditorAsync()` → `finally` 中 `ModuleService.RemoveLinks()` → `InstallService.InstallSourceBuild()` → 主 VM 的 `RegisterSourceBuild()` 写 `state.json` 并 `RefreshInstalled()`。版本号直接取面板输入框（空时用 `4.8.0-custom` 示例），数字部分须与源码 `version.py` 一致，后缀作为 `GODOT_VERSION_STATUS` 传给构建子进程，写入 `state.json` 下次读回，不再额外弹窗。`Scan()` 跳过 `downloads` 与旧 `builds`，能从根目录按正则识别自定义命名的自编译目录；列表显示用户命名与「自编译」标签。

`InstalledVersion.Source` 为 `VersionSource` 枚举，`Modules` 记录本次编入的模块名，`CustomName` 保存用户指定的完整版本名（`DisplayName` 优先显示它）；旧 `state.json` 缺字段时反序列化为 `Official`，无需迁移。`AppState` 新增 `BuildSourceDirectory` / `BuildVersionName` / `BuildLogDirectory` / `BuildTag` / `BuildJobs` / `BuildModuleDirectories`，由 `AppStateService` 自动序列化，下次打开直接读回。macOS 源码编译产出的是裸可执行文件而非 `.app`，`TryLaunch` 在找不到 `*.app` 时回退到直接 `Process.Start`。

.NET 构建：编译选项里的 `.NET 版` 开关写入 `state.json` 的 `BuildDotNet`；开启后 `BuildService` 追加 `module_mono_enabled=yes`，SCons 成功后依次执行编辑器 `--headless --generate-mono-glue modules/mono/glue` 和 `python build_assemblies.py --godot-output-dir=<bin>`，`InstallService.InstallSourceBuild` 按 `_mono` 命名安装并复制 `GodotSharp/`，已安装记录 `IsMono=true` 显示 `.NET` 标签。任一步失败按编译失败处理并清理模块链接。

导出模板：编译选项的 `template_debug` / `template_release` 开关写入 `state.json` 的 `BuildTemplateDebug` / `BuildTemplateRelease`；编辑器与 .NET 后置步骤完成后依次以对应 target 再跑 SCons（共用同一批模块链接），产物按 `version.py` 里的版本号装到 `export_templates/<版本>/`，失败只影响模板步骤并在状态栏提示，编辑器仍保留。

## 项目管理

顶部第二个标签「项目管理」用于登记本地 Godot 游戏项目目录：点底部「添加项目目录」会打开多选文件夹对话框（`AllowMultiple=true`，多个目录逐个走 `AddProjectFromPath()`），或把文件夹拖到项目管理面板上（`DragDrop.Drop` 取本地文件夹路径）；项目为空时列表区显示居中的图标与提示空状态页，不拦截拖拽。选中目录后由 `ProjectService` 校验合法性（缺 `project.godot` 只标记无效、不阻止添加），并自动识别项目引擎版本、匹配已安装版本后绑定（见下）。项目以 `ProjectRecord`（路径 + 绑定版本 Id）存进 `state.json` 的 `Projects`，下次启动按 Id 找回版本并重建（版本被卸载则只留显示名）；旧版纯路径列表 `ProjectDirectories` 启动时一次性迁移到 `Projects` 并清空。双击项目行即用**添加时绑定的版本**（找不到则回退到直达版本）启动编辑器（`--path <目录> --editor`），因此异平台 / 失效版本会给出状态提示；macOS 官方 `.app` 用 `open -a <app> --args` 传参，自编译裸可执行文件直接启动。列表项行尾是「用右侧选中版本打开」的 ▶ 图标按钮与垃圾桶图标按钮（两个按钮都悬停显示，分别带提示）；点 ▶ 会把该项目改绑为右侧当前选中的已安装版本、写回 `state.json` 并立即用它打开编辑器（项目已打开时只改绑并聚焦现有窗口，状态栏提示关闭后重开生效），「移除」只删记录、不动磁盘文件，双击这两个按钮不会冒泡成打开项目；项目名旁边只显示实际会用的版本名（`GodotProject.DisplayVersion`，优先绑定/选中的已安装版本名，没有已安装版本时回退识别串，自编译用 `CustomName` 因而含 `custom`）；底部「打开项目」按钮已去掉，改用窗口最下面状态栏显示当前打开目标（`ProjectOpenTargetText`）。项目打开时左侧图标由闭合文件夹换成打开文件夹样式并变绿（`IsOpen`），双击已打开项目走 `Focus()` 切到其窗口。底部项目数量与添加按钮左对齐，与列表共用同一条左基准线。

**版本自动识别**：`ProjectVersionService` 读 `*.csproj` 的 `Godot.NET.Sdk/版本`（含 `PackageReference` 写法），返回整串 SDK 声明（如 `Godot.NET.Sdk/4.8.0-custom`）用于展示；没有 csproj 时读 `project.godot` 的 `config/features=PackedStringArray("4.4", ...)`。`MatchInstalled()` 取斜杠后的版本部分先按版本名精确匹配（`DisplayName` / `CustomName` / `Version-Flavor`，可命中自编译的 custom 版本），再按完整数字段匹配 `InstalledVersion.Version`，最后按「主.次」匹配。打开/添加时版本优先级为：**项目绑定版本 → 自动识别并匹配到的已安装版本 → 右侧选中版本 → 直达版本**。添加项目时会把自动匹配到的版本写入绑定（所以未手动改绑时仍等同自动识别优先）；点行尾 ▶ 改绑后，手动绑定优先于自动识别。启动、安装列表变化、切换语言都会调用 `RefreshProjects()`；标题旁显示 `DisplayVersion`（优先实际打开用的版本名，其次识别到的 SDK 串）；匹配成功时状态栏追加 `StatusProjectAutoMatched`。

打开项目时 `ProjectService.TryOpen()` 返回启动的 `Process`，VM 按规范化路径存进 `_openProcesses` 并把 `GodotProject.IsOpen` 置 true（列表项名称变绿）；进程 `Exited` 事件经注入的 `Action<Action>`（`Dispatcher.UIThread.Post`）切回 UI 线程清除跟踪与绿色标记，移除项目只放弃跟踪、不关闭进程。另外 VM 用 2 秒定时器（`StartEditorScan` / `ScanEditorsAsync`）周期性调用 `ProjectService.FindOpenProjectEditors()`：通过 `ProcessCommandLineService` 读取 Godot 进程命令行（Windows PEB、Linux `/proc`、macOS `ps`），解析 `--path <目录>`，只认带 `--editor` 且不带 `--editor-pid` 的编辑器进程（排除游戏调试实例），据此把外部/多个实例的打开状态同步到各项目 `IsOpen`；同一项目多实例优先取有窗口句柄的进程。再次双击已打开项目时不重复启动：`TryFocusProject()` 优先用跟踪的 `Process`，否则按扫描到的 pid 取进程，`ProjectService.Focus()` 取 `MainWindowHandle`，Windows 下复用 `SingleInstance.FocusExistingWindow()` 置前，窗口尚未就绪时只提示不重开；其它平台暂无统一置前 API，返回 false 由状态栏提示。三个视图通过 `IsVersionListView` / `IsBuildView` / `IsProjectView` 互斥切换，右侧侧栏常驻以便在项目管理页选版本。

## 设计取舍与限制

| 决策 | 原因 / 影响 |
| --- | --- |
| 正则解析静态 HTML，不用 HTML 解析库 | 依赖少；官网改版会导致列表为空，状态栏会提示获取失败 |
| 版本列表缓存 2 天 + 刷新 30 秒节流 | 联网成功后落盘 `releases-cache.json`；启动优先用缓存，过期才联网；30 秒内重复刷新从本地解析，避免频繁请求官网；断网时还能用旧缓存 |
| 下载链接从页面按钮抓取 | 不本地拼 slug / platform，官网参数变动也能跟上；代价是点下载会先请求一次版本页（30 秒超时）。失败时状态栏上方展开详情面板：原因是 `DownloadFailureReason`，源页面来自 `DownloadLinkService.GetPageUrl()`，文件链接 `DownloadFileUrl` 只有抓到 href 后才填（否则显示 `StatusLinkNotResolved`），两个链接都能用 `OpenUrlCommand` 打开 |
| 编译绑定（`x:DataType` / `DataType`） | Avalonia 12 默认开启，绑定错误在编译期暴露 |
| 设置即时生效 + 全量配置持久化 | 设置窗口复用主 VM，语言 / 目录 / 策略 / 勾选变更立即写入 `state.json`，无需额外「保存」按钮；下次启动按字段恢复 |
| 错误统一显示在状态栏 + 失败详情面板 | 小工具不引入日志框架；下载失败会在状态栏上方展开可换行的详情，避免单行 `TextTrimming` 截断 URL；`LogToTrace()` 输出 Avalonia 跟踪日志 |
| 扫描 + `state.json` 双来源 | 手动解压的版本也能识别；记录跨安装目录保留，切目录不丢 |
| 卸载保护 / 清理范围限制 | 避免误删整个安装目录或用户已有的 zip |
| 无单元测试项目 | 目前靠手动验证清单（见 [development.md](development.md#手动验证清单)） |

## 平台支持现状

下载、解压、识别与启动已覆盖三大平台。主按钮下载并解压当前系统版本；「下载并解压」下拉三项各自只下载对应平台的包到 `downloads`，不解压、不写已安装记录，也没有选中状态或持久化。下载链接从官网版本页按钮抓取；平台分组名、包名、安装目录名和记录 Id 由 `PlatformService` 按目标平台提供：

| 平台 | 页面分组名 | 包内可执行文件 |
| --- | --- | --- |
| Windows x86_64 | `Windows` | `Godot_v{版本}-{类型}[_mono]_win64.exe` |
| macOS universal | `macOS` | `Godot.app` / `Godot_mono.app` 的 `Contents/MacOS/Godot` |
| Linux x86_64 | `Linux` | `Godot_v{版本}-{类型}[_mono]_linux.x86_64` |

解压规则：Windows / Linux 剥掉包内同名外层目录，macOS 保留 `.app` bundle 结构；Unix 主机上会给主可执行文件补执行权限。启动规则：仅当记录平台与当前系统一致时允许启动，Windows / Linux 直接执行，macOS 用 `open -a` 打开 `.app`；异平台包只下载、不解压。扫描规则：从目录名 / 文件名的平台后缀自动识别，因此同一安装目录下混合的三个平台版本都能列出；`InstalledVersion.Platform` 为空的旧记录按当前系统处理。

已跨平台的部分：Avalonia 的 `UsePlatformDetect()`、版本解析 / 排序 / 主版本分段 / 下载进度 / 过期清理 / `LocalApplicationData` 配置路径，以及 `ShellService` 的「打开链接 / 打开目录」。仍需注意：`WinExe` + Windows 清单不会生成正规的 macOS `.app` bundle，正式分发 Godot Manager 自身仍需各平台打包步骤。
