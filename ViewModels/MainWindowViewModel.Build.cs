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
/// 第一阶段只编译编辑器：手动指定源码 → 校验模块 → 询问版本名 → 链接模块 → SCons → 解链 → 产物登记。
/// </summary>
public partial class MainWindowViewModel
{
    private const int MaxLogLines = 400;
    private const int BuildStepCount = 3;
    private const string DefaultVersionName = "4.8.0-custom";

    private readonly BuildService _buildService = new();
    private readonly Queue<string> _buildLogLines = new();
    private CancellationTokenSource? _buildCts;
    private CancellationTokenSource? _buildTimerCts;
    private ToolchainStatus? _toolchain;
    private bool _initializingBuild = true;

    public ObservableCollection<ToolInfo> ToolchainItems { get; } = new();
    public ObservableCollection<ModuleProject> ModuleProjects { get; } = new();

    public bool HasNoModules => ModuleProjects.Count == 0;

    /// <summary>顶部「版本列表 / 源码编译 / 项目管理」分段切换的版本列表反向绑定。</summary>
    public bool IsVersionListView
    {
        get => !IsBuildView && !IsProjectView;
        set
        {
            if (!value)
            {
                return;
            }

            IsBuildView = false;
            IsProjectView = false;
            SaveMainTab();
        }
    }

    public string BuildToolchainGuideUrl =>
        "https://docs.godotengine.org/en/stable/contributing/development/compiling/index.html";

    public string ToolchainReadyCountText => L.F("BuildToolchainReadyCount",
        ToolchainItems.Count(item => item.Found), ToolchainItems.Count);

    public string ToolchainMissingText => HasToolchainMissing
        ? L.F("StatusToolchainMissing",
            string.Join(", ", ToolchainItems.Where(item => !item.Found).Select(item => item.Name)))
        : string.Empty;

    public bool HasToolchainMissing => ToolchainItems.Any(item => !item.Found);

    public string BuildProgressText => L.F("BuildProgressSteps", BuildProgress, BuildStepCount);

    public string BuildCurrentTaskText => L.F("BuildCurrentTask",
        string.IsNullOrWhiteSpace(BuildStageText) ? L.T("BuildProgressBadge") : BuildStageText);

    public string ModuleCountText => L.F("BuildModuleCount", ModuleProjects.Count);

    public string BuildElapsedDisplayText => L.F("BuildProgressElapsed", BuildElapsedText);

    public bool HasBuildLog => !string.IsNullOrEmpty(BuildLog);

    [ObservableProperty] private bool _isBuildView;
    [ObservableProperty] private string _buildSourceDirectory = string.Empty;
    [ObservableProperty] private string _buildTag = string.Empty;
    [ObservableProperty] private string _buildVersionName = string.Empty;
    [ObservableProperty] private bool _buildDotNet;
    [ObservableProperty] private bool _buildTemplateDebug;
    [ObservableProperty] private bool _buildTemplateRelease;
    [ObservableProperty] private int _buildJobs = 4;

    private readonly List<BuildJobsOption> _buildJobsOptions = CreateBuildJobsOptions();

    public IReadOnlyList<BuildJobsOption> BuildJobsOptions => _buildJobsOptions;

    public string CpuCoreCountText => L.F("BuildJobsCpuHint", Environment.ProcessorCount);

    /// <summary>下拉选中项与 -jN 数值双向同步。</summary>
    public BuildJobsOption? SelectedBuildJobsOption
    {
        get => _buildJobsOptions.FirstOrDefault(option => option.Value == BuildJobs);
        set
        {
            if (value is not null)
            {
                BuildJobs = value.Value;
            }
        }
    }

    /// <summary>默认并行数：本机物理核数的一半（至少 1）。</summary>
    private static int DefaultBuildJobs() =>
        Math.Max(1, CpuService.PhysicalCoreCount / 2);

    /// <summary>
    /// 按本机物理核数生成 2、4、6… 的并行数选项（上限就是检测到的物理核数，不封顶），
    /// 并确保默认值（一半）和本机核数本身都在列表里。
    /// </summary>
    private static List<BuildJobsOption> CreateBuildJobsOptions()
    {
        var cores = Math.Max(1, CpuService.PhysicalCoreCount);
        var values = new SortedSet<int>();
        for (var value = 2; value <= cores; value += 2)
        {
            values.Add(value);
        }

        values.Add(cores);
        values.Add(DefaultBuildJobs());
        return values.Select(value => new BuildJobsOption(value, value == cores)).ToList();
    }
    [ObservableProperty] private GodotRelease? _selectedBuildRelease;
    [ObservableProperty] private ModuleProject? _selectedModule;
    [ObservableProperty] private string _buildStageText = string.Empty;
    [ObservableProperty] private string _buildLog = string.Empty;
    [ObservableProperty] private int _buildProgress;
    [ObservableProperty] private string _buildElapsedText = "00:00";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartBuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(CancelBuildCommand))]
    [NotifyCanExecuteChangedFor(nameof(CheckToolchainCommand))]
    [NotifyCanExecuteChangedFor(nameof(AddModuleCommand))]
    [NotifyCanExecuteChangedFor(nameof(RemoveModuleCommand))]
    [NotifyCanExecuteChangedFor(nameof(BrowseBuildSourceCommand))]
    private bool _isBuilding;

    /// <summary>从主窗口构造函数调用，恢复上次的编译配置。</summary>
    private void InitializeBuild()
    {
        ModuleProjects.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasNoModules));
            OnPropertyChanged(nameof(ModuleCountText));
        };
        ToolchainItems.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(ToolchainReadyCountText));
            OnPropertyChanged(nameof(ToolchainMissingText));
            OnPropertyChanged(nameof(HasToolchainMissing));
        };
        BuildTag = _stateService.State.BuildTag;
        BuildJobs = !_stateService.State.BuildJobsAuto &&
                    BuildJobsOptions.Any(option => option.Value == _stateService.State.BuildJobs)
            ? _stateService.State.BuildJobs
            : DefaultBuildJobs();
        BuildVersionName = SourceService.IsValidVersionName(_stateService.State.BuildVersionName)
            ? _stateService.State.BuildVersionName.Trim()
            : DefaultVersionName;
        BuildSourceDirectory = _stateService.State.BuildSourceDirectory;
        BuildDotNet = _stateService.State.BuildDotNet;
        BuildTemplateDebug = _stateService.State.BuildTemplateDebug;
        BuildTemplateRelease = _stateService.State.BuildTemplateRelease;
        foreach (var path in _stateService.State.BuildModuleDirectories)
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                ModuleProjects.Add(ModuleService.Create(path));
            }
        }

        _initializingBuild = false;

        L.LanguageChanged += (_, _) =>
        {
            foreach (var module in ModuleProjects)
            {
                ModuleService.RefreshStatus(module);
            }

            OnPropertyChanged(nameof(ToolchainReadyCountText));
            OnPropertyChanged(nameof(ToolchainMissingText));
            OnPropertyChanged(nameof(BuildProgressText));
            OnPropertyChanged(nameof(BuildCurrentTaskText));
            OnPropertyChanged(nameof(BuildElapsedDisplayText));
            OnPropertyChanged(nameof(ModuleCountText));
            OnPropertyChanged(nameof(CpuCoreCountText));
            foreach (var option in _buildJobsOptions)
            {
                option.RefreshLabel();
            }
        };
    }

    partial void OnBuildProgressChanged(int value) => OnPropertyChanged(nameof(BuildProgressText));

    partial void OnBuildJobsChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedBuildJobsOption));
        if (_initializingBuild)
        {
            return;
        }

        _stateService.State.BuildJobs = value;
        _stateService.State.BuildJobsAuto = false;
        _stateService.Save();
    }

    partial void OnBuildElapsedTextChanged(string value) => OnPropertyChanged(nameof(BuildElapsedDisplayText));

    partial void OnBuildLogChanged(string value) => OnPropertyChanged(nameof(HasBuildLog));

    partial void OnBuildStageTextChanged(string value) => OnPropertyChanged(nameof(BuildCurrentTaskText));

    partial void OnBuildDotNetChanged(bool value)
    {
        _stateService.State.BuildDotNet = value;
        _stateService.Save();
    }

    partial void OnBuildTemplateDebugChanged(bool value)
    {
        _stateService.State.BuildTemplateDebug = value;
        _stateService.Save();
    }

    partial void OnBuildTemplateReleaseChanged(bool value)
    {
        _stateService.State.BuildTemplateRelease = value;
        _stateService.Save();
    }

    partial void OnBuildSourceDirectoryChanged(string value)
    {
        _stateService.State.BuildSourceDirectory = value.Trim();
        _stateService.Save();
    }

    partial void OnBuildVersionNameChanged(string value)
    {
        _stateService.State.BuildVersionName = value.Trim();
        _stateService.Save();
    }

    partial void OnIsBuildViewChanged(bool value)
    {
        OnPropertyChanged(nameof(IsVersionListView));
        if (!value)
        {
            SaveMainTab();
            return;
        }

        IsProjectView = false;
        SaveMainTab();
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
    private async Task BrowseBuildSourceAsync()
    {
        try
        {
            var path = (await _pickFolder(L.T("BuildSourceLabel"))).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(path))
            {
                BuildSourceDirectory = path;
            }
        }
        catch (Exception exception)
        {
            Status = L.F("StatusBuildFailed", exception.Message);
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditBuild))]
    private async Task AddModuleAsync()
    {
        try
        {
            var path = (await _pickFolder(null)).FirstOrDefault();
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
        var jobs = BuildJobs;
        if (jobs < 1)
        {
            Status = L.T("StatusBuildInvalidJobs");
            return;
        }

        string sourceDir;
        try
        {
            sourceDir = SourceService.ValidateSourceDirectory(BuildSourceDirectory);
        }
        catch (Exception exception)
        {
            Status = L.F("StatusBuildInvalidSource", exception.Message);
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

        // 直接使用面板上的自定义命名，不再额外弹窗询问。
        var versionName = BuildVersionName.Trim();
        if (versionName.Length == 0)
        {
            versionName = DefaultVersionName;
        }

        if (!SourceService.IsValidVersionName(versionName))
        {
            Status = L.F("StatusBuildInvalidName", versionName);
            return;
        }

        var (customVersion, flavor, versionStatus) = SourceService.ParseVersionName(versionName);
        var engineVersion = SourceService.ReadEngineNumericVersion(sourceDir);
        if (!string.IsNullOrWhiteSpace(engineVersion) &&
            !string.Equals(engineVersion, customVersion, StringComparison.OrdinalIgnoreCase))
        {
            Status = L.F("StatusBuildVersionMismatch", versionName, engineVersion);
            return;
        }

        BuildVersionName = versionName;
        SaveBuildSettings();

        IsBuilding = true;
        BuildProgress = 0;
        BuildElapsedText = "00:00";
        StartBuildTimer();
        _buildCts = new CancellationTokenSource();
        Directory.CreateDirectory(_stateService.State.BuildLogDirectory);
        var logPath = Path.Combine(_stateService.State.BuildLogDirectory,
            $"build-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        _buildLogLines.Clear();
        BuildLog = string.Empty;
        IProgress<string> log = new Progress<string>(AppendBuildLog);
        IReadOnlyList<string> createdLinks = Array.Empty<string>();
        var buildSucceeded = false;

        try
        {
            BuildStageText = L.T("StatusBuildPreparing");
            log?.Report($"[source] 使用手动配置的源码：{sourceDir}");

            BuildStageText = L.T("StatusBuildLinkModules");
            createdLinks = await ModuleService.LinkAsync(sourceDir, ModuleProjects, logPath, log, _buildCts.Token);
            BuildProgress = 1;

            BuildStageText = L.F(BuildDotNet ? "StatusBuildCompilingDotNet" : "StatusBuildCompiling",
                versionName);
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
                DotNet = BuildDotNet,
                VersionStatus = versionStatus,
                TemplateDebug = BuildTemplateDebug,
                TemplateRelease = BuildTemplateRelease,
                PythonFileName = toolchain.PythonFileName,
                Environment = toolchain.EnvironmentOverrides
            }, _buildCts.Token);

            BuildProgress = 2;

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
                result.BinaryPath!, versionName, InstallDirectory, PlatformService.Current,
                ModuleProjects.Select(module => module.Name).ToList(),
                BuildDotNet, result.GodotSharpDirectory, result.ConsoleBinaryPath), _buildCts.Token);
            BuildProgress = 3;

            RegisterSourceBuild(installed);
            buildSucceeded = true;

            if (result.Templates.Count > 0)
            {
                BuildStageText = L.T("StatusBuildInstallingTemplates");
                try
                {
                    var templatesVersion = SourceService.ReadEngineVersionFullConfig(sourceDir, versionStatus);
                    if (string.IsNullOrWhiteSpace(templatesVersion))
                    {
                        templatesVersion = $"{customVersion}-{flavor}";
                    }

                    var templatesDir = await Task.Run(() => InstallService.InstallExportTemplates(
                        result.Templates, templatesVersion, PlatformService.Current, BuildDotNet,
                        result.GodotSharpDirectory), _buildCts.Token);
                    AppendBuildLog($"[templates] 已安装到：{templatesDir}");
                }
                catch (Exception templateException)
                {
                    AppendBuildLog($"[templates] 安装失败：{templateException.Message}");
                    Status = L.F("StatusBuildTemplatesFailed", installed.DisplayName,
                        templateException.Message);
                    BuildStageText = Status;
                    return;
                }
            }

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
            if (createdLinks.Count > 0)
            {
                BuildStageText = L.T("StatusBuildCleanupLinks");
                ModuleService.RemoveLinks(createdLinks, log);
                if (buildSucceeded)
                {
                    BuildStageText = Status;
                }
            }

            _buildTimerCts?.Cancel();
            _buildTimerCts?.Dispose();
            _buildTimerCts = null;
            _buildCts?.Dispose();
            _buildCts = null;
            IsBuilding = false;
        }
    }

    /// <summary>按秒刷新已用时间；Progress 在创建时捕获 UI 上下文，回调直接写回 UI 线程。</summary>
    private void StartBuildTimer()
    {
        _buildTimerCts?.Dispose();
        _buildTimerCts = new CancellationTokenSource();
        var token = _buildTimerCts.Token;
        IProgress<string> elapsed = new Progress<string>(text => BuildElapsedText = text);
        _ = Task.Run(async () =>
        {
            var started = DateTime.Now;
            while (!token.IsCancellationRequested)
            {
                elapsed.Report((DateTime.Now - started).ToString(@"mm\:ss"));
                try
                {
                    await Task.Delay(1000, token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        });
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
        _stateService.State.BuildSourceDirectory = BuildSourceDirectory.Trim();
        _stateService.State.BuildTag = BuildTag.Trim();
        _stateService.State.BuildVersionName = BuildVersionName.Trim();
        _stateService.State.BuildJobs = BuildJobs > 0 ? BuildJobs : 4;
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
