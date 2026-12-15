using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using GodotManager.ViewModels;

namespace GodotManager;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainWindowViewModel(PickFolderAsync, ConfirmAsync);
    }

    private async Task<string?> PickFolderAsync(string? title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title ?? "选择 Godot 安装目录",
            AllowMultiple = false
        });

        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }

    private Task<bool> ConfirmAsync(string title, string message) =>
        new ConfirmWindow(title, message).ShowDialog<bool>(this);

    private void BuildLogText_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (AutoScrollCheck.IsChecked != true || sender is not TextBox box)
        {
            return;
        }

        foreach (var viewer in box.GetVisualDescendants().OfType<ScrollViewer>())
        {
            viewer.ScrollToEnd();
        }
    }

    // 双击闪电按钮不要冒泡到列表的「双击即启动」，否则会误开 Godot。
    private void Bolt_DoubleTapped(object? sender, TappedEventArgs e) => e.Handled = true;

    private void InstalledList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.SelectedInstalled is not null)
        {
            viewModel.LaunchCommand.Execute(viewModel.SelectedInstalled);
        }
    }

    private void SettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            _ = new SettingsWindow(viewModel).ShowDialog(this);
        }
    }
}
