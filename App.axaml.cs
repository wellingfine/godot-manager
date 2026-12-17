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
using GodotManager.ViewModels;

namespace GodotManager;

public partial class App : Application
{
    private static bool _darkTheme;
    private bool _isExiting;
    private MainWindowViewModel? _viewModel;
    private TrayIcon? _trayIcon;
    private NativeMenuItem? _headerItem;
    private NativeMenuItem? _launchDefaultItem;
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
        ("AccentBorderBrush", "#DAE4F8", "#34415F"),
        ("SuccessBrush", "#2E7D32", "#7BC67E"),
        ("WarningBrush", "#B26A00", "#F0B35A"),
        ("DangerBrush", "#C62828", "#F28B82"),
        ("DangerSoftBrush", "#FDECEC", "#3A2426")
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

    /// <summary>按设置显示或隐藏系统托盘图标；隐藏后关闭窗口会直接退出程序。</summary>
    public static void ApplyTrayVisibility(bool visible)
    {
        if (Current is App app)
        {
            app.ApplyTrayVisibilityCore(visible);
        }
    }

    private void ApplyTrayVisibilityCore(bool visible)
    {
        if (visible)
        {
            EnsureTrayIcon();
            if (_trayIcon is not null)
            {
                TrayIcon.SetIcons(this, new TrayIcons { _trayIcon });
            }
        }
        else
        {
            TrayIcon.SetIcons(this, new TrayIcons());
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
            _viewModel = mainWindow.DataContext as MainWindowViewModel;
            if (_viewModel is not null)
            {
                _viewModel.DefaultVersionChanged += (_, _) => ApplyTrayText();
            }

            ApplyTrayVisibilityCore(_viewModel?.ShowTrayIcon ?? true);
            // 在 UI 线程捕获 Dispatcher，后台收到「再次启动」请求时把窗口恢复并置前。
            SingleInstance.StartActivationServer(Dispatcher.UIThread, BringMainWindowToFront);
            // lifetime 会先 Show() 主窗口，排到下一轮再自动启动，成功后把窗口收进托盘。
            Dispatcher.UIThread.Post(() =>
            {
                if (_viewModel?.TryAutoLaunchDefault() == true && _viewModel.ShowTrayIcon)
                {
                    mainWindow.Hide();
                }
            });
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

        // 关闭托盘图标时，关窗口即退出程序，避免窗口隐藏后无法找回。
        if (_viewModel?.ShowTrayIcon != true)
        {
            _isExiting = true;
            ExitApplication();
            return;
        }

        e.Cancel = true;
        if (sender is Window window)
        {
            window.Hide();
        }
    }

    private const string BoltGlyph = "M13 2L4.5 13.5H11L10 22l8.5-11.5H12L13 2z";

    private const string WindowGlyph = "M4 4h16v14H4zM4 8h16";
    private const string ExitGlyph = "M14 4h4v16h-4M10 8l-4 4 4 4M6 12h9";

    private void EnsureTrayIcon()
    {
        if (_trayIcon is not null)
        {
            return;
        }

        var muted = Color.Parse("#78859A");
        var accent = Color.Parse("#4B6EC6");

        // 标题项只展示应用名与图标，禁用态避免误点。
        _headerItem = new NativeMenuItem { Icon = CreateAppIcon(), IsEnabled = false };
        _launchDefaultItem = new NativeMenuItem { Icon = CreateGlyphIcon(BoltGlyph, accent, false) };
        _launchDefaultItem.Click += (_, _) => _viewModel?.LaunchDefaultVersion();
        _showWindowItem = new NativeMenuItem { Icon = CreateGlyphIcon(WindowGlyph, muted, true) };
        _showWindowItem.Click += (_, _) => BringMainWindowToFront();
        _exitItem = new NativeMenuItem { Icon = CreateGlyphIcon(ExitGlyph, muted, true) };
        _exitItem.Click += (_, _) => ExitApplication();

        using var iconStream = AssetLoader.Open(new Uri("avares://GodotManager/Assets/Icon.png"));
        _trayIcon = new TrayIcon
        {
            Icon = new WindowIcon(new Bitmap(iconStream)),
            Menu = new NativeMenu
            {
                Items =
                {
                    _headerItem, new NativeMenuItemSeparator(),
                    _launchDefaultItem, _showWindowItem,
                    new NativeMenuItemSeparator(), _exitItem
                }
            }
        };
        _trayIcon.Clicked += (_, _) => BringMainWindowToFront();

        LocalizationService.Instance.LanguageChanged += (_, _) => ApplyTrayText();
        ApplyTrayText();
    }

    private static Bitmap CreateAppIcon()
    {
        using var stream = AssetLoader.Open(new Uri("avares://GodotManager/Assets/Icon.png"));
        using var source = new Bitmap(stream);
        return source.CreateScaledBitmap(new PixelSize(16, 16), BitmapInterpolationMode.HighQuality);
    }

    /// <summary>NativeMenuItem.Icon 会被转成 Image，先画成 16×16 位图避免 256px 图标撑爆菜单。</summary>
    private static Bitmap CreateGlyphIcon(string path, Color color, bool outline)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(16, 16), new Vector(1, 1));
        using var context = bitmap.CreateDrawingContext();
        var brush = new SolidColorBrush(color);
        var scale = 16.0 / 24.0;
        using (context.PushTransform(new Matrix(scale, 0, 0, scale, 0, 0)))
        {
            context.DrawGeometry(
                outline ? new SolidColorBrush(Colors.Transparent) : brush,
                outline ? new Pen(brush, 2) : null,
                StreamGeometry.Parse(path));
        }

        return bitmap;
    }

    private void ApplyTrayText()
    {
        if (_trayIcon is null || _showWindowItem is null || _exitItem is null)
        {
            return;
        }

        var l = LocalizationService.Instance;
        var defaultVersion = _viewModel?.DefaultVersion;
        if (_headerItem is not null)
        {
            _headerItem.Header = l.AppTitle;
        }

        if (_launchDefaultItem is not null)
        {
            _launchDefaultItem.IsVisible = defaultVersion is not null;
            _launchDefaultItem.IsEnabled = defaultVersion is not null;
            _launchDefaultItem.Header = defaultVersion is null
                ? l.T("TrayLaunchDefaultEmpty")
                : l.F("TrayLaunchDefault", defaultVersion.DisplayName);
        }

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
