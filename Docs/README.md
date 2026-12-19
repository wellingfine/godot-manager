# Godot Manager 开发文档

本目录面向想理解或改动本项目的开发者。普通使用说明见根目录 [readme.md](../readme.md)。

## 快速开始

```bash
dotnet restore
dotnet build
dotnet run
```

## 文档导航

| 文档 | 内容 |
| --- | --- |
| [architecture.md](architecture.md) | 技术栈、分层、模块职责、数据流、状态持久化、设计取舍与限制 |
| [development.md](development.md) | 开发环境、目录结构、编码约定、常见改动点、调试与验证清单 |
| [build.md](build.md) | Debug / Release 构建、`publish` 产物、发布注意事项、常见问题 |

## 一眼看懂

- 界面：Avalonia 12 + XAML（编译绑定）；顶部「可用版本 / 项目管理 / 源码编译」三个按钮切换视图，各视图左边缘与顶部按钮对齐；MVVM 用 `CommunityToolkit.Mvvm`
- 国际化与配置：中文 / English，右上角设置图标里切换，立即生效；语言、主题、目录、筛选状态等持久化到 `state.json`
- 版本数据：抓取 `godotengine.org/download/archive/` 的静态 HTML，正则解析；成功后缓存到 `releases-cache.json`（默认 2 天），刷新 30 秒内走本地缓存；主版本分段、搜索、类型筛选与刷新集中在「可用版本」页
- 下载：主按钮下载当前系统版本并解压安装；「下载并解压」拆分按钮的下拉可只下载 Windows / macOS / Linux 平台包，异平台包不解压、不加入已安装列表
- 项目管理：支持多选添加目录与拖拽导入；为空时显示空状态提示页；行尾垃圾桶图标移除记录，▶ 图标用右侧选中的版本改绑并打开项目
- 源码编译：手动指定源码目录，接入自定义 C++ 模块，支持 .NET 与导出模板，实时日志、可取消
- 已安装版本：启动时扫描安装目录 + 本地 `state.json` 记录
- 配置：`%LOCALAPPDATA%\GodotManager\state.json`
