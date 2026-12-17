namespace GodotManager.Models;

/// <summary>项目目录的持久化记录：路径 + 添加时选中的已安装版本 Id。</summary>
public sealed class ProjectRecord
{
    public string Path { get; set; } = string.Empty;
    public string VersionId { get; set; } = string.Empty;
}
