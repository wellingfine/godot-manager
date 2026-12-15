using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    /// <summary>用于运行 build_assemblies.py 的 Python；未找到 SCons 时可能为空。</summary>
    public string PythonFileName { get; init; } = string.Empty;
    /// <summary>Windows 上只找到 MinGW 时需要 use_mingw=yes。</summary>
    public bool UseMingw { get; init; }
    /// <summary>从 VS 的 vcvars64.bat 捕获的环境（INCLUDE / LIB / PATH 等），供 SCons 使用。</summary>
    public IReadOnlyDictionary<string, string>? EnvironmentOverrides { get; init; }
}

/// <summary>
/// 只检测系统里已装好的构建工具，不自动安装：python / SCons / C++ 编译器（git 仅展示，源码由用户手动配置）。
/// 检测是同步阻塞调用（最多几秒），调用方应放在 Task.Run 里。
/// </summary>
public static class ToolchainService
{
    public static ToolchainStatus Detect()
    {
        var items = new List<ToolInfo>();
        var missing = new List<string>();

        // 源码由用户手动配置，git 不再是编译前置条件，只作为信息项展示。
        var git = Probe("git", "--version");
        items.Add(MakeItem("git", git.Found, git.Version));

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

        var (compilerFound, compilerVersion, useMingw, environment) = DetectCompiler();
        AddProbe(items, missing, "C++ compiler", (compilerFound, compilerVersion));

        var ready = missing.Count == 0;
        return new ToolchainStatus
        {
            Items = items,
            IsReady = ready,
            MissingNames = string.Join(", ", missing),
            SconsFileName = sconsFileName,
            SconsPrefixArgs = sconsPrefix,
            PythonFileName = python,
            UseMingw = useMingw,
            EnvironmentOverrides = environment
        };
    }

    private static (bool Found, string Version, bool UseMingw, IReadOnlyDictionary<string, string>? Environment)
        DetectCompiler()
    {
        if (OperatingSystem.IsWindows())
        {
            var msvc = Probe("cl", "");
            if (!msvc.Found)
            {
                // cl.exe 默认不在 PATH（除非从 VS 开发者命令行启动），按 VS 安装目录兜底查找。
                var installedCl = FindMsvcCompiler(out var vcvars);
                if (installedCl is not null)
                {
                    msvc = Probe(installedCl, "");
                    if (msvc.Found && vcvars is not null)
                    {
                        return (true, msvc.Version, false, CaptureMsvcEnvironment(vcvars));
                    }
                }
            }

            if (msvc.Found)
            {
                return (true, msvc.Version, false, null);
            }

            var mingw = Probe("g++", "--version");
            return (mingw.Found, mingw.Version, mingw.Found, null);
        }

        foreach (var candidate in new[] { "c++", "g++", "clang++" })
        {
            var probe = Probe(candidate, "--version");
            if (probe.Found)
            {
                return (true, probe.Version, false, null);
            }
        }

        return (false, string.Empty, false, null);
    }

    /// <summary>用 vswhere / 已知安装目录找 MSVC 的 cl.exe 与 vcvars64.bat。</summary>
    private static string? FindMsvcCompiler(out string? vcvars)
    {
        vcvars = null;
        var installs = new List<string>();

        try
        {
            var programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)")
                                  ?? @"C:\Program Files (x86)";
            var vswhere = Path.Combine(programFilesX86, "Microsoft Visual Studio",
                "Installer", "vswhere.exe");
            if (File.Exists(vswhere))
            {
                var result = Probe(vswhere, "-latest", "-products", "*",
                    "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64",
                    "-property", "installationPath");
                if (result.Found && Directory.Exists(result.Version))
                {
                    installs.Add(result.Version);
                }
            }
        }
        catch (Exception)
        {
            // vswhere 不可用或执行失败时继续按目录扫描。
        }

        foreach (var variable in new[] { "ProgramFiles", "ProgramFiles(x86)" })
        {
            var root = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrEmpty(root))
            {
                continue;
            }

            var vsRoot = Path.Combine(root, "Microsoft Visual Studio");
            if (!Directory.Exists(vsRoot))
            {
                continue;
            }

            try
            {
                foreach (var edition in Directory.EnumerateDirectories(vsRoot))
                {
                    installs.AddRange(Directory.EnumerateDirectories(edition));
                }
            }
            catch (Exception)
            {
                // 权限 / IO 异常时跳过该目录。
            }
        }

        foreach (var install in installs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var msvcRoot = Path.Combine(install, "VC", "Tools", "MSVC");
            if (!Directory.Exists(msvcRoot))
            {
                continue;
            }

            List<string> toolsets;
            try
            {
                toolsets = Directory.EnumerateDirectories(msvcRoot)
                    .OrderByDescending(path => path, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception)
            {
                continue;
            }

            foreach (var toolset in toolsets)
            {
                foreach (var relative in new[]
                         {
                             Path.Combine("bin", "Hostx64", "x64", "cl.exe"),
                             Path.Combine("bin", "amd64", "cl.exe")
                         })
                {
                    var cl = Path.Combine(toolset, relative);
                    if (!File.Exists(cl))
                    {
                        continue;
                    }

                    var vcvarsPath = Path.Combine(install, "VC", "Auxiliary", "Build", "vcvars64.bat");
                    vcvars = File.Exists(vcvarsPath) ? vcvarsPath : null;
                    return cl;
                }
            }
        }

        return null;
    }

    /// <summary>执行 vcvars64.bat 后抓取 set 输出，作为 SCons 进程的环境变量。</summary>
    private static IReadOnlyDictionary<string, string>? CaptureMsvcEnvironment(string vcvars)
    {
        try
        {
            var startInfo = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            startInfo.WorkingDirectory = Path.GetDirectoryName(vcvars) ?? string.Empty;
            startInfo.ArgumentList.Add("/c");
            startInfo.ArgumentList.Add("vcvars64.bat >nul 2>&1 && set");

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            var output = process.StandardOutput.ReadToEndAsync();
            process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception)
                {
                }

                return null;
            }

            var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in output.GetAwaiter().GetResult().Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var separator = line.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                environment[line[..separator]] = line[(separator + 1)..];
            }

            return environment.Count > 0 ? environment : null;
        }
        catch (Exception)
        {
            return null;
        }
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
        return new ToolInfo { Name = name, Found = found, Display = display, Version = version };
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
