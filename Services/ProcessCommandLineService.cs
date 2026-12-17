using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace GodotManager.Services;

/// <summary>
/// 跨平台读取指定进程的命令行。用于识别外部启动的 Godot 编辑器（命令行含 --path &lt;项目&gt; --editor）。
/// Windows 走 PEB 读取，Linux 读 /proc，macOS 调 ps。
/// </summary>
public static class ProcessCommandLineService
{
    public static string? TryGetCommandLine(int processId)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return TryGetWindowsCommandLine(processId);
            }

            if (OperatingSystem.IsLinux())
            {
                var path = $"/proc/{processId}/cmdline";
                if (!File.Exists(path))
                {
                    return null;
                }

                return File.ReadAllText(path).Replace('\0', ' ').Trim();
            }

            if (OperatingSystem.IsMacOS())
            {
                var info = new ProcessStartInfo("ps")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                info.ArgumentList.Add("-p");
                info.ArgumentList.Add(processId.ToString());
                info.ArgumentList.Add("-o");
                info.ArgumentList.Add("command=");
                using var process = Process.Start(info);
                if (process is null)
                {
                    return null;
                }

                var output = process.StandardOutput.ReadToEnd().Trim();
                return string.IsNullOrEmpty(output) ? null : output;
            }
        }
        catch (Exception)
        {
            // 读取失败时按未知处理。
        }

        return null;
    }

    private const uint ProcessQueryInformation = 0x0400;
    private const uint ProcessVmRead = 0x0010;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr process, IntPtr baseAddress,
        byte[] buffer, int size, out IntPtr bytesRead);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(IntPtr processHandle, int informationClass,
        ref ProcessBasicInformation information, int length, out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessBasicInformation
    {
        public IntPtr ExitStatus;
        public IntPtr PebBaseAddress;
        public IntPtr AffinityMask;
        public IntPtr BasePriority;
        public IntPtr UniqueProcessId;
        public IntPtr InheritedFromUniqueProcessId;
    }

    private static string? TryGetWindowsCommandLine(int processId)
    {
        var handle = OpenProcess(ProcessQueryInformation | ProcessVmRead, false, processId);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var info = new ProcessBasicInformation();
            if (NtQueryInformationProcess(handle, 0, ref info, Marshal.SizeOf<ProcessBasicInformation>(),
                    out _) != 0 || info.PebBaseAddress == IntPtr.Zero)
            {
                return null;
            }

            // 64 位进程布局：PEB + 0x20 是 ProcessParameters，RTL_USER_PROCESS_PARAMETERS + 0x70 是 CommandLine。
            var pointerSize = IntPtr.Size;
            var processParametersOffset = pointerSize == 8 ? 0x20 : 0x10;
            if (!TryReadIntPtr(handle, info.PebBaseAddress + processParametersOffset, out var processParameters) ||
                processParameters == IntPtr.Zero)
            {
                return null;
            }

            var commandLineOffset = pointerSize == 8 ? 0x70 : 0x40;
            var header = new byte[16];
            if (!ReadProcessMemory(handle, processParameters + commandLineOffset, header, header.Length,
                    out var read) || read.ToInt64() < header.Length)
            {
                return null;
            }

            var length = BitConverter.ToUInt16(header, 0);
            var buffer = pointerSize == 8
                ? new IntPtr(BitConverter.ToInt64(header, 8))
                : new IntPtr(BitConverter.ToInt32(header, 4));
            if (length == 0 || buffer == IntPtr.Zero)
            {
                return null;
            }

            var text = new byte[length];
            if (!ReadProcessMemory(handle, buffer, text, text.Length, out read) ||
                read.ToInt64() < text.Length)
            {
                return null;
            }

            return Encoding.Unicode.GetString(text);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static bool TryReadIntPtr(IntPtr process, IntPtr address, out IntPtr value)
    {
        var size = IntPtr.Size;
        var buffer = new byte[size];
        if (!ReadProcessMemory(process, address, buffer, size, out var read) || read.ToInt64() < size)
        {
            value = IntPtr.Zero;
            return false;
        }

        value = size == 8
            ? new IntPtr(BitConverter.ToInt64(buffer, 0))
            : new IntPtr(BitConverter.ToInt32(buffer, 0));
        return true;
    }
}
