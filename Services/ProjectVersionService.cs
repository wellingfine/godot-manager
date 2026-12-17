using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using GodotManager.Models;

namespace GodotManager.Services;

/// <summary>
/// 从 Godot 项目目录自动识别引擎版本：优先读 *.csproj 的 Godot.NET.Sdk 版本，
/// 其次读 project.godot 的 config/features（Godot 4 会写入形如 "4.4" 的版本）。
/// 识别到的版本再与已安装版本匹配：先按完整数字版本精确匹配，再按「主.次」匹配。
/// </summary>
public static class ProjectVersionService
{
    // <Project Sdk="Godot.NET.Sdk/4.4.1">，捕获整串 SDK 声明（Godot.NET.Sdk/4.8.0-custom）
    private static readonly Regex SdkVersionRegex = new(
        @"Godot\.NET\.Sdk\s*/\s*(?<v>\d+(?:\.\d+){1,2}[A-Za-z0-9.\-]*)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // <PackageReference Include="Godot.NET.Sdk" Version="4.4.1" />
    private static readonly Regex PackageVersionRegex = new(
        @"PackageReference[^>]*Include\s*=\s*""Godot\.NET\.Sdk""[^>]*Version\s*=\s*""(?<v>\d+(?:\.\d+){1,2}[A-Za-z0-9.\-]*)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // config/features=PackedStringArray("4.4", "C#", ...)
    private static readonly Regex FeaturesVersionRegex = new(
        @"config/features\s*=\s*PackedStringArray\(\s*""(?<v>\d+(?:\.\d+){1,2})""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// 返回从项目目录识别到的版本显示串：csproj 优先，返回 SDK 声明本身
    /// （如 Godot.NET.Sdk/4.8.0-custom）；没有 csproj 时返回 project.godot 的版本（如 4.8）。
    /// </summary>
    public static string? DetectVersionHint(string projectDirectory)
    {
        if (string.IsNullOrWhiteSpace(projectDirectory) || !Directory.Exists(projectDirectory))
        {
            return null;
        }

        try
        {
            foreach (var csproj in Directory.EnumerateFiles(projectDirectory, "*.csproj",
                         SearchOption.TopDirectoryOnly))
            {
                var text = File.ReadAllText(csproj);
                var match = SdkVersionRegex.Match(text);
                if (match.Success)
                {
                    return $"Godot.NET.Sdk/{match.Groups["v"].Value.Trim()}";
                }

                match = PackageVersionRegex.Match(text);
                if (match.Success)
                {
                    return $"Godot.NET.Sdk/{match.Groups["v"].Value.Trim()}";
                }
            }
        }
        catch (Exception)
        {
            // 读不到 csproj 时继续尝试 project.godot。
        }

        try
        {
            var projectFile = Path.Combine(projectDirectory, "project.godot");
            if (File.Exists(projectFile))
            {
                var match = FeaturesVersionRegex.Match(File.ReadAllText(projectFile));
                if (match.Success)
                {
                    return match.Groups["v"].Value.Trim();
                }
            }
        }
        catch (Exception)
        {
            // 读不到 project.godot 时按未识别处理。
        }

        return null;
    }

    /// <summary>
    /// 把识别到的版本与已安装版本匹配：先按版本名（自编译 custom 等）精确匹配，
    /// 再按完整数字段匹配，最后按主.次匹配。
    /// </summary>
    public static InstalledVersion? MatchInstalled(string? hint, IEnumerable<InstalledVersion> installed)
    {
        if (string.IsNullOrWhiteSpace(hint))
        {
            return null;
        }

        // 识别串可能是 "Godot.NET.Sdk/4.8.0-custom"，取斜杠后的版本部分参与匹配。
        var trimmed = hint.Trim();
        var slash = trimmed.LastIndexOf('/');
        var versionHint = (slash >= 0 ? trimmed[(slash + 1)..] : trimmed).Trim();
        var candidates = installed.ToList();

        // 1. 版本名精确匹配：4.8.0-custom 能命中自编译的 DisplayName / CustomName。
        var byName = candidates.FirstOrDefault(version =>
            string.Equals(version.DisplayName, versionHint, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(version.CustomName, versionHint, StringComparison.OrdinalIgnoreCase) ||
            string.Equals($"{version.Version}-{version.Flavor}", versionHint,
                StringComparison.OrdinalIgnoreCase));
        if (byName is not null)
        {
            return byName;
        }

        var parts = ParseNumbers(versionHint);
        if (parts.Length < 2)
        {
            return null;
        }

        // 2. 按数字段精确匹配（4.8.0 对 Version=4.8.0；4.8 对 Version=4.8.0 也成立）。
        var exact = candidates.FirstOrDefault(version =>
        {
            var versionParts = ParseNumbers(version.Version);
            return versionParts.Length >= parts.Length &&
                   parts.SequenceEqual(versionParts.Take(parts.Length));
        });
        if (exact is not null)
        {
            return exact;
        }

        // 3. 再按主.次匹配（4.4 对 4.4.1-stable）。
        return candidates.FirstOrDefault(version =>
        {
            var versionParts = ParseNumbers(version.Version);
            return versionParts.Length >= 2 &&
                   parts[0] == versionParts[0] && parts[1] == versionParts[1];
        });
    }

    /// <summary>识别项目目录并直接返回匹配到的已安装版本。</summary>
    public static InstalledVersion? DetectAndMatch(string projectDirectory,
        IEnumerable<InstalledVersion> installed) =>
        MatchInstalled(DetectVersionHint(projectDirectory), installed);

    private static int[] ParseNumbers(string version)
    {
        // 从 "4.8.0-custom" 这类字符串里只取前面的数字段。
        var match = Regex.Match(version, @"\d+(?:\.\d+)*");
        if (!match.Success)
        {
            return Array.Empty<int>();
        }

        return match.Value.Split('.')
            .Select(part => int.TryParse(part, out var value) ? value : -1)
            .Where(value => value >= 0)
            .ToArray();
    }
}
