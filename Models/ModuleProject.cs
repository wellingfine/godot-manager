using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace GodotManager.Models;

/// <summary>用户添加的一个自定义 C++ 模块目录（编译进引擎，非 GDExtension）。</summary>
public sealed class ModuleProject : ObservableObject
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool IsValid { get; set; }
    public List<string> Issues { get; set; } = new();

    private string _statusText = string.Empty;

    public string StatusText
    {
        get => _statusText;
        set => SetProperty(ref _statusText, value);
    }
}
