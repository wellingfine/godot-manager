using System;
using System.Runtime.InteropServices;

namespace GodotManager.Services;

/// <summary>
/// 检测本机 CPU 物理核数。Windows 通过 GetLogicalProcessorInformationEx(RelationProcessorCore)
/// 统计物理核；非 Windows 或调用失败时退回逻辑处理器数。
/// </summary>
public static class CpuService
{
    private const int RelationProcessorCore = 0;

    public static int PhysicalCoreCount
    {
        get
        {
            if (OperatingSystem.IsWindows())
            {
                var count = CountPhysicalCoresWindows();
                if (count > 0)
                {
                    return count;
                }
            }

            return Math.Max(1, Environment.ProcessorCount);
        }
    }

    private static int CountPhysicalCoresWindows()
    {
        uint length = 0;
        GetLogicalProcessorInformationEx(RelationProcessorCore, IntPtr.Zero, ref length);
        if (length == 0)
        {
            return 0;
        }

        var buffer = Marshal.AllocHGlobal((int)length);
        try
        {
            if (!GetLogicalProcessorInformationEx(RelationProcessorCore, buffer, ref length))
            {
                return 0;
            }

            var count = 0;
            var offset = 0;
            while (offset + 8 <= length)
            {
                var relationship = Marshal.ReadInt32(buffer, offset);
                var size = (uint)Marshal.ReadInt32(buffer, offset + 4);
                if (size == 0)
                {
                    break;
                }

                if (relationship == RelationProcessorCore)
                {
                    count++;
                }

                offset += (int)size;
            }

            return count;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int relationshipType, IntPtr buffer,
        ref uint returnLength);
}
