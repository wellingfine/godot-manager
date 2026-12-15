using System;
using System.Collections.Generic;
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
        var exitCode = await ProcessRunner.RunAsync(request.SconsFileName, arguments,
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken, request.Environment);

        var binary = exitCode == 0
            ? FindBinary(request.SourceDirectory, sconsPlatform, request.Platform, "editor", console: false)
            : null;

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
            LogPath = request.LogPath,
            GodotSharpDirectory = godotSharp,
            Templates = templates
        };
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
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken, request.Environment);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"SCons {target} 构建失败（退出码 {exitCode}）。");
        }

        var binary = FindBinary(request.SourceDirectory, sconsPlatform, request.Platform, target, console: false)
            ?? throw new InvalidOperationException($"未在 bin/ 找到 {target} 产物。");
        var console = FindBinary(request.SourceDirectory, sconsPlatform, request.Platform, target, console: true);
        return new TemplateBuildOutput
        {
            Target = target,
            BinaryPath = binary,
            ConsoleBinaryPath = console
        };
    }

    /// <summary>
    /// .NET 构建的后置步骤：先用编辑器生成 mono glue，再运行 build_assemblies.py 产出 GodotSharp。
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
        request.Log?.Report("[mono] --generate-mono-glue");
        var glueExit = await ProcessRunner.RunAsync(binary,
            new[] { "--headless", "--generate-mono-glue", glue },
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken, request.Environment);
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
        request.Log?.Report("[mono] build_assemblies.py");
        var assemblyExit = await ProcessRunner.RunAsync(request.PythonFileName,
            new[] { script, $"--godot-output-dir={bin}" },
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken, request.Environment);
        if (assemblyExit != 0)
        {
            throw new InvalidOperationException($"生成 GodotSharp 程序集失败（退出码 {assemblyExit}）。");
        }
    }

    /// <summary>在源码 bin/ 下按 target 定位编辑器 / 导出模板可执行文件（console 版本按需查找）。</summary>
    private static string? FindBinary(string sourceDirectory, string sconsPlatform, ShellPlatform platform,
        string target, bool console)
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
