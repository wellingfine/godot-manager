using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace GodotManager.Services;

/// <summary>
/// 启动外部进程，逐行把 stdout / stderr 推送给 UI 并追加写入日志文件，支持取消（杀掉整个进程树）。
/// git clone 与 scons 共用，构建日志统一落盘便于失败排查。
/// </summary>
public static class ProcessRunner
{
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

    static ProcessRunner()
    {
        // 让 GBK 等代码页在 .NET 下可用（cmd.exe 等按 OEM 代码页输出的子进程）。
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static async Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments,
        string? workingDirectory, string? logPath, IProgress<string>? log, CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = CreateStartInfo(fileName, arguments, workingDirectory, environment);

        var commandLine = FormatCommand(fileName, arguments);
        log?.Report($"$ {commandLine}");

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"无法启动进程：{fileName}");
        }

        StreamWriter? writer = null;
        if (!string.IsNullOrWhiteSpace(logPath))
        {
            var directory = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            writer = new StreamWriter(logPath, append: true) { AutoFlush = true };
            writer.WriteLine($"=== {commandLine} ===");
        }

        try
        {
            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception)
                {
                    // 进程可能刚好已退出。
                }
            });

            var stdout = PumpAsync(process.StandardOutput, writer, log);
            var stderr = PumpAsync(process.StandardError, writer, log);
            await Task.WhenAll(stdout, stderr);
            await process.WaitForExitAsync(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return process.ExitCode;
        }
        finally
        {
            writer?.Dispose();
        }
    }

    /// <summary>
    /// 运行短命令并捕获合并后的 stdout / stderr，不写日志文件、不推送到 UI；
    /// 用于需要判断输出内容的查询命令（如 dotnet nuget list source）。
    /// </summary>
    public static async Task<(int ExitCode, string Output)> RunCaptureAsync(string fileName,
        IReadOnlyList<string> arguments, string? workingDirectory, CancellationToken cancellationToken,
        IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = CreateStartInfo(fileName, arguments, workingDirectory, environment);

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException($"无法启动进程：{fileName}");
        }

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception)
            {
                // 进程可能刚好已退出。
            }
        });

        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return (process.ExitCode, $"{await stdout}\n{await stderr}");
    }

    private static ProcessStartInfo CreateStartInfo(string fileName, IReadOnlyList<string> arguments,
        string? workingDirectory, IReadOnlyDictionary<string, string>? environment)
    {
        var encoding = ResolveOutputEncoding(fileName);
        var startInfo = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding
        };

        // Python（SCons / build_assemblies.py）在 Windows 重定向到管道时默认按系统代码页（GBK）输出，
        // 读取端按 UTF-8 解码会乱码；强制 Python 标准流使用 UTF-8。
        startInfo.Environment["PYTHONIOENCODING"] = "utf-8";
        if (environment is not null)
        {
            foreach (var pair in environment)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }

        foreach (var argument in arguments)
        {
            // 全部走 ArgumentList，路径含空格 / 中文也不会被拆分或注入。
            startInfo.ArgumentList.Add(argument);
        }

        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            startInfo.WorkingDirectory = workingDirectory;
        }

        return startInfo;
    }

    private static Encoding ResolveOutputEncoding(string fileName)
    {
        // cmd.exe 内置命令（mklink 等）按 OEM 代码页输出，单独按其代码页解码。
        if (OperatingSystem.IsWindows() &&
            Path.GetFileName(fileName).Equals("cmd.exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var codePage = CultureInfo.CurrentCulture.TextInfo.OEMCodePage;
                return Encoding.GetEncoding(codePage == 0 ? 936 : codePage);
            }
            catch (Exception)
            {
                // 取不到 OEM 代码页时退回 UTF-8。
            }
        }

        return Utf8NoBom;
    }

    private static string FormatCommand(string fileName, IReadOnlyList<string> arguments)
    {
        var parts = new List<string> { fileName };
        foreach (var argument in arguments)
        {
            parts.Add(argument.Contains(' ') ? $"\"{argument}\"" : argument);
        }

        return string.Join(" ", parts);
    }

    private static async Task PumpAsync(StreamReader reader, StreamWriter? writer, IProgress<string>? log)
    {
        try
        {
            string? line;
            while ((line = await reader.ReadLineAsync()) is not null)
            {
                if (writer is not null)
                {
                    lock (writer)
                    {
                        writer.WriteLine(line);
                    }
                }

                log?.Report(line);
            }
        }
        catch (IOException)
        {
            // 取消时进程被杀，流会提前关闭。
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
