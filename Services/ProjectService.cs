using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using GodotManager.Models;

namespace GodotManager.Services;

/// <summary>
/// Godot 项目目录的校验与打开：项目目录需含 project.godot；打开时以选中的已安装版本
/// 传入 --path &lt;目录&gt; --editor，让编辑器加载该项目（而非打开空编辑器）。
/// 同时负责把已打开项目的编辑器窗口切到前台，避免重复启动同一项目。
/// </summary>
public static class ProjectService
{
    private const string ProjectFile = "project.godot";

    public static GodotProject Create(string path, InstalledVersion? version)
    {
        var full = Path.GetFullPath(path);
        var project = new GodotProject
        {
            Path = full,
            Name = Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            VersionId = version?.Id ?? string.Empty,
            VersionName = version?.DisplayName ?? string.Empty
        };
        RefreshStatus(project);
        return project;
    }

    /// <summary>重新校验目录并刷新状态文本（切换语言 / 重新校验时调用）。</summary>
    public static void RefreshStatus(GodotProject project)
    {
        project.Issues = File.Exists(Path.Combine(project.Path, ProjectFile))
            ? new List<string>()
            : new List<string> { ProjectFile };
        project.IsValid = project.Issues.Count == 0;

        var l = LocalizationService.Instance;
        project.StatusText = project.IsValid
            ? l.T("ProjectStatusValid")
            : l.F("ProjectStatusInvalid", string.Join(", ", project.Issues));
    }

    /// <summary>
    /// 用指定版本以编辑器模式打开项目；返回被启动的进程（调用方据此跟踪运行状态）。
    /// 无法启动时返回 null。
    /// </summary>
    public static Process? TryOpen(GodotProject project, InstalledVersion target)
    {
        if (target.TargetPlatform != ShellService.Current || !File.Exists(target.ExecutablePath))
        {
            return null;
        }

        try
        {
            if (ShellService.Current == ShellPlatform.Mac)
            {
                var app = Directory.EnumerateDirectories(target.InstallDirectory, "*.app").FirstOrDefault();
                if (app is not null)
                {
                    var open = new ProcessStartInfo("open") { UseShellExecute = false };
                    open.ArgumentList.Add("-a");
                    open.ArgumentList.Add(app);
                    open.ArgumentList.Add("--args");
                    open.ArgumentList.Add("--path");
                    open.ArgumentList.Add(project.Path);
                    open.ArgumentList.Add("--editor");
                    return Process.Start(open);
                }
            }

            var start = new ProcessStartInfo(target.ExecutablePath)
            {
                UseShellExecute = OperatingSystem.IsWindows(),
                WorkingDirectory = Path.GetDirectoryName(target.ExecutablePath)
            };
            start.ArgumentList.Add("--path");
            start.ArgumentList.Add(project.Path);
            start.ArgumentList.Add("--editor");
            return Process.Start(start);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 扫描当前运行的 Godot 编辑器进程，返回「规范化项目目录 → 进程 Id」。
    /// 只认带 --editor 且不带 --editor-pid 的进程（后者是编辑器启动的游戏调试实例）。
    /// 同一项目多个编辑器实例时，优先取有窗口句柄的那个。
    /// </summary>
    public static IReadOnlyDictionary<string, int> FindOpenProjectEditors()
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (Exception)
        {
            return result;
        }

        foreach (var process in processes)
        {
            try
            {
                var name = process.ProcessName;
                if (!name.Contains("godot", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("manager", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var commandLine = ProcessCommandLineService.TryGetCommandLine(process.Id);
                if (commandLine is null)
                {
                    continue;
                }

                var projectPath = ParseEditorProjectPath(commandLine);
                if (projectPath is null)
                {
                    continue;
                }

                string full;
                try
                {
                    full = Path.GetFullPath(projectPath);
                }
                catch (Exception)
                {
                    continue;
                }

                if (!result.TryGetValue(full, out var existingPid))
                {
                    result[full] = process.Id;
                }
                else if (HasWindow(existingPid) == false && HasWindow(process.Id))
                {
                    result[full] = process.Id;
                }
            }
            catch (Exception)
            {
                // 进程可能在枚举期间退出，忽略即可。
            }
            finally
            {
                process.Dispose();
            }
        }

        return result;
    }

    private static bool HasWindow(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Refresh();
            return process.MainWindowHandle != IntPtr.Zero;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>从编辑器命令行里取 --path 后的项目目录；非编辑器实例返回 null。</summary>
    internal static string? ParseEditorProjectPath(string commandLine)
    {
        var tokens = Tokenize(commandLine);
        string? path = null;
        var isEditor = false;
        var hasEditorPid = false;

        for (var index = 0; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (string.Equals(token, "--editor", StringComparison.OrdinalIgnoreCase))
            {
                isEditor = true;
            }
            else if (string.Equals(token, "--editor-pid", StringComparison.OrdinalIgnoreCase))
            {
                hasEditorPid = true;
            }
            else if (string.Equals(token, "--path", StringComparison.OrdinalIgnoreCase) &&
                     index + 1 < tokens.Count)
            {
                path = tokens[index + 1];
            }
            else if (token.StartsWith("--path=", StringComparison.OrdinalIgnoreCase))
            {
                path = token["--path=".Length..];
            }
        }

        return isEditor && !hasEditorPid && !string.IsNullOrWhiteSpace(path) ? path : null;
    }

    private static List<string> Tokenize(string commandLine)
    {
        var tokens = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        foreach (var ch in commandLine)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (!inQuotes && char.IsWhiteSpace(ch))
            {
                if (current.Length > 0)
                {
                    tokens.Add(current.ToString());
                    current.Clear();
                }
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        return tokens;
    }

    /// <summary>把已打开项目的窗口切到前台；返回是否找到可聚焦的窗口。</summary>
    public static bool Focus(Process process)
    {
        try
        {
            if (process.HasExited)
            {
                return false;
            }

            // 窗口句柄可能要等编辑器初始化后才有，先刷新再取。
            process.Refresh();
            var handle = process.MainWindowHandle;
            if (handle == IntPtr.Zero)
            {
                return false;
            }

            if (OperatingSystem.IsWindows())
            {
                SingleInstance.FocusExistingWindow(handle);
            }
            else
            {
                // macOS / Linux 没有统一的置前 API；交给各平台 Process 的默认行为。
                return false;
            }

            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }
}
