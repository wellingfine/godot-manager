using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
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
        DataContext = new MainWindowViewModel(PickFoldersAsync, ConfirmAsync,
            action => Dispatcher.UIThread.Post(action));
    }

    private async Task<IReadOnlyList<string>> PickFoldersAsync(string? title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title ?? "选择 Godot 安装目录",
            AllowMultiple = true
        });

        return folders.Select(folder => folder.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToList();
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

    private void ProjectList_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel && viewModel.SelectedProject is not null)
        {
            viewModel.OpenProjectCommand.Execute(viewModel.SelectedProject);
        }
    }

    // 双击「移除」按钮不要冒泡到列表的「双击即打开项目」。
    private void ProjectAction_DoubleTapped(object? sender, TappedEventArgs e) => e.Handled = true;

    private void ProjectView_DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = GetDroppedFolders(e).Count > 0
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void ProjectView_Drop(object? sender, DragEventArgs e)
    {
        if (DataContext is not MainWindowViewModel viewModel)
        {
            return;
        }

        foreach (var folder in GetDroppedFolders(e))
        {
            viewModel.AddProjectFromPath(folder);
        }

        e.Handled = true;
    }

    /// <summary>从拖拽数据里取出本地文件夹路径；拖入文件或网络路径时忽略。</summary>
    private static System.Collections.Generic.IReadOnlyList<string> GetDroppedFolders(DragEventArgs e)
    {
        var folders = new System.Collections.Generic.List<string>();
        var items = e.DataTransfer?.TryGetFiles();
        if (items is null)
        {
            return folders;
        }

        foreach (var item in items)
        {
            var path = item.TryGetLocalPath();
            if (!string.IsNullOrWhiteSpace(path) && System.IO.Directory.Exists(path))
            {
                folders.Add(path);
            }
        }

        return folders;
    }

    private void SettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel viewModel)
        {
            _ = new SettingsWindow(viewModel).ShowDialog(this);
        }
    }
}
