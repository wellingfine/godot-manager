using CommunityToolkit.Mvvm.ComponentModel;
using GodotManager.Services;

namespace GodotManager.Models;

/// <summary>并行数下拉项：值用于 -jN，标签显示为「并行 N 核」。</summary>
public sealed class BuildJobsOption : ObservableObject
{
    public int Value { get; }
    /// <summary>是否正好等于本机逻辑核数（用于在列表里标注）。</summary>
    public bool IsCpuCount { get; }

    private string _label = string.Empty;

    public string Label
    {
        get => _label;
        private set => SetProperty(ref _label, value);
    }

    public BuildJobsOption(int value, bool isCpuCount = false)
    {
        Value = value;
        IsCpuCount = isCpuCount;
        RefreshLabel();
    }

    public void RefreshLabel() => Label = LocalizationService.Instance.F(
        IsCpuCount ? "BuildJobsValueNative" : "BuildJobsValue", Value);
}
