using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GodotManager.Models;

namespace GodotManager.Services;

/// <summary>
/// 内置自定义 C++ 模块（modules 下的 config.py + SCsub）的校验与 custom_modules 参数组装。
/// 模块目录放在 Godot 源码树外，通过 SCons 的 custom_modules 选项注入，避免污染源码工作树。
/// </summary>
public static class ModuleService
{
    private static readonly string[] RequiredFiles = { "config.py", "SCsub" };

    public static ModuleProject Create(string path)
    {
        var full = Path.GetFullPath(path);
        var project = new ModuleProject
        {
            Path = full,
            Name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        };
        RefreshStatus(project);
        return project;
    }

    /// <summary>重新校验目录并刷新状态文本（切换语言后调用）。</summary>
    public static void RefreshStatus(ModuleProject project)
    {
        project.Issues = RequiredFiles
            .Where(file => !File.Exists(Path.Combine(project.Path, file)))
            .ToList();
        project.IsValid = project.Issues.Count == 0;

        var l = LocalizationService.Instance;
        project.StatusText = project.IsValid
            ? l.T("ModuleStatusValid")
            : l.F("ModuleStatusInvalid", string.Join(", ", project.Issues));
    }

    /// <summary>生成 custom_modules 参数值：逗号分隔的绝对路径列表（无模块时返回空串）。</summary>
    public static string BuildArgument(IEnumerable<ModuleProject> modules) => string.Join(",",
        modules
            .Where(module => module.IsValid)
            .Select(module => Path.GetFullPath(module.Path)));
}
