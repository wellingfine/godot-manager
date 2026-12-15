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
    public string CustomModules { get; init; } = string.Empty;
}

public sealed class BuildRunResult
{
    public int ExitCode { get; init; }
    public string? BinaryPath { get; init; }
    public string LogPath { get; init; } = string.Empty;
    public bool Success => ExitCode == 0 && BinaryPath is not null;
}

/// <summary>
/// 第一阶段只编译编辑器（target=editor）。导出模板与 .NET/Mono 在后续阶段接入，
/// 但每次编译都会带上相同的 custom_modules，保证模块不会在导出时缺失。
/// </summary>
public sealed class BuildService
{
    public async Task<BuildRunResult> RunEditorAsync(BuildRequest request,
        CancellationToken cancellationToken)
    {
        var sconsPlatform = PlatformService.GetSconsPlatform(request.Platform);
        var arguments = new List<string>(request.SconsPrefixArgs)
        {
            $"platform={sconsPlatform}",
            "target=editor",
            $"-j{Math.Max(1, request.Jobs)}"
        };

        if (request.UseMingw)
        {
            arguments.Add("use_mingw=yes");
        }

        if (!string.IsNullOrWhiteSpace(request.CustomModules))
        {
            arguments.Add($"custom_modules={request.CustomModules}");
        }

        var exitCode = await ProcessRunner.RunAsync(request.SconsFileName, arguments,
            request.SourceDirectory, request.LogPath, request.Log, cancellationToken);

        var binary = exitCode == 0
            ? FindEditorBinary(request.SourceDirectory, sconsPlatform, request.Platform)
            : null;

        return new BuildRunResult
        {
            ExitCode = exitCode,
            BinaryPath = binary,
            LogPath = request.LogPath
        };
    }

    /// <summary>在源码 bin/ 下定位官方命名的编辑器可执行文件。</summary>
    private static string? FindEditorBinary(string sourceDirectory, string sconsPlatform,
        ShellPlatform platform)
    {
        var bin = Path.Combine(sourceDirectory, "bin");
        if (!Directory.Exists(bin))
        {
            return null;
        }

        var prefix = $"godot.{sconsPlatform}.editor.";
        try
        {
            return Directory.EnumerateFiles(bin)
                .Where(path => Path.GetFileName(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Where(path => platform == ShellPlatform.Windows
                    ? Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)
                    : string.IsNullOrEmpty(Path.GetExtension(path)))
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
