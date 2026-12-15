using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GodotManager.Models;

namespace GodotManager.Services;

/// <summary>
/// 校验用户手动配置的 Godot 源码目录，解析版本 tag，并生成 / 校验自编译版本名。
/// 源码由用户提前准备，本工具不再自动 clone；不会修改源码目录里的用户文件。
/// </summary>
public static class SourceService
{
    // 形如 4.4.1-stable / 4.3-beta2；分支名（master、4.x）不在第一阶段支持范围内。
    private static readonly Regex TagRegex = new(
        @"^(?<version>\d+(?:\.\d+)*)-(?<flavor>[a-z]+\d*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // 自定义版本名：数字版本 + 可选的字母后缀，如 4.8 / 4.8.custom.stable。
    private static readonly Regex VersionNameRegex = new(
        @"^\d+(?:\.\d+)*(?:\.[a-z][a-z0-9.]*)?$",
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

    /// <summary>编译前给用户的命名示例：4.8.1-stable → 4.8.1.custom.stable。</summary>
    public static string SuggestVersionName(GodotRelease release) =>
        $"{release.Version}.custom.{release.Flavor}";

    public static bool IsValidVersionName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && VersionNameRegex.IsMatch(name.Trim());

    /// <summary>
    /// 把自定义版本名拆成可用于官方式目录命名的版本与后缀：
    /// 4.8.custom.stable → (4.8, custom.stable)；纯数字版本补 custom 后缀以免撞上官方包。
    /// </summary>
    public static (string Version, string Flavor) ParseVersionName(string name)
    {
        var parts = name.Trim().Split('.');
        var firstText = Array.FindIndex(parts, part => !part.All(char.IsDigit));
        if (firstText < 0)
        {
            return (name.Trim(), "custom");
        }

        return (
            string.Join('.', parts.Take(firstText)),
            string.Join('.', parts.Skip(firstText)).ToLowerInvariant());
    }

    /// <summary>
    /// 读取源码 version.py 组成 Godot 导出模板版本目录名（如 4.8.1.stable / 4.8.stable）；
    /// 读不到时返回空串，由调用方回退到自定义版本名。
    /// </summary>
    public static string ReadEngineVersionFullConfig(string sourceDirectory)
    {
        var path = Path.Combine(sourceDirectory, "version.py");
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        try
        {
            var text = File.ReadAllText(path);
            var major = ReadVersionField(text, "major");
            var minor = ReadVersionField(text, "minor");
            var patch = ReadVersionField(text, "patch");
            var status = ReadVersionField(text, "status");
            if (major.Length == 0 || minor.Length == 0)
            {
                return string.Empty;
            }

            var version = patch.Length == 0 || patch == "0" ? $"{major}.{minor}" : $"{major}.{minor}.{patch}";
            return status.Length == 0 ? version : $"{version}.{status}";
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string ReadVersionField(string text, string key)
    {
        var match = Regex.Match(text, $@"^\s*{key}\s*=\s*""(?<value>[^""]*)""", RegexOptions.Multiline);
        if (!match.Success)
        {
            match = Regex.Match(text, $@"^\s*{key}\s*=\s*'(?<value>[^']*)'", RegexOptions.Multiline);
        }

        if (!match.Success)
        {
            match = Regex.Match(text, $@"^\s*{key}\s*=\s*(?<value>\d+)", RegexOptions.Multiline);
        }

        return match.Success ? match.Groups["value"].Value.Trim() : string.Empty;
    }

    /// <summary>源码由用户手动配置：目录必须存在且含 SConstruct，直接返回其绝对路径。</summary>
    public static string ValidateSourceDirectory(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("尚未指定 Godot 源码目录。");
        }

        var full = Path.GetFullPath(directory.Trim());
        if (!Directory.Exists(full))
        {
            throw new InvalidOperationException($"源码目录不存在：{full}");
        }

        if (!File.Exists(Path.Combine(full, "SConstruct")))
        {
            throw new InvalidOperationException($"源码目录中缺少 SConstruct：{full}");
        }

        return full;
    }
}
