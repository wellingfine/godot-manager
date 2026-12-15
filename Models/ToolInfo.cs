namespace GodotManager.Models;

/// <summary>一行工具链检测结果，供编译面板显示。</summary>
public sealed class ToolInfo
{
    public string Name { get; set; } = string.Empty;
    public bool Found { get; set; }
    public string Display { get; set; } = string.Empty;
}
