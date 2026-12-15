using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using GodotManager.Models;

namespace GodotManager.Services;

public static class InstallService
{
    public const string DownloadsDirectoryName = "downloads";
    /// <summary>旧版本自编译产物的存放目录，仅用于扫描时跳过；新产物直接装到 InstallDirectory 根目录。</summary>
    public const string BuildsDirectoryName = "builds";

    // 同时匹配官方可执行文件名与版本目录名（目录名不带 .exe），platform 组用于反推目标系统。
    // flavor 允许点号，以便识别 4.8-custom.stable 这类自定义命名的自编译版本。
    private static readonly Regex GodotNameRegex = new(
        @"^Godot_v(?<version>\d+(?:\.\d+)*)-(?<flavor>[a-z][a-z0-9.]*)(?<mono>_mono)?_" +
        @"(?<platform>win(?:32|64)(?:\.exe)?|linux\.[a-z0-9_]+|macos\.universal)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    // 自编译产物固定前缀：GodotSource-<自定义版本名>[_mono]_<平台>
    private static readonly Regex SourceNameRegex = new(
        @"^GodotSource-(?<name>.+?)(?<mono>_mono)?_" +
        @"(?<platform>win(?:32|64)(?:\.exe)?|linux\.[a-z0-9_]+|macos\.universal)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static bool MatchesGodotName(string name) =>
        GodotNameRegex.IsMatch(name) || SourceNameRegex.IsMatch(name);

    private static Match? MatchName(string name)
    {
        var match = GodotNameRegex.Match(name);
        if (match.Success)
        {
            return match;
        }

        match = SourceNameRegex.Match(name);
        return match.Success ? match : null;
    }

    public static string GetDownloadsDirectory(string installRoot) =>
        Path.Combine(installRoot, DownloadsDirectoryName);

    public static string GetTempZipPath(string installRoot, GodotRelease release, bool mono,
        ShellPlatform platform)
    {
        var name = PlatformService.GetArchiveName(release, mono, platform);
        return Path.Combine(GetDownloadsDirectory(installRoot), Sanitize(name));
    }

    public static InstalledVersion Install(string zipPath, GodotRelease release, bool mono, string installRoot,
        ShellPlatform platform)
    {
        using var archive = ZipFile.OpenRead(zipPath);
        var main = FindMainExecutable(archive.Entries, mono, platform)
            ?? throw new InvalidOperationException("压缩包中未找到 Godot 可执行文件。");

        // 目录名沿用官方包命名（如 Godot_v4.4.1-stable_mono_win64），不再自己拼版本号。
        var directory = Path.Combine(installRoot,
            Sanitize(PlatformService.GetInstallDirectoryName(release, mono, platform)));
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }

        Directory.CreateDirectory(directory);
        ExtractFlattened(archive, directory, main, platform);

        var executable = FindExecutable(directory, mono, platform)
            ?? throw new InvalidOperationException("压缩包中未找到 Godot 可执行文件。");
        EnsureExecutable(executable);

        return new InstalledVersion
        {
            Id = PlatformService.GetInstalledId(release, mono, platform),
            Version = release.Version,
            Flavor = release.Flavor,
            IsMono = mono,
            Platform = platform.ToString(),
            ExecutablePath = executable,
            InstallDirectory = directory,
            InstalledAt = DateTime.Now
        };
    }

    /// <summary>
    /// 把源码编译出的编辑器二进制按用户指定的版本名复制到安装目录根目录（与官网预编译包并列），
    /// 目录 / 文件名统一使用 GodotSource-&lt;自定义名&gt;[_mono]_&lt;平台&gt;，使 Scan 下次启动仍能识别并直接启动。
    /// Windows 需要 .exe 后缀；Unix 补执行权限。源码目录与日志目录都不动。
    /// </summary>
    public static InstalledVersion InstallSourceBuild(string binaryPath, string versionName,
        string installRoot, ShellPlatform platform, IReadOnlyList<string> modules,
        bool isMono = false, string? godotSharpDirectory = null)
    {
        var (version, flavor) = SourceService.ParseVersionName(versionName);
        var name = Sanitize(PlatformService.GetSourceDirectoryName(versionName, isMono, platform));
        var directory = Path.Combine(installRoot, name);
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }

        Directory.CreateDirectory(directory);
        var executable = Path.Combine(directory,
            name + (platform == ShellPlatform.Windows ? ".exe" : string.Empty));
        File.Copy(binaryPath, executable, overwrite: true);
        EnsureExecutable(executable);

        if (isMono && !string.IsNullOrWhiteSpace(godotSharpDirectory) &&
            Directory.Exists(godotSharpDirectory))
        {
            CopyDirectory(godotSharpDirectory, Path.Combine(directory, "GodotSharp"));
        }

        return new InstalledVersion
        {
            // 与官网预编译包区分，避免 DefaultVersionId 与重复判断撞车。
            Id = $"{versionName}{(isMono ? "-mono" : string.Empty)}-src-{platform.ToString().ToLowerInvariant()}",
            Version = version,
            Flavor = flavor,
            IsMono = isMono,
            Platform = platform.ToString(),
            ExecutablePath = executable,
            InstallDirectory = directory,
            InstalledAt = DateTime.Now,
            Source = VersionSource.SourceBuild,
            Modules = modules.ToList(),
            CustomName = versionName
        };
    }

    /// <summary>
    /// 扫描安装目录中已存在的 Godot（包括手动下载解压的版本）。
    /// 从版本目录名 / 可执行文件名的平台后缀反推目标系统，因此同一目录下混合安装的多个平台都能识别。
    /// </summary>
    public static IReadOnlyList<InstalledVersion> Scan(string installRoot)
    {
        var result = new List<InstalledVersion>();
        if (!Directory.Exists(installRoot))
        {
            return result;
        }

        List<string> directories;
        List<string> rootFiles;
        try
        {
            directories = Directory.EnumerateDirectories(installRoot).ToList();
            rootFiles = Directory.EnumerateFiles(installRoot, "*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (IOException)
        {
            return result;
        }
        catch (UnauthorizedAccessException)
        {
            return result;
        }

        foreach (var directory in directories)
        {
            var directoryName = Path.GetFileName(directory);
            if (string.Equals(directoryName, DownloadsDirectoryName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(directoryName, BuildsDirectoryName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var name = directoryName;
            var match = MatchName(name);
            if (match is not null)
            {
                var platform = PlatformService.FromSuffix(match.Groups["platform"].Value);
                var executable = FindGodotExecutable(directory, platform);
                var record = executable is null
                    ? null
                    : CreateScannedRecord(name, executable, directory, platform);
                if (record is not null)
                {
                    result.Add(record);
                }
            }
            else
            {
                // 手动解压或旧版命名：依次按三种平台在目录内找可执行文件。
                foreach (var platform in PlatformService.All)
                {
                    var executable = FindGodotExecutable(directory, platform);
                    if (executable is null)
                    {
                        continue;
                    }

                    var executableName = Path.GetFileName(executable);
                    var record = MatchName(executableName) is not null
                        ? CreateScannedRecord(executableName, executable, directory, platform)
                        : null;
                    if (record is not null)
                    {
                        result.Add(record);
                    }
                    break;
                }
            }
        }

        foreach (var file in rootFiles)
        {
            var name = Path.GetFileName(file);
            var match = MatchName(name);
            if (match is null || name.Contains("console", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var platform = PlatformService.FromSuffix(match.Groups["platform"].Value);
            var record = CreateScannedRecord(name, file, installRoot, platform);
            if (record is not null)
            {
                result.Add(record);
            }
        }

        return result;
    }

    /// <summary>
    /// 清理 downloads 目录中超过保留天数的安装包，返回删除数量。
    /// </summary>
    public static int CleanupExpiredDownloads(string installRoot, int retentionDays)
    {
        var directory = GetDownloadsDirectory(installRoot);
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        var threshold = DateTime.UtcNow.AddDays(-Math.Max(1, retentionDays));
        var removed = 0;

        List<string> files;
        try
        {
            files = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }

        foreach (var file in files)
        {
            var extension = Path.GetExtension(file);
            if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) &&
                !extension.Equals(".part", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (File.GetLastWriteTimeUtc(file) >= threshold)
                {
                    continue;
                }

                File.Delete(file);
                removed++;
            }
            catch (IOException)
            {
                // 文件被占用时跳过，下次启动再清理。
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return removed;
    }

    private static string? FindGodotExecutable(string directory, ShellPlatform platform)
    {
        try
        {
            if (platform == ShellPlatform.Mac)
            {
                return Directory.EnumerateFiles(directory, "Godot", SearchOption.AllDirectories)
                    .FirstOrDefault(path => path.Replace('\\', '/')
                        .EndsWith("/Contents/MacOS/Godot", StringComparison.OrdinalIgnoreCase));
            }

            return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Where(path => !Path.GetFileName(path).Contains("console", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(path => MatchesGodotName(Path.GetFileName(path)));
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

    private static InstalledVersion? CreateScannedRecord(string name, string executable, string directory,
        ShellPlatform platform)
    {
        var sourceMatch = SourceNameRegex.Match(name);
        if (sourceMatch.Success)
        {
            var customName = sourceMatch.Groups["name"].Value;
            var sourceMono = sourceMatch.Groups["mono"].Success;
            var (sourceVersion, sourceFlavor) = SourceService.ParseVersionName(customName);
            return new InstalledVersion
            {
                Id = $"{customName}{(sourceMono ? "-mono" : string.Empty)}-src-" +
                     platform.ToString().ToLowerInvariant(),
                Version = sourceVersion,
                Flavor = sourceFlavor,
                IsMono = sourceMono,
                Platform = platform.ToString(),
                ExecutablePath = executable,
                InstallDirectory = directory,
                InstalledAt = File.GetLastWriteTime(executable),
                Source = VersionSource.SourceBuild,
                CustomName = customName
            };
        }

        var match = GodotNameRegex.Match(name);
        if (!match.Success)
        {
            return null;
        }

        var version = match.Groups["version"].Value;
        var flavor = match.Groups["flavor"].Value.ToLowerInvariant();
        var mono = match.Groups["mono"].Success;
        var platformSuffix = platform.ToString().ToLowerInvariant();

        return new InstalledVersion
        {
            Id = $"{version}-{flavor}{(mono ? "-mono" : "")}-{platformSuffix}",
            Version = version,
            Flavor = flavor,
            IsMono = mono,
            Platform = platform.ToString(),
            ExecutablePath = executable,
            InstallDirectory = directory,
            InstalledAt = File.GetLastWriteTime(executable)
        };
    }

    private static string? FindExecutable(string directory, bool mono, ShellPlatform platform)
    {
        if (platform == ShellPlatform.Mac)
        {
            return Directory.EnumerateFiles(directory, "Godot", SearchOption.AllDirectories)
                .FirstOrDefault(path => path.Replace('\\', '/')
                    .EndsWith("/Contents/MacOS/Godot", StringComparison.OrdinalIgnoreCase));
        }

        var files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Where(path => MatchesGodotName(Path.GetFileName(path)) &&
                           !Path.GetFileName(path).Contains("console", StringComparison.OrdinalIgnoreCase))
            .ToList();

        return files
                .Where(path => Path.GetFileName(path).Contains("mono", StringComparison.OrdinalIgnoreCase) == mono)
                .OrderBy(path => path.Count(character => character == Path.DirectorySeparatorChar))
                .ThenBy(path => path.Length)
                .FirstOrDefault()
            ?? files.OrderBy(path => path.Length).FirstOrDefault();
    }

    /// <summary>
    /// 官方包结构不统一：.NET 包通常带一层同名目录（如 Godot_v4.4.1-stable_mono_win64/），标准版则直接放 exe。
    /// 以主 exe 所在目录为基准剥掉这层包装，让 exe 与 GodotSharp 直接落在官方命名的版本目录下；
    /// 包内其它根级条目（README 等）仍按原路径保留。
    /// </summary>
    private static void ExtractFlattened(ZipArchive archive, string destination, ZipArchiveEntry main,
        ShellPlatform platform)
    {
        var root = Path.GetFullPath(destination).TrimEnd(
            Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var name = main.FullName.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        // macOS 必须保留 Godot.app/Contents/... 的 bundle 结构，不能剥掉外层目录。
        var prefix = platform == ShellPlatform.Mac || slash < 0 || name.StartsWith('/') ||
                     name.Split('/').Any(part => part is "." or "..")
            ? null
            : name[..(slash + 1)];

        foreach (var entry in archive.Entries)
        {
            var relative = entry.FullName.Replace('\\', '/');
            if (prefix is not null && relative.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                relative = relative[prefix.Length..];
            }

            // 目录项按文件自动创建；异常路径（绝对路径、..、盘符）一律跳过，避免写出目标目录。
            if (entry.Name.Length == 0 || relative.Length == 0 || relative.EndsWith('/') ||
                relative.Split('/').Any(part => part.Length == 0 || part is "." or ".." || part.Contains(':')))
            {
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(destination,
                relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    /// <summary>
    /// 在压缩包中定位主 exe（忽略 _console.exe），用于确定官方目录名与需要剥掉的包装目录。
    /// </summary>
    private static ZipArchiveEntry? FindMainExecutable(IReadOnlyList<ZipArchiveEntry> entries, bool mono,
        ShellPlatform platform)
    {
        if (platform == ShellPlatform.Mac)
        {
            var apps = entries
                .Where(entry => entry.FullName.EndsWith("/Contents/MacOS/Godot", StringComparison.OrdinalIgnoreCase))
                .ToList();
            return apps
                       .FirstOrDefault(entry => entry.FullName.Contains("mono", StringComparison.OrdinalIgnoreCase) == mono)
                   ?? apps.FirstOrDefault();
        }

        var executables = entries
            .Where(entry => GodotNameRegex.IsMatch(entry.Name) &&
                            !entry.Name.Contains("console", StringComparison.OrdinalIgnoreCase))
            .ToList();

        return executables
            .FirstOrDefault(entry => entry.Name.Contains("mono", StringComparison.OrdinalIgnoreCase) == mono)
            ?? executables.FirstOrDefault();
    }

    /// <summary>Godot 导出模板根目录：Windows %APPDATA%\Godot\export_templates，其它平台对应数据目录。</summary>
    public static string GetExportTemplatesRoot()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Godot", "export_templates");
        }

        if (OperatingSystem.IsMacOS())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library", "Application Support", "Godot", "export_templates");
        }

        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (string.IsNullOrWhiteSpace(dataHome))
        {
            dataHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "share");
        }

        return Path.Combine(dataHome, "godot", "export_templates");
    }

    /// <summary>
    /// 把编译出的导出模板按 Godot 约定复制到 export_templates/&lt;版本&gt;/：
    /// Windows 用 windows_debug/release_x86_64(.console).exe，Linux 用 linux_debug/release.x86_64。
    /// .NET 构建把 GodotSharp 一并复制到模板目录。
    /// </summary>
    public static string InstallExportTemplates(IReadOnlyList<TemplateBuildOutput> templates,
        string versionDirectoryName, ShellPlatform platform, bool isMono, string? godotSharpDirectory)
    {
        if (templates.Count == 0)
        {
            return string.Empty;
        }

        if (platform == ShellPlatform.Mac)
        {
            throw new InvalidOperationException("macOS 导出模板（macos.zip）暂未支持自动打包。");
        }

        var directory = Path.Combine(GetExportTemplatesRoot(), Sanitize(versionDirectoryName));
        Directory.CreateDirectory(directory);

        foreach (var template in templates)
        {
            var isDebug = string.Equals(template.Target, "template_debug", StringComparison.OrdinalIgnoreCase);
            var kind = isDebug ? "debug" : "release";
            if (platform == ShellPlatform.Windows)
            {
                var extension = Path.GetExtension(template.BinaryPath);
                if (string.IsNullOrEmpty(extension))
                {
                    extension = ".exe";
                }

                File.Copy(template.BinaryPath,
                    Path.Combine(directory, $"windows_{kind}_x86_64{extension}"), overwrite: true);
                if (!string.IsNullOrWhiteSpace(template.ConsoleBinaryPath) &&
                    File.Exists(template.ConsoleBinaryPath))
                {
                    File.Copy(template.ConsoleBinaryPath,
                        Path.Combine(directory, $"windows_{kind}_x86_64_console{extension}"), overwrite: true);
                }
            }
            else
            {
                var target = Path.Combine(directory, $"linux_{kind}.x86_64");
                File.Copy(template.BinaryPath, target, overwrite: true);
                EnsureExecutable(target);
            }
        }

        if (isMono && !string.IsNullOrWhiteSpace(godotSharpDirectory) &&
            Directory.Exists(godotSharpDirectory))
        {
            CopyDirectory(godotSharpDirectory, Path.Combine(directory, "GodotSharp"));
        }

        return directory;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static void EnsureExecutable(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var mode = File.GetUnixFileMode(path);
            File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute |
                                            UnixFileMode.OtherExecute);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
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
