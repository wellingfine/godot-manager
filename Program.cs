using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Threading;

namespace GodotManager;

class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // 系统级互斥：Mutex 随进程退出自动释放，进程崩溃也不会留下永久锁。
        using var mutex = SingleInstance.TryAcquire(out var isFirstInstance);
        if (!isFirstInstance)
        {
            // 已有实例继续运行：只通知它把窗口前置，本进程退出，不关闭任何已开的窗口。
            SingleInstance.NotifyExistingInstance();
            return;
        }

        // Initialization code. Don't use any Avalonia, third-party APIs or any
        // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
        // yet and stuff might break.
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();
}

/// <summary>单实例守护：Mutex 负责互斥，命名管道负责把「再次启动」转发给已有实例。</summary>
internal static class SingleInstance
{
    private const int AsfwAny = -1;
    private const int SwRestore = 9;

    // 名称按当前用户区分，哈希保证在 Windows 内核对象与 Unix 的 socket / shm 文件里都合法。
    private static readonly string Name = "GodotManager-" + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Environment.UserName)))[..16];

    public static Mutex TryAcquire(out bool isFirstInstance)
    {
        // Windows 用会话内命名空间；Unix 的命名 Mutex 不允许名称带反斜杠。
        var mutexName = OperatingSystem.IsWindows() ? $@"Local\{Name}" : Name;
        return new Mutex(true, mutexName, out isFirstInstance);
    }

    public static void NotifyExistingInstance()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Name, PipeDirection.Out);
            client.Connect(800);
            client.WriteByte(1);

            // 本进程是刚被唤起的前台进程，把前台权限让给已有实例，
            // 否则 Windows 可能拦截它的 SetForegroundWindow，导致窗口没被前置。
            if (OperatingSystem.IsWindows())
            {
                AllowSetForegroundWindow(AsfwAny);
            }
        }
        catch (IOException)
        {
            // 已有实例可能正在退出或还没建好管道，静默结束即可。
        }
        catch (TimeoutException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Windows 下把已有窗口从最小化恢复并置前；其它平台交给 Avalonia 的 Activate()。</summary>
    public static void FocusExistingWindow(IntPtr handle)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        ShowWindow(handle, SwRestore);
        SetForegroundWindow(handle);
    }

    /// <summary>必须在 UI 线程调用：先捕获 Dispatcher，后台线程只收请求、不直接碰 UI。</summary>
    public static void StartActivationServer(Dispatcher uiDispatcher, Action activate)
    {
        _ = Task.Run(async () =>
        {
            var failures = 0;
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(Name, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync();
                    failures = 0;
                    uiDispatcher.Post(activate);
                }
                catch (IOException)
                {
                    // 客户端异常断开或管道名暂时被占用：稍等重试，避免忙循环。
                    if (++failures >= 5)
                    {
                        return;
                    }

                    await Task.Delay(200);
                }
                catch (Exception)
                {
                    // 管道不可用时只影响「激活已有窗口」，互斥仍由 Mutex 保证。
                    return;
                }
            }
        });
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AllowSetForegroundWindow(int processId);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr handle, int command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr handle);
}
