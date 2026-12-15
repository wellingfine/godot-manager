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
    public bool DeleteArchiveAfterInstall { get; set; }
    public bool ShowStable { get; set; } = true;
    public bool ShowRc { get; set; } = true;
    public bool ShowBeta { get; set; } = true;
    public bool ShowDev { get; set; }
    public bool ShowAlpha { get; set; }
    public int TempFileRetentionDays { get; set; } = 30;
    public int CacheExpirationDays { get; set; } = 2;
    public int RefreshCooldownSeconds { get; set; } = 30;
    public List<InstalledVersion> Installed { get; set; } = new();

    // 源码编译（第一阶段：只编编辑器）。旧配置缺少这些字段时保持下面的默认值。
    public string BuildSourceDirectory { get; set; } = Path.Combine(DataDirectory, "src");
    public string BuildLogDirectory { get; set; } = Path.Combine(DataDirectory, "logs");
    public string BuildTag { get; set; } = string.Empty;
    public int BuildJobs { get; set; } = 4;
    public List<string> BuildModuleDirectories { get; set; } = new();

    /// <summary>星标（默认启动）版本的 Id；null 表示未设置，同一时间只允许一个。</summary>
    public string? DefaultVersionId { get; set; }
}
