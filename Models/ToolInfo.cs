namespace GodotManager.Models;

/// <summary>一行工具链检测结果，供编译面板显示。</summary>
public sealed class ToolInfo
{
    public string Name { get; set; } = string.Empty;
    public bool Found { get; set; }
    public string Display { get; set; } = string.Empty;
    /// <summary>探测到的原始版本文本（如 Python 3.12.4），单独显示便于核对。</summary>
    public string Version { get; set; } = string.Empty;

    public string VersionText => string.IsNullOrWhiteSpace(Version) ? string.Empty : Version;
}
