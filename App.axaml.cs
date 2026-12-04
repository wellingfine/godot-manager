using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Threading;
using GodotManager.Services;

namespace GodotManager;

public partial class App : Application
{
    private static bool _darkTheme;
    private bool _isExiting;
    private TrayIcon? _trayIcon;
    private NativeMenuItem? _showWindowItem;
    private NativeMenuItem? _exitItem;

    private static readonly (string Key, string Light, string Dark)[] Palette =
    {
        ("AppBackgroundBrush", "#F3F6FC", "#141820"),
        ("SurfaceBrush", "#FFFFFF", "#1D222C"),
        ("SidePanelBrush", "#F5F8FE", "#202634"),
        ("SubtleBrush", "#F2F5FA", "#272C38"),
        ("HoverBrush", "#F7F9FE", "#252B39"),
        ("SelectedBrush", "#EAF1FE", "#27324B"),
        ("SelectedHoverBrush", "#E3ECFD", "#2E3B58"),
        ("DividerBrush", "#EDF0F6", "#2C3341"),
        ("TextBrush", "#1F2735", "#E8ECF5"),
        ("MutedTextBrush", "#78859A", "#8B95A7"),
        ("AccentBrush", "#4B6EC6", "#5C7BD6"),
        ("AccentHoverBrush", "#3E5FB2", "#6B88E0"),
        ("AccentTextBrush", "#3562C8", "#93AEFF"),
        ("AccentSoftBrush", "#E7EEFC", "#273453"),
        ("AccentBorderBrush", "#DAE4F8", "#34415F")
    };

    private static readonly (string Alias, string Source)[] LegacyAliases =
    {
        ("BrandBrush", "AccentBrush"),
        ("BrandHoverBrush", "AccentHoverBrush"),
        ("BrandSurfaceBrush", "AccentSoftBrush"),
        ("BrandBorderBrush", "AccentBorderBrush"),
        ("BrandPanelBrush", "SidePanelBrush"),
        ("ListItemHoverBrush", "HoverBrush"),
        ("ListItemSelectedBrush", "SelectedBrush"),
        ("ListItemSelectedHoverBrush", "SelectedHoverBrush")
    };

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // 其它窗口沿用的旧资源名指向同一画刷实例，主题切换时会一起变色。
        foreach (var (alias, source) in LegacyAliases)
        {
            if (Resources.TryGetValue(source, out var value))
            {
                Resources[alias] = value;
            }
        }
    }

    /// <summary>切换浅色 / 深色：Fluent 控件跟随主题变体，自定义画刷直接改颜色。</summary>
    public static void ApplyTheme(bool dark)
    {
        _darkTheme = dark;
        if (Current is App app)
        {
            app.ApplyThemeCore(dark);
        }
    }

    private void ApplyThemeCore(bool dark)
    {
        RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        foreach (var (key, light, darkColor) in Palette)
        {
            if (Resources.TryGetValue(key, out var value) && value is SolidColorBrush brush)
            {
                brush.Color = Color.Parse(dark ? darkColor : light);
            }
        }
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // 主窗口隐藏后仍要继续运行，只有托盘菜单的「退出」才会结束进程。
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var mainWindow = new MainWindow();
            mainWindow.Closing += MainWindow_Closing;
            desktop.MainWindow = mainWindow;
            CreateTrayIcon();
            // 在 UI 线程捕获 Dispatcher，后台收到「再次启动」请求时把窗口恢复并置前。
            SingleInstance.StartActivationServer(Dispatcher.UIThread, BringMainWindowToFront);
        }

        // ViewModel 构造时 Current 可能尚未就绪，这里再应用一次保存的主题。
        ApplyThemeCore(_darkTheme);
        base.OnFrameworkInitializationCompleted();
    }

    private static void BringMainWindowToFront()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop ||
            desktop.MainWindow is not { } window)
        {
            return;
        }

        if (!window.IsVisible)
        {
            window.Show();
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();

        // Windows 有前台锁定：拿到原生句柄再恢复并置前一次，确保二次启动后窗口在最前面。
        if (System.OperatingSystem.IsWindows() &&
            window.TryGetPlatformHandle()?.Handle is { } handle && handle != 0)
        {
            SingleInstance.FocusExistingWindow(handle);
        }
    }

    /// <summary>点关闭按钮只隐藏窗口，进程留在托盘继续运行；系统关机或主动退出时才真正关闭。</summary>
    private void MainWindow_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (_isExiting ||
            e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            return;
        }

        e.Cancel = true;
        if (sender is Window window)
        {
            window.Hide();
        }
    }

    private void CreateTrayIcon()
    {
        _showWindowItem = new NativeMenuItem();
        _showWindowItem.Click += (_, _) => BringMainWindowToFront();
        _exitItem = new NativeMenuItem();
        _exitItem.Click += (_, _) => ExitApplication();

        using var iconStream = AssetLoader.Open(new Uri("avares://GodotManager/Assets/Icon.png"));
        _trayIcon = new TrayIcon
        {
            Icon = new WindowIcon(new Bitmap(iconStream)),
            Menu = new NativeMenu
            {
                Items = { _showWindowItem, new NativeMenuItemSeparator(), _exitItem }
            }
        };
        _trayIcon.Clicked += (_, _) => BringMainWindowToFront();
        TrayIcon.SetIcons(this, new TrayIcons { _trayIcon });

        LocalizationService.Instance.LanguageChanged += (_, _) => ApplyTrayText();
        ApplyTrayText();
    }

    private void ApplyTrayText()
    {
        if (_trayIcon is null || _showWindowItem is null || _exitItem is null)
        {
            return;
        }

        var l = LocalizationService.Instance;
        _trayIcon.ToolTipText = l.AppTitle;
        _showWindowItem.Header = l.TrayShowWindow;
        _exitItem.Header = l.TrayExit;
    }

    private void ExitApplication()
    {
        _isExiting = true;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.TryShutdown(0);
        }
    }
}
