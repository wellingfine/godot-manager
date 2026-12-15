using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GodotManager.Models;

namespace GodotManager.Services;

/// <summary>拉取 / 复用 Godot 引擎源码，并把版本 tag 解析成 GodotRelease。</summary>
public static class SourceService
{
    private const string RepositoryUrl = "https://github.com/godotengine/godot.git";

    // 形如 4.4.1-stable / 4.3-beta2；分支名（master、4.x）不在第一阶段支持范围内。
    private static readonly Regex TagRegex = new(
        @"^(?<version>\d+(?:\.\d+)*)-(?<flavor>[a-z]+\d*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static GodotRelease? ParseTag(string tag)
    {
        var match = TagRegex.Match(tag.Trim());
        if (!match.Success)
        {
            return null;
        }

        var flavor = match.Groups["flavor"].Value.ToLowerInvariant();
        return new GodotRelease
        {
            Id = tag.Trim(),
            Version = match.Groups["version"].Value,
            Flavor = flavor,
            Channel = new string(flavor.TakeWhile(char.IsLetter).ToArray())
        };
    }

    /// <summary>
    /// 源码放在 &lt;sourceRoot&gt;/&lt;tag&gt;；已有 SConstruct 的目录直接复用，不重复克隆。
    /// 目录已存在但既不是有效源码、也不为空时报错，不擅自删除用户文件。
    /// </summary>
    public static async Task<string> PrepareAsync(string tag, string sourceRoot, string? logPath,
        IProgress<string>? log, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(sourceRoot);
        var directory = Path.Combine(sourceRoot, Sanitize(tag));

        if (File.Exists(Path.Combine(directory, "SConstruct")))
        {
            log?.Report($"[source] 复用已有源码：{directory}");
            return directory;
        }

        if (Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            throw new InvalidOperationException($"源码目录已存在且非空，但不是有效 Godot 源码：{directory}");
        }

        log?.Report($"[source] git clone --depth 1 --branch {tag} {RepositoryUrl}");
        var arguments = new[]
        {
            "clone", "--depth", "1", "--branch", tag, RepositoryUrl, directory
        };
        var exitCode = await ProcessRunner.RunAsync("git", arguments, sourceRoot, logPath, log,
            cancellationToken);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"源码拉取失败（git 退出码 {exitCode}），详见编译日志。");
        }

        if (!File.Exists(Path.Combine(directory, "SConstruct")))
        {
            throw new InvalidOperationException($"源码目录中未找到 SConstruct：{directory}");
        }

        return directory;
    }

    private static string Sanitize(string value)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(invalid, '_');
        }

        return value;
    }
}
