using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace GodotManager.Services;

public sealed class BuildRequest
{
    public required string SconsFileName { get; init; }
    public required IReadOnlyList<string> SconsPrefixArgs { get; init; }
    public required string SourceDirectory { get; init; }
    public required string LogPath { get; init; }
    public IProgress<string>? Log { get; init; }
    public ShellPlatform Platform { get; init; }
    public int Jobs { get; init; }
    public bool UseMingw { get; init; }
    /// <summary>是否编译 .NET（Mono）版本。</summary>
    public bool DotNet { get; init; }
    /// <summary>自定义版本号后缀，作为 GODOT_VERSION_STATUS 传给 SCons 与 build_assemblies.py。</summary>
    public string? VersionStatus { get; init; }
    /// <summary>是否同时编译导出模板 template_debug / template_release。</summary>
    public bool TemplateDebug { get; init; }
    public bool TemplateRelease { get; init; }
    /// <summary>运行 build_assemblies.py 用的 Python。</summary>
    public string PythonFileName { get; init; } = string.Empty;
    /// <summary>VS vcvars 环境；未配置时使用进程继承的环境。</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }
}

public sealed class BuildRunResult
{
    public int ExitCode { get; init; }
    public string? BinaryPath { get; init; }
    /// <summary>Windows 上同一次构建产出的控制台包装 exe（按是否 .NET 匹配 .mono.console.exe / .console.exe）。</summary>
    public string? ConsoleBinaryPath { get; init; }
    public string LogPath { get; init; } = string.Empty;
    /// <summary>.NET 构建生成到 bin/ 的 GodotSharp 目录；标准构建为 null。</summary>
    public string? GodotSharpDirectory { get; init; }
    /// <summary>本次一起编译出的导出模板产物（template_debug / template_release）。</summary>
    public IReadOnlyList<TemplateBuildOutput> Templates { get; init; } = Array.Empty<TemplateBuildOutput>();
    public bool Success => ExitCode == 0 && BinaryPath is not null;
}

public sealed class TemplateBuildOutput
{
    public required string Target { get; init; }
    public required string BinaryPath { get; init; }
    public string? ConsoleBinaryPath { get; init; }
}

/// <summary>
/// 编译编辑器（target=editor），可选同时编译导出模板（template_debug / template_release）
/// 与 .NET（module_mono_enabled=yes + GodotSharp）。
/// 自定义模块由 ModuleService 在编译前链接进源码 modules 目录，不需要 custom_modules 参数。
/// </summary>
public sealed class BuildService
{
    public async Task<BuildRunResult> RunEditorAsync(BuildRequest request,
        CancellationToken cancellationToken)
    {
        var sconsPlatform = PlatformService.GetSconsPlatform(request.Platform);
        var arguments = BuildSconsArguments(request, sconsPlatform, "editor");
        var environment = BuildEnvironment(request);
        if (!string.IsNullOrWhiteSpace(request.VersionStatus))
        {
            request.Log?.Report($"[build] GODOT_VERSION_STATUS={request.VersionStatus}");
        }

        var exitCode = await ProcessRunner.RunAsync(request.SconsFileName, arguments,
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken, environment);

        var binary = exitCode == 0
            ? FindBinary(request.SourceDirectory, sconsPlatform, request.Platform, "editor",
                console: false, mono: request.DotNet)
            : null;
        var consoleBinary = binary is null
            ? null
            : FindBinary(request.SourceDirectory, sconsPlatform, request.Platform, "editor",
                console: true, mono: request.DotNet);

        string? godotSharp = null;
        if (binary is not null && request.DotNet)
        {
            await GenerateMonoAssembliesAsync(request, binary, cancellationToken);
            var generated = Path.Combine(Path.GetDirectoryName(binary) ?? string.Empty, "GodotSharp");
            if (!Directory.Exists(generated))
            {
                throw new InvalidOperationException($"未找到生成的 GodotSharp 目录：{generated}");
            }

            godotSharp = generated;
        }

        var templates = new List<TemplateBuildOutput>();
        if (binary is not null && exitCode == 0)
        {
            if (request.TemplateDebug)
            {
                templates.Add(await BuildTemplateAsync(request, sconsPlatform, "template_debug",
                    cancellationToken));
            }

            if (request.TemplateRelease)
            {
                templates.Add(await BuildTemplateAsync(request, sconsPlatform, "template_release",
                    cancellationToken));
            }
        }

        return new BuildRunResult
        {
            ExitCode = exitCode,
            BinaryPath = binary,
            ConsoleBinaryPath = consoleBinary,
            LogPath = request.LogPath,
            GodotSharpDirectory = godotSharp,
            Templates = templates
        };
    }

    /// <summary>把自定义版本状态合并到子进程环境，同时保留 VS vcvars 捕获的环境变量。</summary>
    private static IReadOnlyDictionary<string, string>? BuildEnvironment(BuildRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.VersionStatus))
        {
            return request.Environment;
        }

        var environment = request.Environment is null
            ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(request.Environment, StringComparer.OrdinalIgnoreCase);
        environment["GODOT_VERSION_STATUS"] = request.VersionStatus;
        return environment;
    }

    private static List<string> BuildSconsArguments(BuildRequest request, string sconsPlatform, string target)
    {
        var arguments = new List<string>(request.SconsPrefixArgs)
        {
            $"platform={sconsPlatform}",
            $"target={target}",
            $"-j{Math.Max(1, request.Jobs)}"
        };

        if (request.UseMingw)
        {
            arguments.Add("use_mingw=yes");
        }

        if (request.DotNet)
        {
            arguments.Add("module_mono_enabled=yes");
        }

        return arguments;
    }

    private static async Task<TemplateBuildOutput> BuildTemplateAsync(BuildRequest request,
        string sconsPlatform, string target, CancellationToken cancellationToken)
    {
        var arguments = BuildSconsArguments(request, sconsPlatform, target);
        var exitCode = await ProcessRunner.RunAsync(request.SconsFileName, arguments,
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken, BuildEnvironment(request));
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"SCons {target} 构建失败（退出码 {exitCode}）。");
        }

        var binary = FindBinary(request.SourceDirectory, sconsPlatform, request.Platform, target,
                           console: false, mono: request.DotNet)
                       ?? throw new InvalidOperationException($"未在 bin/ 找到 {target} 产物。");
        var console = FindBinary(request.SourceDirectory, sconsPlatform, request.Platform, target,
            console: true, mono: request.DotNet);
        return new TemplateBuildOutput
        {
            Target = target,
            BinaryPath = binary,
            ConsoleBinaryPath = console
        };
    }

    /// <summary>
    /// .NET 构建的后置步骤：先用编辑器生成 mono glue，注册本地 NuGet 源，
    /// 再运行 build_assemblies.py 生成 GodotSharp 并把 nupkg 推到本地源。
    /// 任一步失败会抛出异常，由上层按编译失败处理并清理模块链接。
    /// </summary>
    private static async Task GenerateMonoAssembliesAsync(BuildRequest request, string binary,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.PythonFileName))
        {
            throw new InvalidOperationException("生成 .NET 程序集需要 Python，但工具链未检测到 Python。");
        }

        var glue = Path.Combine(request.SourceDirectory, "modules", "mono", "glue");
        var environment = BuildEnvironment(request);
        request.Log?.Report("[mono] --generate-mono-glue");
        var glueExit = await ProcessRunner.RunAsync(binary,
            new[] { "--headless", "--generate-mono-glue", glue },
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken, environment);
        if (glueExit != 0)
        {
            throw new InvalidOperationException($"生成 mono glue 失败（退出码 {glueExit}）。");
        }

        var script = Path.Combine(request.SourceDirectory, "modules", "mono",
            "build_scripts", "build_assemblies.py");
        if (!File.Exists(script))
        {
            throw new InvalidOperationException($"未找到 build_assemblies.py：{script}");
        }

        var bin = Path.GetDirectoryName(binary) ?? Path.Combine(request.SourceDirectory, "bin");
        var nupkgs = Path.Combine(bin, "GodotSharp", "Tools", "nupkgs");
        Directory.CreateDirectory(nupkgs);

        await EnsureLocalNuGetSourceAsync(nupkgs, request, cancellationToken);

        request.Log?.Report("[mono] build_assemblies.py");
        var assemblyExit = await ProcessRunner.RunAsync(request.PythonFileName,
            new[]
            {
                script,
                $"--godot-output-dir={bin}",
                $"--godot-platform={PlatformService.GetSconsPlatform(request.Platform)}",
                $"--push-nupkgs-local={nupkgs}"
            },
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken, environment);
        if (assemblyExit != 0)
        {
            throw new InvalidOperationException($"生成 GodotSharp 程序集失败（退出码 {assemblyExit}）。");
        }
    }

    private const string LocalNuGetSourceName = "GodotNugetSource";

    /// <summary>
    /// 把 bin/GodotSharp/Tools/nupkgs 注册为本地 NuGet 源（一次性操作，重复执行时跳过或更新）。
    /// --push-nupkgs-local 只负责推包和清缓存，不会替你注册源。
    /// </summary>
    private static async Task EnsureLocalNuGetSourceAsync(string nupkgsDirectory, BuildRequest request,
        CancellationToken cancellationToken)
    {
        int listExit;
        string output;
        try
        {
            (listExit, output) = await ProcessRunner.RunCaptureAsync("dotnet",
                new[] { "nuget", "list", "source" },
                request.SourceDirectory, cancellationToken, request.Environment);
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException("未找到 dotnet 命令，生成 .NET 程序集需要安装 .NET SDK。");
        }

        if (listExit != 0)
        {
            throw new InvalidOperationException($"查询 NuGet 源失败（退出码 {listExit}）：{output.Trim()}");
        }

        var normalizedTarget = NormalizePath(nupkgsDirectory);
        var pathComparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var lines = output.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        if (lines.Any(line => Path.IsPathFullyQualified(line) &&
                              string.Equals(NormalizePath(line), normalizedTarget, pathComparison)))
        {
            request.Log?.Report($"[mono] 本地 NuGet 源已注册：{nupkgsDirectory}");
            return;
        }

        var hasName = lines.Any(line => line.Contains(LocalNuGetSourceName, StringComparison.OrdinalIgnoreCase));
        if (hasName)
        {
            request.Log?.Report($"[nuget] 更新源 {LocalNuGetSourceName} -> {nupkgsDirectory}");
            var (updateExit, updateOutput) = await ProcessRunner.RunCaptureAsync("dotnet",
                new[] { "nuget", "update", "source", LocalNuGetSourceName, "--source", nupkgsDirectory },
                request.SourceDirectory, cancellationToken, request.Environment);
            if (updateExit != 0)
            {
                throw new InvalidOperationException(
                    $"更新本地 NuGet 源失败（退出码 {updateExit}）：{updateOutput.Trim()}");
            }

            return;
        }

        request.Log?.Report($"[nuget] 注册本地源 {LocalNuGetSourceName} -> {nupkgsDirectory}");
        var (addExit, addOutput) = await ProcessRunner.RunCaptureAsync("dotnet",
            new[] { "nuget", "add", "source", nupkgsDirectory, "--name", LocalNuGetSourceName },
            request.SourceDirectory, cancellationToken, request.Environment);
        if (addExit != 0)
        {
            throw new InvalidOperationException(
                $"注册本地 NuGet 源失败（退出码 {addExit}）：{addOutput.Trim()}");
        }
    }

    private static string NormalizePath(string path) =>
        Path.GetFullPath(path)
            .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
            .TrimEnd(Path.DirectorySeparatorChar);

    /// <summary>
    /// 在源码 bin/ 下按 target 定位编辑器 / 导出模板可执行文件（console 版本按需查找）。
    /// mono 为 true 时只匹配带 .mono. 的产物，避免 bin/ 里残留的同名非 mono 旧二进制被误选。
    /// </summary>
    private static string? FindBinary(string sourceDirectory, string sconsPlatform, ShellPlatform platform,
        string target, bool console, bool mono)
    {
        var bin = Path.Combine(sourceDirectory, "bin");
        if (!Directory.Exists(bin))
        {
            return null;
        }

        var prefix = $"godot.{sconsPlatform}.{target}.";
        try
        {
            return Directory.EnumerateFiles(bin)
                .Where(path => Path.GetFileName(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Where(path => platform == ShellPlatform.Windows
                    ? Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)
                    : !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                .Where(path => Path.GetFileName(path).Contains("console", StringComparison.OrdinalIgnoreCase) == console)
                .Where(path => Path.GetFileName(path).Contains(".mono.", StringComparison.OrdinalIgnoreCase) == mono)
                .OrderBy(path => Path.GetFileName(path).Length)
                .FirstOrDefault();
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}
