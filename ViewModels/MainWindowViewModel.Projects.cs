using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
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
/// 主窗口「项目管理」面板：添加含 project.godot 的目录，双击用该目录绑定的版本打开。
/// 与主窗口共用同一个 ViewModel，项目（路径 + 绑定版本 Id）持久化在 state.json 的 Projects。
/// </summary>
public partial class MainWindowViewModel
{
    public ObservableCollection<GodotProject> Projects { get; } = new();

    /// <summary>由本管理器启动或扫描到的仍在运行的编辑器进程，按规范化项目路径索引。</summary>
    private readonly Dictionary<string, Process> _openProcesses = new(StringComparer.OrdinalIgnoreCase);

    private Timer? _editorScanTimer;
    private int _scanningEditors;

    /// <summary>最近一次扫描到的外部/已打开编辑器：规范化项目路径 → 进程 Id。</summary>
    private readonly Dictionary<string, int> _detectedEditorPids = new(StringComparer.OrdinalIgnoreCase);

    public bool HasNoProjects => Projects.Count == 0;
    public string ProjectCountText => L.F("ProjectCount", Projects.Count);

    /// <summary>底部提示：实际打开所选项目时会用的版本。</summary>
    public string ProjectOpenTargetText
    {
        get
        {
            var version = SelectedProject is { } project
                ? ResolveVersionForProject(project)
                : SelectedInstalled ?? DefaultVersion;
            return version is null
                ? L.T("StatusSelectInstalled")
                : L.F("ProjectOpenTarget", version.DisplayName);
        }
    }

    [ObservableProperty] private bool _isProjectView;
    [ObservableProperty] private GodotProject? _selectedProject;

    partial void OnIsProjectViewChanged(bool value)
    {
        OnPropertyChanged(nameof(IsVersionListView));
        if (!value)
        {
            return;
        }

        IsBuildView = false;
    }

    partial void OnSelectedInstalledChanged(InstalledVersion? value) =>
        OnPropertyChanged(nameof(ProjectOpenTargetText));

    partial void OnSelectedProjectChanged(GodotProject? value) =>
        OnPropertyChanged(nameof(ProjectOpenTargetText));

    /// <summary>从主窗口构造函数调用，恢复上次保存的项目及其绑定版本。</summary>
    private void InitializeProjects()
    {
        Projects.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasNoProjects));
            OnPropertyChanged(nameof(ProjectCountText));
        };

        // 旧配置只有纯路径列表：迁移成不带版本的记录（打开时回退到直达版本）。
        foreach (var path in _stateService.State.ProjectDirectories)
        {
            if (!string.IsNullOrWhiteSpace(path) &&
                _stateService.State.Projects.All(record =>
                    !string.Equals(Path.GetFullPath(record.Path), Path.GetFullPath(path),
                        StringComparison.OrdinalIgnoreCase)))
            {
                _stateService.State.Projects.Add(new ProjectRecord { Path = path });
            }
        }
        if (_stateService.State.ProjectDirectories.Count > 0)
        {
            _stateService.State.ProjectDirectories.Clear();
            _stateService.Save();
        }

        foreach (var record in _stateService.State.Projects)
        {
            if (string.IsNullOrWhiteSpace(record.Path))
            {
                continue;
            }

            var bound = FindInstalledById(record.VersionId);
            var project = ProjectService.Create(record.Path, bound);
            project.DetectedVersion = ProjectVersionService.DetectVersionHint(project.Path) ?? string.Empty;
            Projects.Add(project);
        }

        // 启动时也解析一次实际版本名（含自动识别匹配到的 custom 版本），不必等切换语言。
        RefreshProjects();
        StartEditorScan();
    }

    /// <summary>定时扫描运行中的 Godot 编辑器进程，刷新各项目的打开状态（含外部启动的实例）。</summary>
    private void StartEditorScan()
    {
        if (_editorScanTimer is not null)
        {
            return;
        }

        _editorScanTimer = new Timer(_ => _ = ScanEditorsAsync(), null,
            TimeSpan.Zero, TimeSpan.FromSeconds(2));
    }

    private async Task ScanEditorsAsync()
    {
        if (Interlocked.Exchange(ref _scanningEditors, 1) == 1)
        {
            return;
        }

        try
        {
            var open = await Task.Run(ProjectService.FindOpenProjectEditors);
            _runOnUi(() => ApplyEditorScan(open));
        }
        catch (Exception)
        {
            // 扫描失败不影响界面，下一轮继续。
        }
        finally
        {
            Interlocked.Exchange(ref _scanningEditors, 0);
        }
    }

    private void ApplyEditorScan(IReadOnlyDictionary<string, int> open)
    {
        _detectedEditorPids.Clear();
        foreach (var pair in open)
        {
            _detectedEditorPids[pair.Key] = pair.Value;
        }

        foreach (var project in Projects)
        {
            var key = ProjectKey(project);
            var isOpen = open.ContainsKey(key) || IsTrackedProcessAlive(key);
            if (project.IsOpen != isOpen)
            {
                project.IsOpen = isOpen;
            }
        }
    }

    private bool IsTrackedProcessAlive(string key)
    {
        if (!_openProcesses.TryGetValue(key, out var process))
        {
            return false;
        }

        try
        {
            return !process.HasExited;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>切换语言 / 版本列表变化后刷新项目状态文本与版本显示名。</summary>
    internal void RefreshProjects()
    {
        foreach (var project in Projects)
        {
            ProjectService.RefreshStatus(project);
            project.IsOpen = IsProjectProcessRunning(project);
            project.DetectedVersion = ProjectVersionService.DetectVersionHint(project.Path) ?? string.Empty;
            // 标题旁显示实际会用的版本名（自编译含 custom），不是自动识别的纯数字。
            project.VersionName = ResolveVersionForProject(project)?.DisplayName ?? string.Empty;
        }
    }

    /// <summary>
    /// 打开项目用的版本，优先级：项目文件自动识别并匹配到的版本 → 绑定版本 → 右侧选中 → 直达版本。
    /// </summary>
    private InstalledVersion? ResolveVersionForProject(GodotProject project)
    {
        var detected = ProjectVersionService.DetectAndMatch(project.Path, Installed);
        if (detected is not null)
        {
            return detected;
        }

        var bound = FindInstalledById(project.VersionId);
        if (bound is not null)
        {
            return bound;
        }

        return SelectedInstalled ?? DefaultVersion;
    }

    private InstalledVersion? FindInstalledById(string id) =>
        string.IsNullOrEmpty(id)
            ? null
            : Installed.FirstOrDefault(item =>
                string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    private static string ProjectKey(GodotProject project) => Path.GetFullPath(project.Path);

    private bool IsProjectProcessRunning(GodotProject project)
    {
        var key = ProjectKey(project);
        return _detectedEditorPids.ContainsKey(key) || IsTrackedProcessAlive(key);
    }

    /// <summary>找到项目对应的运行中编辑器进程并切到前台。</summary>
    private bool TryFocusProject(string key)
    {
        if (_openProcesses.TryGetValue(key, out var tracked) && IsTrackedProcessAlive(key))
        {
            return ProjectService.Focus(tracked);
        }

        if (_detectedEditorPids.TryGetValue(key, out var pid))
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                return ProjectService.Focus(process);
            }
            catch (Exception)
            {
                return false;
            }
        }

        return false;
    }

    [RelayCommand]
    private async Task AddProjectAsync()
    {
        string? path;
        try
        {
            path = await _pickFolder(L.ProjectFolderTitle);
        }
        catch (Exception exception)
        {
            Status = L.F("StatusDirFailed", exception.Message);
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        AddProjectFromPath(path);
    }

    /// <summary>按目录路径添加项目（选择目录或拖拽目录共用）。</summary>
    public void AddProjectFromPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (_stateService.State.Projects.Any(record =>
                string.Equals(Path.GetFullPath(record.Path), full, StringComparison.OrdinalIgnoreCase)))
        {
            Status = L.F("StatusProjectDuplicate", full);
            return;
        }

        // 最优先：从项目文件自动识别并匹配已安装版本；否则用右侧选中/直达版本。
        var detectedVersion = ProjectVersionService.DetectVersionHint(full);
        var matched = ProjectVersionService.MatchInstalled(detectedVersion, Installed);
        var version = matched ?? SelectedInstalled ?? DefaultVersion;

        var project = ProjectService.Create(full, version);
        project.DetectedVersion = detectedVersion ?? string.Empty;
        Projects.Add(project);
        _stateService.State.Projects.Add(new ProjectRecord
        {
            Path = full,
            VersionId = version?.Id ?? string.Empty
        });
        _stateService.Save();
        SelectedProject = project;

        if (version is null)
        {
            Status = L.T("StatusProjectNeedVersion");
            return;
        }

        var matchedHint = matched is not null
            ? L.F("StatusProjectAutoMatched", version.DisplayName)
            : string.Empty;
        Status = (project.IsValid
            ? L.F("StatusProjectAdded", project.Name)
            : L.F("StatusProjectInvalid", project.Name)) + matchedHint;
    }

    [RelayCommand]
    private void RemoveProject(GodotProject? project)
    {
        var target = project ?? SelectedProject;
        if (target is null)
        {
            return;
        }

        Projects.Remove(target);
        if (SelectedProject == target)
        {
            SelectedProject = Projects.FirstOrDefault();
        }

        var full = ProjectKey(target);
        _stateService.State.Projects.RemoveAll(record =>
            string.Equals(Path.GetFullPath(record.Path), full, StringComparison.OrdinalIgnoreCase));
        _stateService.Save();

        // 移除记录不关闭已运行的编辑器；只放弃跟踪，进程退出后自然结束。
        if (_openProcesses.Remove(full, out var process))
        {
            process.Dispose();
        }
        _detectedEditorPids.Remove(full);
        target.IsOpen = false;
        Status = L.F("StatusProjectRemoved", target.Name);
    }

    /// <summary>双击项目或点「打开」：已打开则聚焦其窗口，否则用绑定版本启动编辑器。</summary>
    [RelayCommand]
    private void OpenProject(GodotProject? project)
    {
        var targetProject = project ?? SelectedProject;
        if (targetProject is null)
        {
            return;
        }

        SelectedProject = targetProject;
        var key = ProjectKey(targetProject);

        // 已打开：优先把已有窗口切到前台，不重复启动第二个编辑器。
        if (targetProject.IsOpen)
        {
            if (!IsProjectProcessRunning(targetProject))
            {
                ForgetProcess(key, targetProject);
            }
            else if (TryFocusProject(key))
            {
                Status = L.F("StatusProjectFocused", targetProject.Name);
                return;
            }
            else
            {
                // 进程在但窗口还没就绪：不重复启动，提示用户稍后再切。
                Status = L.F("StatusProjectFocusFailed", targetProject.Name);
                return;
            }
        }

        if (!targetProject.IsValid)
        {
            Status = L.F("StatusProjectInvalid", targetProject.Name);
            return;
        }

        var version = ResolveVersionForProject(targetProject);
        if (version is null)
        {
            Status = L.T("StatusProjectNeedVersion");
            return;
        }

        var process = ProjectService.TryOpen(targetProject, version);
        if (process is null)
        {
            Status = L.F("StatusProjectOpenFailed", version.DisplayName);
            return;
        }

        _openProcesses[key] = process;
        targetProject.IsOpen = true;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => _runOnUi(() => ForgetProcess(key, targetProject));
        Status = L.F("StatusProjectOpened", version.DisplayName, targetProject.Name);
    }

    /// <summary>进程退出后在 UI 线程清掉运行标记与跟踪记录。</summary>
    private void ForgetProcess(string key, GodotProject project)
    {
        if (_openProcesses.Remove(key, out var process))
        {
            process.Dispose();
        }
        project.IsOpen = false;
    }
}
