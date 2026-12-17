using System.Collections.Generic;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GodotManager.Models;

/// <summary>用户添加的一个 Godot 项目目录（含 project.godot），双击时用选中的已安装版本打开。</summary>
public sealed class GodotProject : ObservableObject
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool IsValid { get; set; }
    public List<string> Issues { get; set; } = new();
    /// <summary>添加时绑定的已安装版本 Id；打开项目时优先用它，找不到再回退到直达版本。</summary>
    public string VersionId { get; set; } = string.Empty;
    /// <summary>标题旁显示的版本：优先项目文件里识别到的 SDK/版本串（如 Godot.NET.Sdk/4.8.0-custom），否则用绑定的已安装版本名。</summary>
    [JsonIgnore]
    public string DisplayVersion => !string.IsNullOrEmpty(DetectedVersion)
        ? DetectedVersion
        : VersionName;

    [JsonIgnore]
    public bool HasDisplayVersion => !string.IsNullOrEmpty(DisplayVersion);

    private string _versionName = string.Empty;

    public string VersionName
    {
        get => _versionName;
        set
        {
            if (SetProperty(ref _versionName, value))
            {
                OnPropertyChanged(nameof(DisplayVersion));
                OnPropertyChanged(nameof(HasDisplayVersion));
            }
        }
    }

    /// <summary>从 project.godot / csproj 自动识别到的引擎版本提示。</summary>
    [JsonIgnore]
    public string DetectedVersion
    {
        get => _detectedVersion;
        set
        {
            if (SetProperty(ref _detectedVersion, value))
            {
                OnPropertyChanged(nameof(DisplayVersion));
                OnPropertyChanged(nameof(HasDisplayVersion));
            }
        }
    }
    private string _detectedVersion = string.Empty;

    private string _statusText = string.Empty;

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }

    /// <summary>当前是否有本管理器启动的编辑器进程在运行；决定列表是否显示绿色。</summary>
    [JsonIgnore]
    public bool IsOpen
    {
        get => _isOpen;
        set => SetProperty(ref _isOpen, value);
    }
    private bool _isOpen;
}
