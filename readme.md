# Godot Manager

一个管理 Godot 引擎的桌面工具：发现版本、安装切换、管理项目，也能直接从源码编译定制引擎。

![主界面](Docs/images/main-window.png)

## 核心能力

- **版本一站管理**：解析官方归档，按主版本 / 发布类型 / 版本号筛选，支持搜索、缓存与快速刷新。
- **下载与安装**：一键下载官方包并解压安装到独立目录；可单独下载 Windows / macOS / Linux 平台包，显示进度并支持取消。
- **多版本共存**：已安装版本可启动、打开目录、卸载，支持设置默认直达版本；官方版与自编译版并列展示。
- **项目管理**：可一次多选添加项目目录，或直接拖入文件夹；双击项目用已绑定版本打开编辑器，点行尾 ▶ 用右侧选中的版本打开并改绑。
- **源码编译**：指定源码目录、自定义版本号、接入 C++ 模块，选择 .NET 与导出模板，实时查看编译日志并随时取消。
- **个性化设置**：中英文切换、深浅主题、安装目录、下载包保留策略，所有配置自动保存。

## 快速开始

需要 .NET 10 SDK：

```bash
dotnet run
```

或运行构建产物 `bin/Debug/net10.0/GodotManager.exe`。

打包发行版：`Scripts\package.bat`（Windows）或 `bash Scripts/package.sh`（macOS / Linux），产物位于 `dist/`。

## 使用提示

- 顶部三个页签：「可用版本」「项目管理」「源码编译」，按工作流切换。
- 版本列表点刷新图标会重新拉取官方归档，30 秒内重复刷新使用本地缓存。
- 项目列表支持多选添加与拖拽导入；自动识别 `project.godot` 并尝试匹配已安装版本。
- 源码编译需要自行准备 Godot 源码（含 `SConstruct`）；工具会检测 scons / Python 等工具链，但不负责安装。
- 构建产物按官方命名规则放入版本目录，重启后可与官网版本一样启动或卸载。

## 数据与配置

- 状态文件：`%LOCALAPPDATA%\GodotManager\state.json`（macOS / Linux 为对应的 LocalApplicationData 路径）。
- 默认安装目录：`%LOCALAPPDATA%\GodotManager\versions`。
- 版本缓存：`%LOCALAPPDATA%\GodotManager\releases-cache.json`（默认 2 天有效）。
- 编译日志：`logs\build-*.log`。

详细字段说明见 [开发指南](Docs/development.md) 与 [构建与发布](Docs/build.md)。

## 文档

[Docs/README.md](Docs/README.md) · [架构](Docs/architecture.md) · [开发指南](Docs/development.md) · [构建与发布](Docs/build.md)

## 关于

- 作者：v0tx
- 项目地址：https://github.com/wellingfine/godot-manager
- B站：https://space.bilibili.com/5728830
- 技术栈：.NET 10 + Avalonia 12
- 软件内「设置 → 关于本软件」可查看版本与仓库地址。
