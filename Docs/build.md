# 构建与发布

## 前置条件

- .NET 10 SDK（含 `net10.0` 目标包）
- NuGet 可访问，首次构建会自动还原依赖
- Windows 上构建 / 运行前，关闭正在运行的 `GodotManager.exe`

依赖由 `GodotManager.csproj` 固定版本：

| 包 | 版本 | 说明 |
| --- | --- | --- |
| `Avalonia` / `Avalonia.Desktop` / `Avalonia.Themes.Fluent` / `Avalonia.Fonts.Inter` | 12.1.6 | UI 框架、桌面后端、主题、字体 |
| `CommunityToolkit.Mvvm` | 8.4.2 | MVVM 源生成 |
| `AvaloniaUI.DiagnosticsSupport` | 2.2.3 | 包始终引用，`WithDeveloperTools()` 仅在 `DEBUG` 条件编译下调用（`F12` 开发者工具） |

## 常用命令

```bash
dotnet restore                        # 还原 NuGet 依赖（build 会自动执行）
dotnet build                          # Debug 构建
dotnet build -c Release               # Release 构建
dotnet run                            # 构建并启动（Debug）
dotnet clean                          # 清理 bin / obj 中的构建产物
```

输出位置：

| 命令 | 产物 |
| --- | --- |
| `dotnet build` | `bin/Debug/net10.0/GodotManager.exe` + `GodotManager.dll` 等 |
| `dotnet build -c Release` | `bin/Release/net10.0/...` |
| `dotnet publish ...` | 指定输出目录，见下 |

项目是 `OutputType=WinExe` 的框架依赖应用，运行时机器需要安装 .NET 10 运行时；`app.manifest` 是 Windows 应用清单。

## 程序图标

程序图标是 `Assets/Icon.ico`（16 / 24 / 32 / 48 / 64 / 128 / 256 多尺寸，带透明通道），在 `GodotManager.csproj` 中声明：

```xml
<ApplicationIcon>Assets\Icon.ico</ApplicationIcon>
```

- `.NET SDK` 把它写进 exe 的 Win32 资源，资源管理器 / 任务栏 / 快捷方式显示该图标；
- Avalonia 的构建任务会把同一个文件以 `!__AvaloniaDefaultWindowIcon` 嵌入程序集，运行时作为所有窗口的默认图标（标题栏 / 任务栏），因此各窗口无需单独设置 `Window.Icon`。

图标源文件是仓库根目录的 `Icon.svg`（矢量图）。改完 `Icon.svg` 后需要重新导出并覆盖 `Assets/Icon.ico`，例如用 ImageMagick 一次导出全部尺寸：

```bash
magick Icon.svg -background none -define icon:auto-resize=256,128,64,48,32,24,16 Assets/Icon.ico
```

界面内的应用图标（关于 / 设置窗口）用同一张图导出的 `Assets/Icon.png`（256×256，透明背景），在 csproj 中以 `<AvaloniaResource Include="Assets\Icon.png" />` 嵌入，XAML 中用 `Source="/Assets/Icon.png"` 引用。

## 发布

所有发布产物统一放在 `dist/`。

生成可分发的目录（框架依赖，需目标机器有 .NET 10 运行时）：

```bash
dotnet publish -c Release -o dist/GodotManager-0.4.0
```

生成 Windows x64 自包含单文件（无需目标机器装运行时，体积较大）：

```bash
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/GodotManager-0.4.0-win-x64
```

实测产物：`GodotManager.exe` 约 85 MB，但 Avalonia 的原生依赖（`libSkiaSharp.dll`、`libHarfBuzzSharp.dll`、`av_libglesv2.dll` 等）**不会**被打进单文件，需要整个目录一起分发，不能只拷贝 exe。

注意事项：

- 上面的 `dotnet build -c Release` 与两条 `publish` 命令均在项目上验证通过；若加了 `-p:PublishTrimmed=true` 或 NativeAOT，需重新验证 Avalonia 的 XAML / 反射加载是否正常，本项目未启用裁剪。
- 发布产物不包含 `state.json` 和任何 Godot 版本文件；用户首次运行才会在 `%LOCALAPPDATA%\GodotManager\` 下创建配置。
- `bin/`、`obj/`、`dist/` 均被 `.gitignore` 忽略，不要提交构建产物。

## 打包一个可分发版本

先发布，再压缩成单个 zip（排除 `.pdb` 可显著减小体积）：

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist/GodotManager-0.4.0-win-x64
$files = Get-ChildItem -LiteralPath dist/GodotManager-0.4.0-win-x64 -File | Where-Object { $_.Extension -ne '.pdb' } | ForEach-Object { $_.FullName }
Compress-Archive -Path $files -DestinationPath dist/GodotManager-0.4.0-win-x64.zip -Force
```

产物是 `dist/GodotManager-0.4.0-win-x64.zip`：解压后**整目录分发**（主 exe + 原生 DLL），不要把 exe 单独拷出去。目标机器无需安装 .NET 运行时。

## 一键打包脚本

`Scripts/` 下提供了两个脚本，把上面「发布 + 压缩」合成一步：

| 脚本 | 适用系统 | 运行方式 |
| --- | --- | --- |
| `Scripts/package.bat` | Windows | `Scripts\package.bat`（或在 cmd 里执行） |
| `Scripts/package.sh` | macOS / Linux | `bash Scripts/package.sh`（首次可先 `chmod +x Scripts/package.sh`） |

参数：

| 参数 | 说明 |
| --- | --- |
| `-r <rid>` | 运行时标识，默认 `win-x64`（bat）/ 按当前系统自动选择（sh）；可填 `win-arm64` / `linux-x64` / `osx-arm64` 等 |
| `-v <版本>` | 版本号，默认读取 `GodotManager.csproj` 的 `<Version>` |
| `-o <目录>` | 输出目录，默认 `dist/` |
| `-f` | 框架依赖发布（目标机器需自行安装 .NET 10 运行时，体积更小） |
| `--no-zip` | 只发布，不压缩 |
| `--no-clean` | 不清空旧的发布目录 |
| `--setup` | 额外生成 Windows 自解压安装包（`dist/GodotManager-<版本>-win-x64-setup.exe`） |
| `-h` | 查看帮助 |

产物（都在 `dist/` 下）：

- `dist/GodotManager-<版本>-<rid>/`：发布目录（`GodotManager.exe` + `libSkiaSharp.dll` 等原生依赖 + `README.md`）；
- `dist/GodotManager-<版本>-<rid>.zip`：可直接分发的压缩包（整目录打包，别只拷 exe）；
- `dist/GodotManager-<版本>-win-x64-setup.exe`：单文件自解压安装包（`--setup`）。

脚本会删掉运行时包自带的 `.pdb`（体积很大），实测压缩包约 44 MB。`dist/` 已被 `.gitignore` 忽略。

## Windows 安装包

`Scripts/package.bat --setup` 会额外产出一个**单文件自解压安装包**：安装载荷被压成 `Tools/Setup/Payload.zip`，再由 `Tools/Setup` 这个独立的小项目（自包含、裁剪过的 .NET 程序）打包进 `setup.exe`。

用户双击 `setup.exe` 后：

1. 把载荷解压到临时目录，并运行其中的 `Scripts/install.ps1`；
2. 脚本弹出「选择安装位置」对话框：首次安装默认 `%LOCALAPPDATA%\Programs`，把程序装到所选父目录下的 `GodotManager` 文件夹，并**询问是否创建桌面快捷方式**；注册表里已有安装记录时，对话框直接选中原安装目录，点「确定」即可原地升级，不再询问快捷方式，并沿用原有的桌面快捷方式状态。随后注册「应用和功能」卸载项、生成 `%LOCALAPPDATA%\GodotManager\uninstall.cmd`；
3. 自动启动程序。

卸载：开始菜单里的「卸载 Godot 版本管理器」，或「应用和功能 → 卸载」，或直接运行 `%LOCALAPPDATA%\GodotManager\uninstall.cmd`。卸载只删除程序文件与快捷方式，**用户配置（`state.json`、已下载版本）保留在 `%LOCALAPPDATA%\GodotManager\`**。

安装路径是每用户目录（不需要管理员权限）；默认装到 `%LOCALAPPDATA%\Programs\GodotManager`，也可在对话框里改到任意位置（例如 `D:\software\GodotManager`）。

原地升级不会删除安装目录，也不会重写目标路径没变的 `.lnk`：删除 `GodotManager.exe` 再重建快捷方式会让 Windows 丢掉用户「固定到开始菜单」的项和自定义过的快捷方式，因此只在快捷方式缺失或指向的位置变化时才更新。升级前会先结束正在运行的程序，避免 exe 被占用导致覆盖失败。

> 注意：`Tools/Setup/Payload.zip` 是打包时生成的中间产物，已被 `.gitignore` 忽略；单独 `dotnet build Tools/Setup` 需要先有该文件。

## 跨平台构建

```bash
dotnet publish -c Release -r osx-arm64 --self-contained true -o dist/GodotManager-0.4.0-osx-arm64
dotnet publish -c Release -r linux-x64 --self-contained true -o dist/GodotManager-0.4.0-linux-x64
```

`UsePlatformDetect()` 让 Avalonia UI 在 macOS / Linux 启动，下载 / 解压 / 启动也已按平台适配，上述命令可得到对应平台的可运行程序。不过 `WinExe` + Windows 清单不会产生正规的 macOS `.app` bundle，正式分发 Godot Manager 自身仍需额外打包步骤。平台细节见 [architecture.md](architecture.md#平台支持现状)。

## 常见问题

| 现象 | 原因 / 处理 |
| --- | --- |
| `MSB3026` / `MSB3027`：无法复制 `GodotManager.exe`，文件被占用 | 程序还在运行，关闭进程后重新构建 |
| `AVLN2100`：Cannot parse a compiled binding without an explicit `x:DataType` | `Window` 缺 `x:DataType`，或 `DataTemplate` 缺 `DataType` |
| `AVLN2000`：Unable to resolve property ... on type `XamlPseudoType` | 模板内绑定类型未声明，给 `DataTemplate` 加 `DataType="{x:Type ...}"` |
| `AVLN5001`：`TextBox.Watermark` obsolete | Avalonia 12 用 `PlaceholderText` |
| `NU1301` / 还原失败 | 检查 NuGet 网络与代理 |
| 界面版本列表为空 | 官网 HTML 结构变化导致正则失配，或网络不通；看状态栏错误，改 `GodotArchiveService.ReleaseRegex` |
| 发布后列表为空但已安装版本消失 | 检查目标机器的 `state.json` 与 `InstallDirectory` 是否指向有效目录 |
| Mac / Linux 下载或启动失败 | 先确认目标机器架构与发布 RID 一致；源码编译本身仅支持当前系统，不交叉编译，见 [architecture.md](architecture.md#平台支持现状) |

## 回归检查

发布前至少跑一遍：

```bash
dotnet build -c Release
dotnet publish -c Release -o bin/publish
```

再按 [development.md](development.md#手动验证清单) 手动回归核心流程。
