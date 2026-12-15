using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using GodotManager.Models;

namespace GodotManager.Services;

/// <summary>一次环境检测的结果。</summary>
public sealed class ToolchainStatus
{
    public IReadOnlyList<ToolInfo> Items { get; init; } = Array.Empty<ToolInfo>();
    public bool IsReady { get; init; }
    public string MissingNames { get; init; } = string.Empty;
    /// <summary>启动 SCons 的可执行文件（python / python3 / scons）。</summary>
    public string SconsFileName { get; init; } = "scons";
    /// <summary>python 方式启动 SCons 时的前缀参数（-m SCons）。</summary>
    public IReadOnlyList<string> SconsPrefixArgs { get; init; } = Array.Empty<string>();
    /// <summary>Windows 上只找到 MinGW 时需要 use_mingw=yes。</summary>
    public bool UseMingw { get; init; }
}

/// <summary>
/// 只检测系统里已装好的构建工具，不自动安装：git / python / SCons / C++ 编译器。
/// 检测是同步阻塞调用（最多几秒），调用方应放在 Task.Run 里。
/// </summary>
public static class ToolchainService
{
    public static ToolchainStatus Detect()
    {
        var items = new List<ToolInfo>();
        var missing = new List<string>();

        AddProbe(items, missing, "git", Probe("git", "--version"));

        string python = string.Empty;
        foreach (var candidate in OperatingSystem.IsWindows()
                     ? new[] { "python" }
                     : new[] { "python3", "python" })
        {
            var pythonProbe = Probe(candidate, "--version");
            if (!pythonProbe.Found)
            {
                continue;
            }

            python = candidate;
            AddProbe(items, missing, "Python", pythonProbe);
            break;
        }

        if (python.Length == 0)
        {
            // 没有 python 时仍可用 PATH 上的 scons 脚本，Python 只作为信息项展示。
            items.Add(MakeItem("Python", false, string.Empty));
        }

        string sconsFileName = "scons";
        string[] sconsPrefix = Array.Empty<string>();
        if (python.Length > 0)
        {
            // SCons 是 Python 包，用 python -m SCons 比依赖 PATH 上的 scons 脚本更可靠。
            sconsFileName = python;
            sconsPrefix = new[] { "-m", "SCons" };
        }

        var sconsProbe = Probe(sconsFileName, sconsPrefix.Concat(new[] { "--version" }).ToArray());
        AddProbe(items, missing, "SCons", sconsProbe);

        var (compilerFound, compilerVersion, useMingw) = DetectCompiler();
        AddProbe(items, missing, "C++ compiler", (compilerFound, compilerVersion));

        var ready = missing.Count == 0;
        return new ToolchainStatus
        {
            Items = items,
            IsReady = ready,
            MissingNames = string.Join(", ", missing),
            SconsFileName = sconsFileName,
            SconsPrefixArgs = sconsPrefix,
            UseMingw = useMingw
        };
    }

    private static (bool Found, string Version, bool UseMingw) DetectCompiler()
    {
        if (OperatingSystem.IsWindows())
        {
            var msvc = Probe("cl", "");
            if (msvc.Found)
            {
                return (true, msvc.Version, false);
            }

            var mingw = Probe("g++", "--version");
            return (mingw.Found, mingw.Version, mingw.Found);
        }

        foreach (var candidate in new[] { "c++", "g++", "clang++" })
        {
            var probe = Probe(candidate, "--version");
            if (probe.Found)
            {
                return (true, probe.Version, false);
            }
        }

        return (false, string.Empty, false);
    }

    private static void AddProbe(List<ToolInfo> items, List<string> missing, string name,
        (bool Found, string Version) probe)
    {
        if (!probe.Found)
        {
            missing.Add(name);
        }

        items.Add(MakeItem(name, probe.Found, probe.Version));
    }

    private static ToolInfo MakeItem(string name, bool found, string version)
    {
        var l = LocalizationService.Instance;
        var display = found
            ? l.F("ToolFound", string.IsNullOrWhiteSpace(version) ? name : version)
            : l.T("ToolMissing");
        return new ToolInfo { Name = name, Found = found, Display = display };
    }

    /// <summary>启动进程取第一行输出作为版本信息；命令不存在或超时视为未找到。</summary>
    private static (bool Found, string Version) Probe(string fileName, params string[] arguments)
    {
        try
        {
            var startInfo = new ProcessStartInfo(fileName)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var argument in arguments)
            {
                if (!string.IsNullOrEmpty(argument))
                {
                    startInfo.ArgumentList.Add(argument);
                }
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return (false, string.Empty);
            }

            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(8000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception)
                {
                }

                return (false, string.Empty);
            }

            var combined = $"{stdout.GetAwaiter().GetResult()}\n{stderr.GetAwaiter().GetResult()}";
            var line = combined.Split('\n')
                           .Select(text => text.Trim())
                           .FirstOrDefault(text => text.Length > 0)
                       ?? string.Empty;
            // cl 无参数时会把版本打到 stderr 且退出码非 0，因此以「能否取到输出」为准。
            if (line.Length > 80)
            {
                line = line[..80];
            }

            return (line.Length > 0, line);
        }
        catch (Exception)
        {
            return (false, string.Empty);
        }
    }
}
