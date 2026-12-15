using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GodotManager.Models;

/// <summary>版本来源：官网预编译包，或本地源码编译。</summary>
public enum VersionSource
{
    Official,
    SourceBuild
}

public sealed class InstalledVersion : ObservableObject
{
    public string Id { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Flavor { get; set; } = string.Empty;
    public bool IsMono { get; set; }
    /// <summary>下载目标平台（ShellPlatform 枚举名）；空值兼容旧记录，按当前系统处理。</summary>
    public string Platform { get; set; } = string.Empty;
    public string ExecutablePath { get; set; } = string.Empty;
    public string InstallDirectory { get; set; } = string.Empty;
    public DateTime InstalledAt { get; set; }
    /// <summary>版本来源；旧记录反序列化时保持 Official。</summary>
    public VersionSource Source { get; set; } = VersionSource.Official;
    /// <summary>源码编译时一起编入的模块目录名，供后续阶段（模板 / Mono）复用。</summary>
    public List<string> Modules { get; set; } = new();
    /// <summary>自编译时用户指定的完整版本名（如 4.8.custom.stable）；空值沿用版本+类型显示。</summary>
    public string CustomName { get; set; } = string.Empty;

    private bool _isDefault;

    /// <summary>运行态星标标记，由 AppState.DefaultVersionId 同步，不写入 state.json。</summary>
    [JsonIgnore]
    public bool IsDefault
    {
        get => _isDefault;
        set => SetProperty(ref _isDefault, value);
    }

    [JsonIgnore]
    public string DisplayName => !string.IsNullOrEmpty(CustomName)
        ? CustomName
        : string.IsNullOrEmpty(Version)
            ? Id
            : string.IsNullOrEmpty(Flavor) ? Version : $"{Version}-{Flavor}";

    [JsonIgnore]
    public GodotManager.Services.ShellPlatform TargetPlatform =>
        GodotManager.Services.PlatformService.Parse(Platform);

    [JsonIgnore]
    public string PlatformText => GodotManager.Services.PlatformService.GetDisplayName(TargetPlatform);

    [JsonIgnore]
    public string TypeText => GodotManager.Services.LocalizationService.Instance.T(IsMono ? "TypeMono" : "TypeStandard");

    [JsonIgnore]
    public string InstalledAtText => InstalledAt.ToString("yyyy-MM-dd HH:mm");

    [JsonIgnore]
    public bool IsSourceBuild => Source == VersionSource.SourceBuild;

    [JsonIgnore]
    public string SourceText => IsSourceBuild
        ? GodotManager.Services.LocalizationService.Instance.T("TypeSourceBuild")
        : string.Empty;

    [JsonIgnore]
    public string DetailText => $"{TypeText} · {PlatformText} · {InstalledAtText}";
}
