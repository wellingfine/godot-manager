using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GodotManager.Models;

namespace GodotManager.Services;

/// <summary>
/// 内置自定义 C++ 模块（modules 下的 config.py + SCsub）的校验，以及编译前后与源码 modules 目录的链接管理。
/// 模块目录放在源码树外：编译前链接进 &lt;源码&gt;/modules/&lt;模块名&gt;，编译结束（含失败 / 取消）后只清理本次创建的链接。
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

    /// <summary>
    /// 把模块链接进源码的 modules 目录，返回本次新建的链接路径（供编译后清理）。
    /// 已存在且指向同一目录的链接会复用但不清理；指向别处或真实目录则报错，绝不覆盖用户文件。
    /// </summary>
    public static async Task<IReadOnlyList<string>> LinkAsync(string sourceDirectory,
        IReadOnlyList<ModuleProject> modules, string? logPath, IProgress<string>? log,
        CancellationToken cancellationToken)
    {
        var modulesDirectory = Path.Combine(sourceDirectory, "modules");
        if (!Directory.Exists(modulesDirectory))
        {
            throw new InvalidOperationException($"源码目录中未找到 modules 目录：{modulesDirectory}");
        }

        var created = new List<string>();
        try
        {
            foreach (var module in modules.Where(module => module.IsValid))
            {
                var link = Path.GetFullPath(Path.Combine(modulesDirectory, module.Name));
                if (File.Exists(link) || Directory.Exists(link))
                {
                    if (IsLink(link) && PathsEqual(ResolveTarget(link), module.Path))
                    {
                        log?.Report($"[module] 复用已有链接：{link}");
                        continue;
                    }

                    throw new InvalidOperationException(
                        $"modules 下已存在同名条目，无法链接模块 {module.Name}：{link}");
                }

                await CreateLinkAsync(link, module.Path, logPath, log, cancellationToken);
                created.Add(link);
                log?.Report($"[module] 已链接 {module.Name} -> {module.Path}");
            }

            return created;
        }
        catch
        {
            // 中途失败时回滚已建的链接，避免污染源码工作树。
            RemoveLinks(created, log);
            throw;
        }
    }

    /// <summary>清理本次创建的链接；只删链接本身，不删链接指向的模块目录或源码目录。</summary>
    public static void RemoveLinks(IEnumerable<string> links, IProgress<string>? log)
    {
        foreach (var link in links)
        {
            try
            {
                if (!Directory.Exists(link) || !IsLink(link))
                {
                    continue;
                }

                Directory.Delete(link);
                log?.Report($"[module] 已清理链接：{link}");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                log?.Report($"[module] 清理链接失败：{link}（{exception.Message}）");
            }
        }
    }

    private static async Task CreateLinkAsync(string link, string target, string? logPath,
        IProgress<string>? log, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        try
        {
            Directory.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            // Windows 普通账户默认不能创建符号链接，退回无需管理员权限的目录联接（junction）。
            var arguments = new[] { "/c", "mklink", "/J", link, target };
            var exitCode = await ProcessRunner.RunAsync("cmd.exe", arguments,
                Path.GetDirectoryName(link), logPath, log, cancellationToken);
            if (exitCode != 0 || !Directory.Exists(link))
            {
                throw new InvalidOperationException($"创建模块链接失败（mklink 退出码 {exitCode}）：{link}");
            }
        }
    }

    private static bool IsLink(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static string? ResolveTarget(string path)
    {
        try
        {
            return Directory.ResolveLinkTarget(path, returnFinalTarget: false)?.FullName;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool PathsEqual(string? left, string right) =>
        left is not null && string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
            StringComparison.OrdinalIgnoreCase);
}
