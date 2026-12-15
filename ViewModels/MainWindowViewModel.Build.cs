using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GodotManager.Models;
using GodotManager.Services;

namespace GodotManager.ViewModels;

/// <summary>
/// 主窗口「源码编译」面板（嵌进主界面，与主窗口共用同一个 ViewModel）。
/// 第一阶段只编译编辑器：工具链检测 → 拉取源码 → 校验模块 → SCons → 产物登记。
/// </summary>
public partial class MainWindowViewModel
{
    private const int MaxLogLines = 400;

    private readonly BuildService _buildService = new();
    private readonly Queue<string> _buildLogLines = new();
    private CancellationTokenSource? _buildCts;
    private ToolchainStatus? _toolchain;

    public ObservableCollection<ToolInfo> ToolchainItems { get; } = new();
    public ObservableCollection<ModuleProject> ModuleProjects { get; } = new();

    public bool HasNoModules => ModuleProjects.Count == 0;

    [ObservableProperty] private bool _isBuildView;
    [ObservableProperty] private string _buildTag = string.Empty;
    [ObservableProperty] private string _buildJobsText = "4";
    [ObservableProperty] private GodotRelease? _selectedBuildRelease;
    [ObservableProperty] private ModuleProject? _selectedModule;
    [ObservableProperty] private string _buildStageText = string.Empty;
    [ObservableProperty] private string _buildLog = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartBuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelBuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckToolchainCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddModuleCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveModuleCommand))]
    private bool _isBuilding;

    /// <summary>从主窗口构造函数调用，恢复上次的编译配置。</summary>
    private void InitializeBuild()
    {
        ModuleProjects.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasNoModules));
        BuildTag = _stateService.State.BuildTag;
        BuildJobsText = Math.Max(1, _stateService.State.BuildJobs).ToString();
        foreach (var path in _stateService.State.BuildModuleDirectories)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                ModuleProjects.Add(ModuleService.Create(path));
            }
        }

        L.LanguageChanged += (_, _) =>
        {
            foreach (var module in ModuleProjects)
            {
                ModuleService.RefreshStatus(module);
            }
        };
    }

    partial void OnIsBuildViewChanged(bool value)
    {
        if (!value)
        {
            return;
        }

        if (SelectedBuildRelease is null && SelectedRelease is not null && Releases.Contains(SelectedRelease))
        {
            SelectedBuildRelease = SelectedRelease;
        }

        if (ToolchainItems.Count == 0)
        {
            _ = CheckToolchainAsync();
        }
    }

    private bool CanEditBuild() => !IsBuilding;
    private bool CanStartBuild() => !IsBuilding && !IsDownloading;
    private bool CanCancelBuild() => IsBuilding;

    [RelayCommand(CanExecute = nameof(CanEditBuild))]
    private async Task CheckToolchainAsync()
    {
        try
        {
            BuildStageText = L.T("StatusToolchainChecking");
            var status = await Task.Run(ToolchainService.Detect);
            _toolchain = status;
            ToolchainItems.Clear();
            foreach (var item in status.Items)
            {
                ToolchainItems.Add(item);
            }

            BuildStageText = status.IsReady
                ? L.T("StatusToolchainReady")
                : L.F("StatusToolchainMissing", status.MissingNames);
        }
        catch (Exception exception)
        {
            BuildStageText = L.F("StatusBuildFailed", exception.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditBuild))]
    private async Task AddModuleAsync()
    {
        try
        {
            var path = await _pickFolder();
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            if (ModuleProjects.Any(module => PathsEqual(module.Path, path)))
            {
                Status = L.F("StatusBuildDuplicateModule", path);
                return;
            }

            ModuleProjects.Add(ModuleService.Create(path));
            SaveBuildSettings();
        }
        catch (Exception exception)
        {
            Status = L.F("StatusBuildFailed", exception.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditBuild))]
    private void RemoveModule(ModuleProject? module)
    {
        var target = module ?? SelectedModule;
        if (target is null)
        {
            return;
        }

        ModuleProjects.Remove(target);
        SaveBuildSettings();
    }

    [RelayCommand(CanExecute = nameof(CanStartBuild))]
    private async Task StartBuildAsync()
    {
        var tag = BuildTag.Trim();
        if (tag.Length == 0)
        {
            tag = SelectedBuildRelease?.Id?.Trim() ?? string.Empty;
        }

        if (tag.Length == 0)
        {
            Status = L.T("StatusBuildNoTag");
            return;
        }

        var release = SourceService.ParseTag(tag);
        if (release is null)
        {
            Status = L.F("StatusBuildInvalidTag", tag);
            return;
        }

        if (!int.TryParse(BuildJobsText.Trim(), out var jobs) || jobs < 1)
        {
            Status = L.T("StatusBuildInvalidJobs");
            return;
        }

        var invalid = ModuleProjects.Where(module => !module.IsValid).ToList();
        if (invalid.Count > 0)
        {
            Status = L.F("StatusBuildInvalidModules", string.Join(", ", invalid.Select(module => module.Name)));
            return;
        }

        var toolchain = _toolchain;
        if (toolchain is null || !toolchain.IsReady)
        {
            await CheckToolchainAsync();
            toolchain = _toolchain;
        }

        if (toolchain is null || !toolchain.IsReady)
        {
            Status = L.F("StatusToolchainMissing", toolchain?.MissingNames ?? string.Empty);
            return;
        }

        IsBuilding = true;
        _buildCts = new CancellationTokenSource();
        Directory.CreateDirectory(_stateService.State.BuildLogDirectory);
        var logPath = Path.Combine(_stateService.State.BuildLogDirectory,
            $"build-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        _buildLogLines.Clear();
        BuildLog = string.Empty;
        var log = new Progress<string>(AppendBuildLog);

        try
        {
            SaveBuildSettings();

            BuildStageText = L.T("StatusBuildPreparing");
            var sourceDir = await SourceService.PrepareAsync(tag,
                _stateService.State.BuildSourceDirectory, logPath, log, _buildCts.Token);

            var customModules = ModuleService.BuildArgument(ModuleProjects);
            BuildStageText = L.F("StatusBuildCompiling", tag);
            var result = await _buildService.RunEditorAsync(new BuildRequest
            {
                SconsFileName = toolchain.SconsFileName,
                SconsPrefixArgs = toolchain.SconsPrefixArgs,
                SourceDirectory = sourceDir,
                LogPath = logPath,
                Log = log,
                Platform = PlatformService.Current,
                Jobs = jobs,
                UseMingw = toolchain.UseMingw,
                CustomModules = customModules
            }, _buildCts.Token);

            if (!result.Success)
            {
                var reason = result.ExitCode != 0
                    ? $"SCons 退出码 {result.ExitCode}"
                    : "未在 bin/ 找到编辑器可执行文件";
                Status = L.F("StatusBuildFailed", reason);
                var failureHint = L.F("BuildLogAt", logPath);
                BuildStageText = $"{Status} {failureHint}";
                AppendBuildLog($"[build] {reason}");
                return;
            }

            BuildStageText = L.T("StatusBuildInstalling");
            var installed = await Task.Run(() => InstallService.InstallSourceBuild(
                result.BinaryPath!, release, InstallDirectory, PlatformService.Current,
                ModuleProjects.Select(module => module.Name).ToList()), _buildCts.Token);

            RegisterSourceBuild(installed);
            Status = L.F("StatusBuildSucceeded", installed.DisplayName);
            BuildStageText = Status;
            AppendBuildLog($"[build] 已登记：{installed.ExecutablePath}");
        }
        catch (OperationCanceledException)
        {
            Status = L.T("StatusBuildCancelled");
            BuildStageText = Status;
        }
        catch (Exception exception)
        {
            Status = L.F("StatusBuildFailed", exception.Message);
            var failureHint = L.F("BuildLogAt", logPath);
            BuildStageText = $"{Status} {failureHint}";
            AppendBuildLog($"[build] {exception.Message}");
        }
        finally
        {
            _buildCts?.Dispose();
            _buildCts = null;
            IsBuilding = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCancelBuild))]
    private void CancelBuild() => _buildCts?.Cancel();

    [RelayCommand]
    private void OpenBuildLog()
    {
        try
        {
            var directory = _stateService.State.BuildLogDirectory;
            Directory.CreateDirectory(directory);
            ShellService.OpenDirectory(directory);
        }
        catch (Exception exception)
        {
            Status = L.F("StatusOpenFolderFailed", exception.Message);
        }
    }

    private void RegisterSourceBuild(InstalledVersion installed)
    {
        _stateService.State.Installed.RemoveAll(version =>
            PathsEqual(version.ExecutablePath, installed.ExecutablePath));
        _stateService.State.Installed.Add(installed);
        _stateService.Save();
        RefreshInstalled();
    }

    private void SaveBuildSettings()
    {
        _stateService.State.BuildTag = BuildTag.Trim();
        _stateService.State.BuildJobs =
            int.TryParse(BuildJobsText.Trim(), out var jobs) && jobs > 0 ? jobs : 4;
        _stateService.State.BuildModuleDirectories = ModuleProjects.Select(module => module.Path).ToList();
        _stateService.Save();
    }

    private void AppendBuildLog(string line)
    {
        _buildLogLines.Enqueue(line);
        while (_buildLogLines.Count > MaxLogLines)
        {
            _buildLogLines.Dequeue();
        }

        BuildLog = string.Join("\n", _buildLogLines);
    }
}
