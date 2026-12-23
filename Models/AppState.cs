using System;
using System.Collections.Generic;
using System.IO;

namespace GodotManager.Models;

public sealed class AppState
{
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GodotManager");

    public static string DefaultInstallDirectory => Path.Combine(DataDirectory, "versions");

    public string InstallDirectory { get; set; } = DefaultInstallDirectory;
    public string Language { get; set; } = "zh";
    public string Theme { get; set; } = "light";
    public bool UseMono { get; set; } = true;
    public int? SelectedMajor { get; set; }
    public const string TabVersions = "versions";
    public const string TabProjects = "projects";
    public const string TabBuild = "build";
    /// <summary>主窗口顶部当前所在的标签（可用版本 / 项目管理 / 源码编译），随启动恢复。</summary>
    public string MainTab { get; set; } = TabVersions;
    public bool DeleteArchiveAfterInstall { get; set; }
    /// <summary>是否显示系统托盘图标；关闭后窗口关闭即退出程序。</summary>
    public bool ShowTrayIcon { get; set; } = true;
    public bool ShowStable { get; set; } = true;
    public bool ShowRc { get; set; } = true;
    public bool ShowBeta { get; set; } = true;
    public bool ShowDev { get; set; }
    public bool ShowAlpha { get; set; }
    public int TempFileRetentionDays { get; set; } = 30;
    public int CacheExpirationDays { get; set; } = 2;
    public int RefreshCooldownSeconds { get; set; } = 30;
    public List<InstalledVersion> Installed { get; set; } = new();

    /// <summary>用户添加的 Godot 项目目录（含添加时选中的版本）。</summary>
    public List<ProjectRecord> Projects { get; set; } = new();

    /// <summary>旧版纯路径记录，仅用于启动时迁移到 Projects；新添加不再写入。</summary>
    public List<string> ProjectDirectories { get; set; } = new();

    // 源码编译（第一阶段：只编编辑器）。旧配置缺少这些字段时保持下面的默认值。
    public string BuildSourceDirectory { get; set; } = Path.Combine(DataDirectory, "src");
    public string BuildLogDirectory { get; set; } = Path.Combine(DataDirectory, "logs");
    public string BuildTag { get; set; } = string.Empty;
    public int BuildJobs { get; set; } = 4;
    /// <summary>true = 并行数取 CPU 物理核数的一半（每次启动重算）；用户手动选择后置 false。</summary>
    public bool BuildJobsAuto { get; set; } = true;
    public List<string> BuildModuleDirectories { get; set; } = new();
    /// <summary>用户为自编译指定的官方风格版本号（如 4.8.0-custom / 4.8.0-rc.2），下次打开保留。</summary>
    public string BuildVersionName { get; set; } = string.Empty;
    /// <summary>是否编译 .NET（Mono）版本：module_mono_enabled=yes + 生成 GodotSharp。</summary>
    public bool BuildDotNet { get; set; }
    /// <summary>是否同时编译导出模板 template_debug / template_release。</summary>
    public bool BuildTemplateDebug { get; set; }
    public bool BuildTemplateRelease { get; set; }

    /// <summary>星标（默认启动）版本的 Id；null 表示未设置，同一时间只允许一个。</summary>
    public string? DefaultVersionId { get; set; }
}
