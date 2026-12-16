# Godot 版本管理器

使用 Avalonia UI 的 Godot Engine 版本管理小工具：从官方归档页解析版本列表，一键下载解压到指定目录，需要时直接启动对应版本。

![主界面](Docs/images/main-window.png)

## 功能

- 启动后自动解析 https://godotengine.org/download/archive/ 的全部发布版本，显示版本号、发布类型与日期；悬停版本行可直接打开该版本的发布公告（News）
- 版本列表联网成功后缓存到本地，默认 2 天有效；启动优先从缓存加载，点刷新图标重新拉取，30 秒内重复刷新从本地缓存解析
- 版本按版本号从大到小（语义化，如 4.10 > 4.9）排列，左侧竖向 tab 可按 4.x / 3.x / 2.x / 1.x 主版本筛选
- 发布类型按 Stable / RC / Beta / Dev / Alpha 五个复选框分别勾选，**默认勾前三个**；右侧显示筛选后的版本数，支持按版本号搜索、刷新
- **.NET 版默认勾选**（放在搜索框左侧），可切换为标准版；底部「下载并解压」是拆分按钮——左侧下载当前系统版本并解压安装，右侧箭头下拉里点 Windows / macOS / Linux 只下载对应平台的包（异平台不解压），显示进度并支持取消
- 勾选 .NET 版时在线版本列表会显示蓝色 `.NET` 标签；已安装列表同样用标签显示类型（`.NET` / 标准版），版本号、标签与安装时间单行展示
- 右上角设置图标打开配置窗口：界面语言（中文 / English，切换立即生效）、Godot 安装位置、安装包保留方式
- 版本来源网址、设置里的安装目录都是可点击链接：前者用浏览器打开，后者用文件浏览器打开（Windows 资源管理器 / macOS Finder / Linux 文件管理器），均跨平台
- 界面采用 Godot 蓝主配色：卡片与列表加框、阴影和层次，主操作按钮用强调色，跟随系统浅色 / 深色主题
- 安装包策略二选一：**保留 30 天，启动时自动清理过期文件**（默认）/ **安装完成后立即删除**
- 下载完成后自动解压到安装目录，并记录可执行文件位置
- 下载失败时状态栏上方展开详情：失败原因、下载源页面和实际文件链接（抓不到链接时会提示），两个链接都可点击用浏览器打开
- 启动时自动扫描安装目录中已有的 Godot（含手动下载解压的版本），切换目录后立即显示
- 已安装版本列表支持「启动」「打开目录」「卸载」，双击条目也可直接启动
- **源码编译（第一阶段）**：主界面顶部开关切到「源码编译」，先手动指定 Godot 源码目录（需含 `SConstruct`，工具不再自动 clone），填写自定义版本号（示例 `4.8.0-custom` 或 `4.8.0-rc.2`，数字部分须与源码一致，后缀作为 `GODOT_VERSION_STATUS` 用于 NuGet 包版本）、添加自定义 C++ 模块目录（如 limboai，需含 `config.py` + `SCsub`），编译直接使用面板上的名称，不再额外弹窗。编译开始时把模块目录链接进源码 `modules/`，结束后（含失败/取消）只清理本次创建的链接；一键 `scons platform=<当前系统> target=editor` 编译，实时日志、可取消。产物以官方式 `Godot_v<版本号>[_mono]_<平台>` 装到正常版本目录，与官网版并列显示「自编译」标签，重启后仍可直接启动 / 卸载。编译选项可勾选「.NET 版」（生成 GodotSharp 并按 `_mono` 命名）以及 `template_debug` / `template_release` 导出模板（自动安装到 Godot 的 `export_templates/<版本>/`）
- 主界面与设置里的所有配置（语言、.NET 勾选、预发布类型、主版本 tab、安装目录、安装包策略）都会记住，下次打开保持一致
- 配置与安装记录保存在 `%LOCALAPPDATA%\GodotManager\state.json`

## 文档

开发文档在 [Docs/](Docs/README.md)：[架构](Docs/architecture.md) · [开发指南](Docs/development.md) · [构建与发布](Docs/build.md)。

## 关于

- 作者：v0tx
- 项目地址：https://github.com/wellingfine/godot-manager
- 技术栈：.NET 10 + Avalonia 12；软件内「设置 → 关于本软件」也可查看作者、版本与仓库地址

## 运行

需要 .NET 10 SDK：

```bash
dotnet run
```

或构建后运行 `bin/Debug/net10.0/GodotManager.exe`。

打包发行版：`Scripts\package.bat`（Windows）或 `bash Scripts/package.sh`（macOS / Linux），产物在 `dist/`；加 `--setup` 生成单文件自解压安装包，详见 [构建与发布](Docs/build.md#一键打包脚本)。

## 说明

- 下载链接从官网版本页的下载按钮抓取（按本次实际下载的平台与标准版/.NET 版选对应按钮），再跳转到官方对象存储，需要联网
- 默认安装目录为 `%LOCALAPPDATA%\GodotManager\versions`（macOS / Linux 为对应的 LocalApplicationData 路径），每个版本解压到独立子目录，目录名沿用官方包名（如 `Godot_v4.4.1-stable_mono_win64` / `Godot_v4.4.1-stable_macos.universal`）；Windows / Linux 会剥掉包内同名外层目录，macOS 保留 `.app` bundle 结构
- 扫描识别官方命名的 `Godot_v{版本}-{类型}[_mono]_{win64.exe|linux.x86_64|macos.universal}`（忽略 `_console.exe`），直接放在安装目录根下的可执行文件也能识别；macOS 从版本目录名解析版本
- 卸载会删除该版本的解压目录；若 exe 直接放在安装目录根下，则只删除该 exe，不会删掉整个安装目录
- 过期清理只处理 `downloads` 子目录内的 `.zip` / `.part`，安装目录里的其它文件（包括根目录下已有的 zip）不受影响
- 版本列表缓存位于 `%LOCALAPPDATA%\GodotManager\releases-cache.json`；可在 `state.json` 调整 `CacheExpirationDays`（默认 2 天）与 `RefreshCooldownSeconds`（默认 30 秒）
- `state.json` 中界面相关字段：`Language`（`zh` / `en`）、`UseMono`（默认 `true`）、`SelectedMajor`、`ShowStable` / `ShowRc` / `ShowBeta` / `ShowDev` / `ShowAlpha`（前三个默认 `true`）、`DeleteArchiveAfterInstall`（`false` = 保留 30 天，`true` = 下完即删）
- 源码编译相关：Godot 源码需用户自行准备并在编译面板指定（校验 `SConstruct`，工具不再 clone），编译日志在 `logs\build-*.log`，产物统一以 `Godot_v<版本号>[_mono]_<平台>` 命名装到安装目录根目录（与官网版并列），旧的 `builds\` 目录仅作兼容跳过；`state.json` 另存 `BuildSourceDirectory` / `BuildVersionName` / `BuildLogDirectory` / `BuildTag` / `BuildJobs` / `BuildJobsAuto` / `BuildModuleDirectories` / `BuildDotNet` / `BuildTemplateDebug` / `BuildTemplateRelease`。工具链只做检测、不自动安装；源码编译固定编当前系统，不做交叉编译
- 语言切换与设置窗口里的改动即时生效并立即写入配置，无需重启
- 「下载并解压」左侧按钮下载当前系统版本并解压安装，下拉里点 Windows / macOS / Linux 只下载对应平台的包（x86_64 / universal / x86_64，含/不含 .NET 支持）；下拉不显示当前平台、也不改变任何状态。异平台包保存在 downloads 目录，不解压、不加入已安装列表。同一版本可分别安装多个平台，已安装列表显示平台标签。只有与当前系统一致的版本能启动
