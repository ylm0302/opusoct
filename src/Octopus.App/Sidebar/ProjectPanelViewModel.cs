using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Octopus.Agents;
using Octopus.Agents.Accounts;
using Octopus.Agents.Sessions;
using Octopus.App.Common;
using Octopus.App.Localization;
using Octopus.App.Services;
using Octopus.App.Services.Workspaces;
using Octopus.App.Settings;
using Octopus.App.Shell;
using Octopus.App.Workspace;
using Octopus.Core.Agents;
using Octopus.Core.Projects;
using Octopus.Git;
using Octopus.Platform;
using Octopus.Storage;
using TKCode.Arc.Localization;

namespace Octopus.App.Sidebar;

/// <summary>The 230 px panel: project name and path, a filter, and the agents and terminals grouped by workspace when worktrees exist.</summary>
public sealed partial class ProjectPanelViewModel : ObservableObject, IRecipient<RenameProjectRequested>, IRecipient<RebuildSessionIndexRequested>
{
    private readonly IProjectService _projects;
    private readonly IItemOpener _opener;
    private readonly IAgentCatalog _catalog;
    private readonly IWorkspaceCommands _workspace;
    /// <summary>Reads the sessions the installed agents saved for a project folder: the sidebar tree's history section.</summary>
    private readonly IAgentSessionService? _agentSessions;
    private readonly IAgentScanner? _agentScanner;
    private readonly ILoginEnvironment? _login;
    /// <summary>The app's cache directory: session-view documents written for the sidebar's history rows.</summary>
    private readonly IAppPaths? _paths;
    /// <summary>Confirms the irreversible deletion of a session file.</summary>
    private readonly IDialogService? _dialogs;
    /// <summary>Builds the project menu (rename, icon, groups…) the rail used to show: the tree's rows carry it now.</summary>
    private readonly ProjectRailViewModel? _rail;
    /// <summary>Per project, the sessions that were read once: switching back shows them without reading again.</summary>
    private readonly Dictionary<string, IReadOnlyList<AgentSessionInfo>> _historyCache = [];
    private readonly Activity.IItemActivityService _activity;
    private readonly Activity.ISubagentService? _subagents;
    private readonly IAgentAccountService? _accounts;
    private readonly ISettingsStore? _settings;
    private readonly Octopus.App.Services.Sessions.SessionHistoryStore? _historyStore;
    private readonly IGitService? _git;
    private readonly IWorkspaceManager? _workspaces;
    private readonly IFileOpener? _fileOpener;
    private readonly ISettingsNavigator? _settingsNavigator;
    private readonly DeviceSwitcherViewModel? _devices;
    /// <summary>Per item, outliving the rows: a rebuild (a filter, a new tab) keeps what the user opened.</summary>
    private readonly Dictionary<string, SubagentListViewModel> _subagentLists = [];
    private readonly Dictionary<string, bool> _defaultCollapsed = [];
    /// <summary>Per project, the fold state the user last chose for its node in the tree.</summary>
    private readonly Dictionary<string, bool> _nodeExpanded = [];
    private bool _moving;
    private bool _historySwept;

    /// <summary>How long the last full tree rebuild took, for the settings' diagnostics page.</summary>
    public int LastRebuildMilliseconds { get; private set; }
    /// <summary>How many times the tree was rebuilt since the app started, for the settings' diagnostics page.</summary>
    public int RebuildCount { get; private set; }
    /// <summary>How long the last session history read took (all agents, one project), for the diagnostics page.</summary>
    public int LastHistoryLoadMilliseconds { get; private set; }
    private int _gitCheckVersion;
    private string? _gitCheckedProjectId;

    public ProjectPanelViewModel(
        IProjectService projects,
        IItemOpener opener,
        IAgentCatalog catalog,
        IWorkspaceCommands workspace,
        Activity.IItemActivityService activity,
        IAgentSessionService? agentSessions = null,
        IAgentScanner? agentScanner = null,
        ILoginEnvironment? login = null,
        IAppPaths? paths = null,
        IDialogService? dialogs = null,
        ProjectRailViewModel? rail = null,
        Activity.ISubagentService? subagents = null,
        IAgentAccountService? accounts = null,
        ISettingsStore? settings = null,
        Octopus.App.Services.Sessions.SessionHistoryStore? historyStore = null,
        IGitService? git = null,
        IWorkspaceManager? workspaces = null,
        IFileOpener? fileOpener = null,
        ISettingsNavigator? settingsNavigator = null,
        DeviceSwitcherViewModel? devices = null)
    {
        _subagents = subagents;
        _agentSessions = agentSessions;
        _agentScanner = agentScanner;
        _login = login;
        _paths = paths;
        _dialogs = dialogs;
        _rail = rail;
        _accounts = accounts;
        _settings = settings;
        _historyStore = historyStore;
        _git = git;
        _workspaces = workspaces;
        _fileOpener = fileOpener;
        _settingsNavigator = settingsNavigator;
        _devices = devices;
        if (_devices is not null) _devices.Changed += (_, _) => UiContext.Run(NotifyDeviceState);
        if (_accounts is not null) _accounts.Changed += (_, _) => UiContext.Run(Rebuild);
        if (_settings is not null) _settings.Changed += (_, _) => OnSettingsChanged();
        if (_subagents is not null)
        {
            _subagents.Changed += (_, id) => SyncSubagents(id);
            _subagents.Tick += (_, _) =>
            {
                var now = DateTimeOffset.Now;
                foreach (var list in _subagentLists.Values)
                {
                    list.Tick(now);
                }
            };
        }
        _activity = activity;
        _activity.Changed += (_, id) => OnItemActivityChanged(id);
        _projects = projects;
        _opener = opener;
        _catalog = catalog;
        _workspace = workspace;
        _projects.Changed += OnProjectsChanged;
        // The panel lives as long as the shell, so the static language event needs no unsubscribe.
        ArcLanguage.Changed += (_, _) => UiContext.Run(Rebuild);
        WeakReferenceMessenger.Default.Register<ProjectPanelViewModel, RenameProjectRequested>(this, static (r, m) => r.Receive(m));
        WeakReferenceMessenger.Default.Register<ProjectPanelViewModel, RebuildSessionIndexRequested>(this, static (r, m) => r.Receive(m));
        Rebuild();
    }

    /// <summary>The project's terminals and agents in one list, in the order the user arranged them.</summary>
    public ObservableCollection<ItemRowViewModel> Items { get; } = [];

    /// <summary>Workspace groups (default folder + git worktrees) shown when the project has branch workspaces.</summary>
    public ObservableCollection<WorkspaceGroupViewModel> WorkspaceGroups { get; } = [];

    /// <summary>All projects as a fold-out tree: the current project's node carries the details, the others list
    /// their items so background sessions can be seen and switched to without leaving the sidebar.</summary>
    public ObservableCollection<ProjectNodeViewModel> ProjectNodes { get; } = [];

    [ObservableProperty] public partial bool HasProject { get; private set; }
    [ObservableProperty] public partial string? ProjectId { get; private set; }
    [ObservableProperty] public partial string ProjectName { get; set; } = "";
    [ObservableProperty] public partial string ProjectPath { get; private set; } = "";
    [ObservableProperty] public partial string Filter { get; set; } = "";

    /// <summary>The quick status filter under the search field: all rows, the running ones, or the waiting ones.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusAll), nameof(IsStatusRunning), nameof(IsStatusWaiting))]
    public partial PanelStatusFilter StatusFilter { get; set; }

    public bool IsStatusAll => StatusFilter == PanelStatusFilter.All;
    public bool IsStatusRunning => StatusFilter == PanelStatusFilter.Running;
    public bool IsStatusWaiting => StatusFilter == PanelStatusFilter.Waiting;

    /// <summary>How many items (agents and terminals) the status pills count; the history is not counted.</summary>
    [ObservableProperty] public partial int CountAll { get; private set; }
    [ObservableProperty] public partial int CountRunning { get; private set; }
    [ObservableProperty] public partial int CountWaiting { get; private set; }
    /// <summary>The name of the group the project is in; empty when it is in none.</summary>
    [ObservableProperty] public partial string GroupName { get; private set; } = "";
    /// <summary>True when the project is local and shares working directories with at least one other local project in its group.</summary>
    [ObservableProperty] public partial bool IsGroupMerged { get; private set; }
    /// <summary>True when the current project is a local git repository (shows the "+ New branch" button).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreateWorkspace))]
    public partial bool IsGitProject { get; private set; }
    /// <summary>Current branch checked out in the project's default directory; null when unknown or not git.</summary>
    [ObservableProperty] public partial string? DefaultBranchName { get; private set; }
    /// <summary>True when the project has at least one branch workspace: the sidebar switches to the workspace grouping tree.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFlatList), nameof(SectionHeaderText))]
    public partial bool HasWorkspaces { get; private set; }

    public DeviceSwitcherViewModel? Devices => _devices;
    public bool ShowDeviceHeader => _devices is { ShowDeviceHeader: true };
    public bool ShowOfflineBanner => _devices is { ShowOfflineBanner: true };
    /// <summary>A folder can be dropped onto the panel only while a local device is shown: the path is local.</summary>
    public bool CanAcceptFolderDrop => _devices?.CurrentDevice is not { IsLocal: false };
    public string EmptyTitle => _devices?.CurrentDevice is { IsLocal: false } dev
        ? AppLangResources.Format(AppLangResourceKind.DeviceNoProjectsTitle, dev.Name)
        : AppLangResources.Get(AppLangResourceKind.NoProjectTitle);
    public string EmptyHint => _devices?.CurrentDevice is { IsLocal: false }
        ? AppLangResources.Get(AppLangResourceKind.DeviceNoProjectsHint)
        : AppLangResources.Get(AppLangResourceKind.NoProjectHint);

    public bool HasNoProject => !HasProject;
    public bool HasGroup => GroupName.Length > 0;
    public bool NoItems => !HasWorkspaces && Items.Count == 0;
    public bool ShowFlatList => !HasWorkspaces;
    public bool CanCreateWorkspace => HasProject && IsGitProject && _workspaces is not null;
    public string SectionHeaderText => AppLangResources.Get(HasWorkspaces ? AppLangResourceKind.WorkspaceSectionHeader : AppLangResourceKind.ItemList);

    private void NotifyDeviceState()
    {
        OnPropertyChanged(nameof(ShowDeviceHeader));
        OnPropertyChanged(nameof(ShowOfflineBanner));
        OnPropertyChanged(nameof(CanAcceptFolderDrop));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
    }

    partial void OnHasProjectChanged(bool value) => OnPropertyChanged(nameof(HasNoProject));

    partial void OnGroupNameChanged(string value) => OnPropertyChanged(nameof(HasGroup));

    partial void OnFilterChanged(string value) => Rebuild();

    partial void OnStatusFilterChanged(PanelStatusFilter value) => Rebuild();

    /// <summary>The status pill was clicked: <c>all</c>, <c>running</c> or <c>waiting</c>.</summary>
    [RelayCommand]
    private void SetStatusFilter(string? filter) => StatusFilter = filter switch
    {
        "running" => PanelStatusFilter.Running,
        "waiting" => PanelStatusFilter.Waiting,
        _ => PanelStatusFilter.All,
    };

    /// <summary>Whether the row passes the status filter.</summary>
    private bool MatchesStatus(string itemId)
    {
        if (StatusFilter == PanelStatusFilter.All)
        {
            return true;
        }
        var activity = _activity.Of(itemId);
        return StatusFilter == PanelStatusFilter.Running
            ? activity == Activity.ItemActivity.Working
            : activity is Activity.ItemActivity.Waiting or Activity.ItemActivity.Error;
    }

    /// <summary>Recounts the pills' numbers over every project of the device, whatever the filters hide.</summary>
    private void RefreshStatusCounts()
    {
        var all = 0;
        var running = 0;
        var waiting = 0;
        foreach (var project in _projects.Projects)
        {
            foreach (var item in project.Items)
            {
                if (item.Kind is not (ProjectItemKind.Agent or ProjectItemKind.Terminal))
                {
                    continue;
                }
                all++;
                var activity = _activity.Of(item.Id);
                if (activity == Activity.ItemActivity.Working)
                {
                    running++;
                }
                if (activity is Activity.ItemActivity.Waiting or Activity.ItemActivity.Error)
                {
                    waiting++;
                }
            }
        }
        CountAll = all;
        CountRunning = running;
        CountWaiting = waiting;
    }

    partial void OnProjectNameChanged(string value) => CommitProjectRename(_projects.Current?.Id, value);

    /// <summary>Normalizes single-line whitespace and renames the targeted project when non-empty and changed.</summary>
    public bool CommitProjectRename(string? projectId, string? draft)
    {
        if (string.IsNullOrEmpty(projectId))
        {
            return false;
        }
        var normalized = NormalizeProjectName(draft);
        if (normalized.Length == 0)
        {
            return false;
        }
        var target = _projects.Projects.FirstOrDefault(p => p.Id == projectId);
        if (target is null || string.Equals(target.Name, normalized, StringComparison.Ordinal))
        {
            return false;
        }
        _projects.RenameProject(projectId, normalized);
        return true;
    }

    /// <summary>Trims and collapses whitespace/newlines so pasted multi-line text stays a single clean project name.</summary>
    public static string NormalizeProjectName(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? ""
            : string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Asks for a new name in a dialog and renames the project: the tree's rows keep their height.</summary>
    public void Receive(RenameProjectRequested message) => _ = RenameProjectAsync(message.ProjectId);

    /// <summary>Drops the in-memory and the persisted session reads, then rebuilds: the next unfold reads disk again.</summary>
    public void Receive(RebuildSessionIndexRequested message)
    {
        _historyCache.Clear();
        _historyStore?.ClearIndex();
        foreach (var node in ProjectNodes)
        {
            node.ResetHistory();
        }
        Rebuild();
        _historySwept = false;
        _ = SweepRetainedSessionsAsync();
    }

    private async Task RenameProjectAsync(string projectId)
    {
        if (_dialogs is null || _projects.Projects.FirstOrDefault(p => p.Id == projectId) is not { } project)
        {
            return;
        }
        var name = await _dialogs.AskNameAsync(
            AppLangResources.Get(AppLangResourceKind.RenameProject),
            AppLangResources.Get(AppLangResourceKind.ProjectName),
            project.Name,
            AppLangResources.Get(AppLangResourceKind.Save));
        if (name is not null)
        {
            CommitProjectRename(projectId, name);
        }
    }

    private void OnProjectsChanged(object? sender, ProjectChangedEventArgs e)
    {
        // The history cache holds the raw sessions read from disk, not the rendered rows: opening or closing a tab
        // only changes which of them are live, and BuildHistoryRows filters those again. Keep the cache, so a tab
        // open does not send the next rebuild back to the agents' folders.
        // A session renames its item as it goes: the row is updated in place, so a rename being typed in another
        // row, or a drag, is not interrupted by a rebuild. With a filter the row may have to appear or go.
        if (e.Kind == ProjectChangeKind.ItemTitle && Filter.Trim().Length == 0 && e.Item is { } renamed)
        {
            Items.FirstOrDefault(r => r.Id == renamed.Id)?.RefreshTitle();
            ProjectNodes.SelectMany(n => n.Items).FirstOrDefault(r => r.Id == renamed.Id)?.RefreshTitle();
            return;
        }
        // Another tab was clicked: only the highlight moves. The rows (and their views) stay, so a tab click does not
        // rebuild the whole list.
        if (e.Kind == ProjectChangeKind.Active)
        {
            var active = _projects.Current?.ActiveItemId;
            foreach (var item in Items)
            {
                item.IsActive = item.Id == active;
            }
            foreach (var group in WorkspaceGroups)
            {
                group.RefreshActive();
            }
            // The tree's other project nodes follow their own project's active item.
            foreach (var node in ProjectNodes.Where(n => !n.IsCurrent))
            {
                var nodeActive = node.Project.ActiveItemId;
                foreach (var item in node.Items)
                {
                    item.IsActive = item.Id == nodeActive;
                }
            }
            CurrentNode?.RefreshActivity();
            return;
        }
        // A session's tab was closed: its conversation was just written to the agent's storage, and it was never
        // in the read the history was built from (it started after it). Drop that project's cached read and load
        // again, so the closed session takes its place in the history right away instead of "going missing".
        if (e.Kind == ProjectChangeKind.Items
            && e.Project is { } changedProject
            && e.Item is { Kind: ProjectItemKind.Agent } closedItem
            && !changedProject.Items.Contains(closedItem))
        {
            _historyCache.Remove(changedProject.Id);
            var closedNode = ProjectNodes.FirstOrDefault(n => n.Id == changedProject.Id);
            if (closedNode is not null)
            {
                closedNode.ResetHistory();
                _ = EnsureNodeHistoryAsync(closedNode);
            }
        }
        if (e.Kind is not (ProjectChangeKind.Layout or ProjectChangeKind.GroupExpanded or ProjectChangeKind.Tunnels) && !_moving)
        {
            Rebuild();
        }
    }

    [RelayCommand]
    private Task NewProjectAsync() => _opener.PickAndAddProjectAsync();

    /// <summary>
    /// Adds folders dropped onto the panel as projects: each becomes the current project, a folder that is already one
    /// just opens (AddProject is idempotent); files and folders that are gone are skipped. Returns how many landed.
    /// </summary>
    public int AddDroppedFolders(IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                _projects.AddProject(path);
                added++;
            }
        }
        return added;
    }

    [RelayCommand]
    private async Task NewBranchWorkspaceAsync()
    {
        if (_workspaces is not null && _projects.Current is { } project)
        {
            await _workspaces.PromptAndCreateAsync(project);
        }
    }

    [RelayCommand]
    private void OpenWorkspaceCleanup() => _settingsNavigator?.OpenSettings("workspace-cleanup");

    /// <summary>The sidebar's own settings button (the rail's gear, moved to the panel's bottom row).</summary>
    [RelayCommand]
    private void OpenSettings() => _settingsNavigator?.OpenSettings(null);

    /// <summary>
    /// Saves a move the list already made in <see cref="Items"/>: the row now at <paramref name="newIndex"/> came from
    /// <paramref name="oldIndex"/>. The saved order follows the row's new neighbour, so it also holds while a filter hides rows.
    /// </summary>
    public void CommitMove(int oldIndex, int newIndex)
    {
        if (oldIndex == newIndex || newIndex < 0 || newIndex >= Items.Count || Items.Count < 2)
        {
            return;
        }
        var down = newIndex > oldIndex;
        var anchor = Items[down ? newIndex - 1 : newIndex + 1];
        _moving = true;
        try
        {
            _projects.MoveItem(Items[newIndex].Id, anchor.Id, after: down);
        }
        finally
        {
            _moving = false;
        }
    }

    private void Rebuild()
    {
        var rebuildWatch = System.Diagnostics.Stopwatch.StartNew();
        var project = _projects.Current;
        HasProject = project is not null;
        ProjectId = project?.Id;
        ProjectName = project?.Name ?? "";
        ProjectPath = project?.Path ?? "";
        var group = _projects.Groups.FirstOrDefault(g => g.Id == project?.GroupId);
        GroupName = group?.Name ?? "";
        IsGroupMerged = project is not null
            && group is { MergeWorkspaces: true }
            && ProjectLocation.IsOnThisComputer(project)
            && _projects.Projects.Any(p => p.Id != project.Id && p.GroupId == group.Id && ProjectLocation.IsOnThisComputer(p));
        WorkspaceGroups.Clear();
        HasWorkspaces = project is not null && ProjectLocation.IsOnThisComputer(project) && project.Workspaces.Count > 0;
        if (project is not null)
        {
            var filter = Filter.Trim();
            var rows = new List<ItemRowViewModel>(project.Items.Count);
            foreach (var item in project.Items)
            {
                // Open files are tabs only; the panel lists what runs (agents and terminals).
                if (item.Kind is not (ProjectItemKind.Agent or ProjectItemKind.Terminal))
                {
                    continue;
                }
                var wsBranch = item.WorkspaceId is { } wid ? _projects.FindWorkspace(project, wid)?.Branch : null;
                if (filter.Length > 0
                    && !item.DisplayTitle.Contains(filter, StringComparison.OrdinalIgnoreCase)
                    && (wsBranch is null || !wsBranch.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                if (!MatchesStatus(item.Id))
                {
                    continue;
                }
                var row = Items.FirstOrDefault(r => r.Id == item.Id) ?? NewItemRow(project, item);
                row.Apply(item, SubtitleOf(project, item), item.Id == project.ActiveItemId);
                row.Show(_activity.Of(item.Id));
                row.Subagents = _subagentLists.GetValueOrDefault(item.Id);
                rows.Add(row);
            }
            Reconcile(Items, rows);

            if (HasWorkspaces)
            {
                BuildWorkspaceGroups(project, filter);
            }
        }
        else
        {
            Reconcile(Items, []);
        }
        BuildProjectNodes();
        RefreshStatusCounts();
        if (CurrentNode is { } currentNode)
        {
            _ = EnsureNodeHistoryAsync(currentNode);
        }
        // Tabs opened or closed, a filter typed: the loaded history rows follow the live sessions (opening a tab
        // folds its row away, closing one brings it back) — reconciled from the cached read, rows keep their identity.
        foreach (var node in ProjectNodes.Where(n => n.HistoryLoaded))
        {
            if (_historyCache.TryGetValue(node.Id, out var cachedRead))
            {
                BuildHistoryRows(node, cachedRead);
            }
        }
        OnPropertyChanged(nameof(NoItems));
        OnPropertyChanged(nameof(CanCreateWorkspace));
        OnPropertyChanged(nameof(SectionHeaderText));
        NotifyDeviceState();
        rebuildWatch.Stop();
        LastRebuildMilliseconds = (int)rebuildWatch.ElapsedMilliseconds;
        RebuildCount++;
        OnPropertyChanged(nameof(LastRebuildMilliseconds));
        OnPropertyChanged(nameof(RebuildCount));
        if (!_historySwept)
        {
            _historySwept = true;
            _ = SweepRetainedSessionsAsync();
        }
        // Lists of items that are gone (closed, or another project's) go with them; a project switch builds them anew.
        foreach (var id in _subagentLists.Keys.Where(id => _projects.FindItem(id) is null).ToList())
        {
            _subagentLists.Remove(id);
        }

        if (project?.Id != _gitCheckedProjectId)
        {
            _gitCheckedProjectId = project?.Id;
            _ = RefreshGitStateAsync(project);
        }
    }

    private int _settingsRebuildGeneration;

    /// <summary>
    /// Settings writes arrive in bursts (theme, density, accent, a dragged sidebar width): rebuild once after the
    /// burst instead of tearing the tree down for every single write.
    /// </summary>
    private async void OnSettingsChanged()
    {
        var generation = ++_settingsRebuildGeneration;
        try
        {
            await Task.Delay(150);
        }
        catch (Exception)
        {
            return;
        }
        if (generation == _settingsRebuildGeneration)
        {
            UiContext.Run(Rebuild);
        }
    }

    /// <summary>The tree's node of the current project; null right after a device switch.</summary>
    public ProjectNodeViewModel? CurrentNode => ProjectNodes.FirstOrDefault(n => n.IsCurrent);

    private int _historyVersion;

    /// <summary>Reads a node's saved sessions once, the first time its project is unfolded (the current node's are
    /// read as soon as it becomes current). Re-reads only when a rebuilt node has no rows yet.</summary>
    public Task EnsureNodeHistoryAsync(ProjectNodeViewModel node)
    {
        return node.HistoryLoaded ? Task.CompletedTask : LoadNodeHistoryAsync(node);
    }

    /// <summary>
    /// Reads the sessions the agents saved in one project's folders (default directory and every worktree) and lists
    /// them in that project's node, newest first. Every agent whose sessions Octopus can read is included — installed
    /// or not: the point is to find past work, and the conversation can be read either way. Sessions that already have
    /// a tab are left out (their rows are the items). The reads run on the thread pool (the sources already wrap their
    /// file work in Task.Run); a newer read discards an older one's result.
    /// </summary>
    private async Task LoadNodeHistoryAsync(ProjectNodeViewModel node)
    {
        var loadWatch = System.Diagnostics.Stopwatch.StartNew();
        if (_agentSessions is null)
        {
            return;
        }
        var project = node.Project;
        if (!ProjectLocation.IsOnThisComputer(project) || !Directory.Exists(project.Path))
        {
            node.HistoryLoaded = true;
            node.NotifyHistoryChanged();
            return;
        }
        node.IsHistoryLoading = true;
        node.NotifyHistoryChanged();
        try
        {
            // Read once per project, then from the cache: a project switch back shows them without touching disk.
            if (!_historyCache.TryGetValue(project.Id, out var read))
            {
                // The default folder and every git worktree: sessions were saved per working directory.
                var scopes = new List<string> { project.Path };
                foreach (var ws in project.Workspaces)
                {
                    if (!string.IsNullOrEmpty(ws.Path) && Directory.Exists(ws.Path))
                    {
                        scopes.Add(ws.Path);
                    }
                }
                // Every readable agent (installed or not) over every scope, in parallel on the thread pool.
                var groups = await Task.WhenAll(
                    from agent in _catalog.Definitions
                    where _agentSessions.CanRead(agent.Id)
                    from scope in scopes
                    select LoadHistoryAgentAsync(agent, scope));
                var anyFromCache = groups.Any(g => g.FromCache);
                read = groups
                    .Where(g => g.Sessions is not null)
                    .SelectMany(g => g.Sessions!)
                    .DistinctBy(s => (s.AgentId, s.AccountDirectory, s.SessionId))
                    .OrderByDescending(s => s.UpdatedAt)
                    .ToList();
                _historyCache[project.Id] = read;
                if (anyFromCache)
                {
                    // The unfold was served (partly) from the persisted index: re-read the whole project in the
                    // background and swap the rows once, so new sessions appear without making the user wait.
                    _ = RefreshProjectHistoryAsync(project);
                }
            }
            BuildHistoryRows(node, read);
        }
        finally
        {
            loadWatch.Stop();
            LastHistoryLoadMilliseconds = (int)loadWatch.ElapsedMilliseconds;
            OnPropertyChanged(nameof(LastHistoryLoadMilliseconds));
            node.IsHistoryLoading = false;
            node.NotifyHistoryChanged();
        }
    }

    /// <summary>Turns the read sessions into the node's rows: sessions that already have a tab are left out (their
    /// rows are the items), a filter keeps only matching titles. Cheap enough to run on every rebuild from the cache.</summary>
    private void BuildHistoryRows(ProjectNodeViewModel node, IReadOnlyList<AgentSessionInfo> read)
    {
        var project = node.Project;
        var filter = Filter.Trim();
        var live = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in project.Items.Where(i => i.Kind == ProjectItemKind.Agent))
        {
            if (item.AcpSessionId is { Length: > 0 }) live.Add(item.AcpSessionId);
            if (item.Launch?.SessionId is { Length: > 0 }) live.Add(item.Launch.SessionId);
        }
        var now = DateTimeOffset.Now;
        // The status pills ask what is running or waiting: past sessions have no state, so only "All" lists them.
        if (StatusFilter != PanelStatusFilter.All)
        {
            node.HistorySessions.Clear();
            node.HistoryLoaded = true;
            node.NotifyHistoryChanged();
            return;
        }
        // Starred first, then the setting's field: "recently updated" (default) or "recently created".
        var sortByCreated = _settings?.Current.History.SortBy == Octopus.Core.Settings.HistorySortValues.Created;
        var ordered = read
            .OrderByDescending(s => _historyStore?.IsStarred(s.AgentId, s.SessionId) == true)
            .ThenByDescending(s => sortByCreated ? s.StartedAt : s.UpdatedAt)
            .Where(s => !live.Contains(s.SessionId))
            .Where(s => filter.Length == 0 || s.Title.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        // Reconcile, don't rebuild: a row that is already listed keeps its instance (and with it its view and its
        // edit state), so closing the tab that owned a session brings the row back without a flicker, and opening
        // one folds its row away. New sessions get a row; gone ones lose theirs.
        var existing = new Dictionary<(string AgentId, string SessionId), SessionHistoryRowViewModel>();
        foreach (var row in node.HistorySessions)
        {
            existing[(row.AgentId, row.Info.SessionId)] = row;
        }
        var desired = new List<SessionHistoryRowViewModel>(ordered.Count);
        foreach (var s in ordered)
        {
            desired.Add(existing.TryGetValue((s.AgentId, s.SessionId), out var row)
                ? row
                : new SessionHistoryRowViewModel(project.Id, s, _catalog.Find(s.AgentId)?.Name ?? s.AgentId, RelativeTime.Format(s.UpdatedAt, now), ResumeSessionAsync, DeleteSessionAsync, _historyStore, _ => SortHistoryRows(node)));
        }
        for (var i = node.HistorySessions.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(node.HistorySessions[i])) node.HistorySessions.RemoveAt(i);
        }
        for (var i = 0; i < desired.Count; i++)
        {
            if (i < node.HistorySessions.Count && ReferenceEquals(node.HistorySessions[i], desired[i])) continue;
            var at = node.HistorySessions.IndexOf(desired[i]);
            if (at >= 0) node.HistorySessions.Move(at, i);
            else node.HistorySessions.Insert(i, desired[i]);
        }
        node.HistoryLoaded = true;
        node.NotifyHistoryChanged();
    }

    /// <summary>Re-sorts one node's history rows after a star or a rename: starred rows float to the top, the rest keeps the setting's order.</summary>
    private void SortHistoryRows(ProjectNodeViewModel node)
    {
        var sortByCreated = _settings?.Current.History.SortBy == Octopus.Core.Settings.HistorySortValues.Created;
        var ordered = node.HistorySessions
            .OrderByDescending(r => r.IsStarred)
            .ThenByDescending(r => sortByCreated ? r.Info.StartedAt : r.Info.UpdatedAt)
            .ToList();
        for (var i = 0; i < ordered.Count; i++)
        {
            node.HistorySessions.Move(node.HistorySessions.IndexOf(ordered[i]), Math.Min(i, node.HistorySessions.Count - 1));
        }
        node.RefreshVisibleHistory();
    }

    /// <summary>Tests: re-applies the sort setting to one node's rows, the same path a settings change takes.</summary>
    internal void SortHistoryRowsForTests(ProjectNodeViewModel node) => SortHistoryRows(node);

    /// <summary>The variables the agent would get without a chosen account: the login environment, then its profile.</summary>
    private async Task<IReadOnlyDictionary<string, string>> InheritedEnvAsync(Core.Agents.AgentDefinition agent)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_login is not null)
        {
            try
            {
                foreach (var (key, value) in await _login.GetAsync())
                {
                    environment[key] = value;
                }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or TimeoutException)
            {
                // Without the login environment the process's own stands in.
            }
        }
        if (environment.Count == 0)
        {
            foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is string key && entry.Value is string value)
                {
                    environment[key] = value;
                }
            }
        }
        if (_settings is not null)
        {
            foreach (var (key, value) in _settings.Current.Agents.ProfileOf(agent.Id).Env)
            {
                environment[key] = value;
            }
        }
        return environment;
    }

    /// <summary>
    /// One agent's saved sessions in one folder. The persisted index serves the first unfold after a restart without
    /// touching disk (validated per file mtime); the caller re-reads the whole project in the background when that
    /// happened. Unreadable files are skipped, never fatal.
    /// </summary>
    private async Task<(IReadOnlyList<AgentSessionInfo>? Sessions, bool FromCache)> LoadHistoryAgentAsync(Core.Agents.AgentDefinition agent, string scope)
    {
        try
        {
            if (_historyStore is not null && _historyStore.TryGetSessions(agent.Id, scope, out var cached))
            {
                return (cached, true);
            }
            return (await ReadScopeAsync(agent, scope), false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return (null, false);
        }
    }

    /// <summary>Reads one agent's sessions in one scope from the agents' folders and refreshes the persisted index with them.</summary>
    private async Task<IReadOnlyList<AgentSessionInfo>?> ReadScopeAsync(Core.Agents.AgentDefinition agent, string scope)
    {
        var group = await _agentSessions!.ListAsync(agent, scope);
        var sessions = group.Accounts.SelectMany(a => a.Sessions).ToList();
        _historyStore?.SaveSessions(agent.Id, scope, sessions);
        return sessions;
    }

    /// <summary>
    /// Re-reads a whole project's sessions (every agent, every scope, straight from disk) and swaps the project's
    /// cached read and its rows once, when it is still listing them. The unfold was served from the persisted
    /// index; this keeps it honest without making the user wait. One swap at the end: no per-scope overwriting that
    /// would briefly show only one agent's sessions.
    /// </summary>
    private async Task RefreshProjectHistoryAsync(Core.Projects.Project project)
    {
        if (_agentSessions is null) return;
        try
        {
            var scopes = new List<string> { project.Path };
            foreach (var ws in project.Workspaces)
            {
                if (!string.IsNullOrEmpty(ws.Path) && Directory.Exists(ws.Path)) scopes.Add(ws.Path);
            }
            var groups = await Task.WhenAll(
                from agent in _catalog.Definitions
                where _agentSessions.CanRead(agent.Id)
                from scope in scopes
                select ReadScopeAsync(agent, scope));
            var read = groups
                .Where(g => g is not null)
                .SelectMany(g => g!)
                .DistinctBy(s => (s.AgentId, s.AccountDirectory, s.SessionId))
                .OrderByDescending(s => s.UpdatedAt)
                .ToList();
            UiContext.Run(() =>
            {
                _historyCache[project.Id] = read;
                var node = ProjectNodes.FirstOrDefault(n => n.Id == project.Id);
                if (node is not null && node.HistoryLoaded)
                {
                    BuildHistoryRows(node, read);
                }
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // A failed refresh keeps the indexed view: the next unfold tries again.
        }
    }

    /// <summary>
    /// Deletes saved sessions older than the retention setting (starred ones are always kept). Runs once per start,
    /// after the first tree build, and only when a retention is configured at all; the row and the cached read go
    /// with every deleted file.
    /// </summary>
    private async Task SweepRetainedSessionsAsync()
    {
        if (_agentSessions is null) return;
        int retentionDays;
        try
        {
            retentionDays = _settings?.Current.History.RetentionDays ?? 0;
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        if (retentionDays <= 0) return;
        var cutoff = DateTimeOffset.Now.AddDays(-retentionDays);
        foreach (var project in _projects.Projects.Where(ProjectLocation.IsOnThisComputer))
        {
            if (!Directory.Exists(project.Path)) continue;
            var scopes = new List<string> { project.Path };
            foreach (var ws in project.Workspaces)
            {
                if (!string.IsNullOrEmpty(ws.Path) && Directory.Exists(ws.Path)) scopes.Add(ws.Path);
            }
            foreach (var agent in _catalog.Definitions)
            {
                if (!_agentSessions.CanRead(agent.Id)) continue;
                foreach (var scope in scopes)
                {
                    AgentSessionGroup group;
                    try
                    {
                        group = await _agentSessions.ListAsync(agent, scope);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        continue;
                    }
                    foreach (var s in group.Accounts.SelectMany(a => a.Sessions))
                    {
                        if (s.UpdatedAt >= cutoff) continue;
                        if (_historyStore?.IsStarred(s.AgentId, s.SessionId) == true) continue;
                        try
                        {
                            await _agentSessions.DeleteAsync(s);
                            _historyStore?.Forget(s.AgentId, s.SessionId);
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
                        {
                            // One session that cannot be deleted does not stop the sweep.
                        }
                    }
                }
            }
            // The sweep ran on disk: the caches it invalidated are read anew on the next unfold.
            _historyCache.Remove(project.Id, out _);
            UiContext.Run(() =>
            {
                var node = ProjectNodes.FirstOrDefault(n => n.Id == project.Id);
                node?.ResetHistory();
            });
        }
    }

    /// <summary>
    /// Deletes a history row's session from the agent's storage (the file it was saved in), and the row
    /// and the cached read go with it: the history shows exactly what is on disk.</summary>
    private async Task DeleteSessionAsync(SessionHistoryRowViewModel row)
    {
        if (_agentSessions is null)
        {
            return;
        }
        // The file is gone for good: the confirm dialog names the agent and the fact.
        if (_dialogs is not null)
        {
            var agentName = _catalog.Find(row.Info.AgentId)?.Name ?? row.Info.AgentId;
            var confirmed = await _dialogs.ConfirmDeleteSessionAsync(
                row.AgentId, agentName, row.DisplayTitle, row.WhenText);
            if (!confirmed)
            {
                return;
            }
        }
        row.IsDeleting = true;
        try
        {
            await _agentSessions.DeleteAsync(row.Info);
            _historyStore?.Forget(row.AgentId, row.Info.SessionId);
            if (_historyCache.TryGetValue(row.ProjectId, out var cached))
            {
                _historyCache[row.ProjectId] =
                    [.. cached.Where(s => !(string.Equals(s.AgentId, row.Info.AgentId, StringComparison.Ordinal)
                        && string.Equals(s.SessionId, row.Info.SessionId, StringComparison.Ordinal)))];
            }
            var node = ProjectNodes.FirstOrDefault(n => n.Id == row.ProjectId);
            if (node?.HistorySessions.Remove(row) == true)
            {
                node.NotifyHistoryChanged();
            }
        }
        finally
        {
            row.IsDeleting = false;
        }
    }

    /// <summary>
    /// Continues a history row's session: its tab still open just activates; otherwise the agent starts with the
    /// saved session id (and the account and environment the session belongs to), so the conversation's history and
    /// the input box are right there in the main window — typing continues the session. An agent that cannot run
    /// (not installed, or the project cannot start agents) falls back to the conversation as a document.
    /// </summary>
    private async Task ResumeSessionAsync(SessionHistoryRowViewModel row)
    {
        var info = row.Info;
        var target = _projects.Projects.FirstOrDefault(pr => pr.Id == row.ProjectId);
        if (target is null)
        {
            return;
        }
        // A tab for the session is already open: switching projects and tabs, nothing starts.
        var live = target.Items.FirstOrDefault(i => i.Kind == ProjectItemKind.Agent
            && (string.Equals(i.AcpSessionId, info.SessionId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(i.Launch?.SessionId, info.SessionId, StringComparison.OrdinalIgnoreCase)));
        if (live is not null)
        {
            _projects.ActivateItem(live.Id);
            return;
        }
        var agent = _catalog.Find(info.AgentId);
        if (agent is null
            || _agentSessions is null
            || _agentScanner?.Find(agent.Id) is null
            || !ProjectLocation.CanRunAgents(target))
        {
            await ShowSessionAsync(row);
            return;
        }
        row.IsBusy = true;
        try
        {
            // The tab belongs to the session's own project: switch when another one is current.
            if (_projects.Current?.Id != row.ProjectId)
            {
                _projects.SetCurrent(row.ProjectId);
            }
            var env = _agentSessions.AccountEnvironment(agent, info.AccountDirectory, await InheritedEnvAsync(agent));
            var item = _opener.OpenAgent(
                agent.Id,
                new Core.Agents.AgentLaunchOptions { SessionId = info.SessionId, Env = env },
                IItemOpener.DefaultWorkspaceId);
            if (item is null)
            {
                await ShowSessionAsync(row);
                return;
            }
            if (!string.IsNullOrWhiteSpace(info.Title)
                && !string.Equals(info.Title, info.SessionId, StringComparison.OrdinalIgnoreCase))
            {
                _projects.SetItemTitle(item.Id, info.Title);
            }
            _historyCache.Remove(row.ProjectId);
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    /// <summary>Starts a new session in a project the tree points at: the default agent, or a terminal when none
    /// can run. The project becomes the current one, so the new tab lands in it.</summary>
    public void StartSession(ProjectNodeViewModel node)
    {
        if (_projects.Current?.Id != node.Id)
        {
            _projects.SetCurrent(node.Id);
        }
        if (_opener.OpenDefaultAgent() is null && ProjectLocation.CanRunAgents(node.Project))
        {
            _opener.OpenTerminal();
        }
    }

    /// <summary>
    /// Opens a history row's conversation in the main window: the transcript is rendered to a Markdown document in
    /// the cache directory and opened as the project's file tab (switching to the row's project first, since a tab
    /// always belongs to one). The tab shows the whole conversation — user and assistant turns and tool calls.
    /// </summary>
    private async Task ShowSessionAsync(SessionHistoryRowViewModel row)
    {
        if (_agentSessions is null)
        {
            return;
        }
        row.IsBusy = true;
        try
        {
            var transcript = await _agentSessions.ReadAsync(row.Info);
            var path = WriteSessionView(transcript);
            if (path is null)
            {
                return;
            }
            // The document tab belongs to the session's own project: switch when another one is current.
            if (_projects.Current?.Id != row.ProjectId)
            {
                _projects.SetCurrent(row.ProjectId);
            }
            var item = _opener.OpenFile(path);
            if (item is not null && !string.IsNullOrWhiteSpace(row.DisplayTitle))
            {
                _projects.SetItemTitle(item.Id, row.DisplayTitle);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // An unreadable session file: the row stays, nothing opens.
        }
        finally
        {
            row.IsBusy = false;
        }
    }

    /// <summary>Renders the transcript to Markdown and writes it to the cache directory; null when the write fails.</summary>
    private string? WriteSessionView(SessionTranscript transcript)
    {
        try
        {
            var dir = Path.Combine(_paths?.CacheDirectory ?? Path.Combine(Path.GetTempPath(), "octopus"), "session-views");
            var id = string.Concat(row_id(transcript.Session.SessionId));
            if (id.Length == 0)
            {
                id = "session";
            }
            var file = $"{transcript.Session.AgentId}-{id}.md";
            var path = Path.Combine(dir, file);
            var markdown = RenderSessionMarkdown(transcript);
            Directory.CreateDirectory(dir);
            File.WriteAllText(path, markdown);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IEnumerable<char> row_id(string sessionId)
    {
        foreach (var c in sessionId.TakeLast(12))
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_')
            {
                yield return c;
            }
        }
    }

    private string RenderSessionMarkdown(SessionTranscript transcript)
    {
        var info = transcript.Session;
        var agentName = _catalog.Find(info.AgentId)?.Name ?? info.AgentId;
        var title = string.IsNullOrWhiteSpace(info.Title) ? info.SessionId : info.Title;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"# {title.Replace("#", string.Empty).Trim()}");
        sb.AppendLine();
        sb.AppendLine($"**{agentName}** · {RelativeTime.Format(info.UpdatedAt, DateTimeOffset.Now)} · {info.MessageCount} 条消息 · `{info.SessionId}`");
        sb.AppendLine();
        foreach (var turn in transcript.Turns)
        {
            switch (turn.Role)
            {
                case SessionTurnRole.User:
                    sb.AppendLine($"## 👤 {AppLangResources.Get(AppLangResourceKind.SessionViewYou)}");
                    sb.AppendLine(EscapeMarkdownLines(turn.Text));
                    sb.AppendLine();
                    break;
                case SessionTurnRole.Assistant:
                    sb.AppendLine($"## 🤖 {AppLangResources.Get(AppLangResourceKind.SessionViewAssistant)}");
                    sb.AppendLine(EscapeMarkdownLines(turn.Text));
                    sb.AppendLine();
                    break;
                case SessionTurnRole.Tool:
                    var input = FirstMarkdownLine(turn.Text);
                    sb.AppendLine(turn.ToolName is { Length: > 0 }
                        ? $"> 🔧 **{turn.ToolName}** `{input}`"
                        : $"> 🔧 `{input}`");
                    sb.AppendLine();
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>A paragraph of conversation text: blank lines collapse, single newlines stay line breaks.</summary>
    private static string EscapeMarkdownLines(string text)
    {
        var trimmed = string.Join("\n\n", text.Split(["\n\n"], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return trimmed.Replace("\n", "  \n");
    }

    private static string FirstMarkdownLine(string text)
    {
        text = text.Trim();
        var nl = text.IndexOfAny(['\n', '\r']);
        return (nl > 0 ? text[..nl] : text).Replace("`", "'").TrimEnd();
    }

    /// <summary>Folds or unfolds a project's node and remembers the choice for the next rebuild. Unfolding reads
    /// the project's saved sessions once, so the history is there with the items.</summary>
    public void ToggleNode(ProjectNodeViewModel node)
    {
        node.IsExpanded = !node.IsExpanded;
        _nodeExpanded[node.Id] = node.IsExpanded;
        if (node.IsExpanded)
        {
            _ = EnsureNodeHistoryAsync(node);
        }
    }

    private void OnItemActivityChanged(string id)
    {
        var activity = _activity.Of(id);
        Items.FirstOrDefault(r => r.Id == id)?.Show(activity);
        ProjectNodes.SelectMany(n => n.Items).FirstOrDefault(r => r.Id == id)?.Show(activity);
        // The owning node's badges (spinner / yellow dot / green dot) follow the row.
        var node = ProjectNodes.FirstOrDefault(n => n.Items.Any(r => r.Id == id))
            ?? (Items.Any(r => r.Id == id) ? CurrentNode : null);
        node?.RefreshActivity();
        // A row started working, stopped to ask or failed: with a status filter the visible rows change with it.
        if (StatusFilter != PanelStatusFilter.All)
        {
            Rebuild();
            return;
        }
        RefreshStatusCounts();
    }

    /// <summary>
    /// Rebuilds the tree of every project on the device: the current project's node stays open with the details and
    /// the panel's own items; the others get item rows of their own (clicking one activates it, which switches the
    /// project). A filter auto-opens the projects it matches and hides the rows it does not.
    /// </summary>
    private void BuildProjectNodes()
    {
        var filter = Filter.Trim();
        var desired = new List<ProjectNodeViewModel>(_projects.Projects.Count);
        foreach (var project in _projects.Projects)
        {
            var isCurrent = project.Id == ProjectId;
            var expanded = isCurrent || _nodeExpanded.GetValueOrDefault(project.Id);
            var chip = _rail?.BuildChip(project, isCurrent);
            var node = ProjectNodes.FirstOrDefault(n => n.Id == project.Id);
            if (node is null)
            {
                node = new ProjectNodeViewModel(project, this, isCurrent, expanded, ToggleNode, chip);
            }
            else
            {
                var moved = !string.Equals(node.Path, project.Path, StringComparison.Ordinal);
                node.Apply(project, isCurrent, expanded, chip);
                if (moved)
                {
                    // The folder changed: the rows and the saved sessions read for the old one are not this project's.
                    node.ResetHistory();
                    _historyCache.Remove(project.Id);
                }
            }

            if (isCurrent)
            {
                // The current project's rows live in the panel's own list (its details); the node keeps none.
                if (node.Items.Count > 0)
                {
                    Reconcile(node.Items, []);
                }
            }
            else
            {
                ReconcileNodeItems(node, project, filter);
                // A match folds the project open so the found rows are in sight.
                if (filter.Length > 0 && node.Items.Count > 0)
                {
                    node.IsExpanded = true;
                }
            }
            node.RefreshActivity();
            desired.Add(node);
        }
        Reconcile(ProjectNodes, desired);

        // A project that is gone has no node left to serve its cached read.
        foreach (var id in _historyCache.Keys.Where(id => _projects.Projects.All(p => p.Id != id)).ToList())
        {
            _historyCache.Remove(id);
        }
    }

    /// <summary>Rebuilds one non-current node's rows in place: the rows it already has are updated, not replaced.</summary>
    private void ReconcileNodeItems(ProjectNodeViewModel node, Project project, string filter)
    {
        var rows = new List<ItemRowViewModel>(node.Items.Count);
        foreach (var item in project.Items)
        {
            if (item.Kind is not (ProjectItemKind.Agent or ProjectItemKind.Terminal))
            {
                continue;
            }
            var wsBranch = item.WorkspaceId is { } wid ? _projects.FindWorkspace(project, wid)?.Branch : null;
            if (filter.Length > 0
                && !item.DisplayTitle.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && (wsBranch is null || !wsBranch.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            if (!MatchesStatus(item.Id))
            {
                continue;
            }
            var row = node.Items.FirstOrDefault(r => r.Id == item.Id) ?? NewItemRow(project, item);
            row.Apply(item, SubtitleOf(project, item), item.Id == project.ActiveItemId);
            row.Show(_activity.Of(item.Id));
            rows.Add(row);
        }
        Reconcile(node.Items, rows);
    }

    private ItemRowViewModel NewItemRow(Project project, ProjectItem item) =>
        new(item,
            SubtitleOf(project, item),
            item.Id == project.ActiveItemId,
            r => _projects.ActivateItem(r.Id),
            (r, title) => _projects.RenameItem(r.Id, title),
            r => _workspace.RestartItemAsync(r.Id),
            r => _workspace.MoveToNewGroup(r.Id),
            r => _workspace.CloseItemAsync(r.Id));

    /// <summary>
    /// Makes <paramref name="target"/> hold exactly <paramref name="desired"/> without dropping the entries both
    /// share: existing rows keep their identity, so their views and their expansion state stay.
    /// </summary>
    private static void Reconcile<T>(ObservableCollection<T> target, IReadOnlyList<T> desired) where T : class
    {
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!desired.Contains(target[i]))
            {
                target.RemoveAt(i);
            }
        }
        for (var i = 0; i < desired.Count; i++)
        {
            var entry = desired[i];
            if (i < target.Count && ReferenceEquals(target[i], entry))
            {
                continue;
            }
            var at = target.IndexOf(entry);
            if (at >= 0)
            {
                target.Move(at, i);
            }
            else
            {
                target.Insert(i, entry);
            }
        }
    }

    private void BuildWorkspaceGroups(Project project, string filter)
    {
        var home = _workspaces?.HomeDirectory;
        var defaultTitle = string.IsNullOrWhiteSpace(DefaultBranchName)
            ? AppLangResources.Get(AppLangResourceKind.WorkspaceDefaultName)
            : AppLangResources.Format(AppLangResourceKind.WorkspaceDefaultWithBranch, DefaultBranchName);
        var defaultItems = Items.Where(r => string.IsNullOrEmpty(r.Item.WorkspaceId)).ToList();
        var defaultExpanded = !_defaultCollapsed.GetValueOrDefault(project.Id, false);
        WorkspaceGroups.Add(new WorkspaceGroupViewModel(
            workspace: null,
            displayName: defaultTitle,
            fullPath: project.Path,
            shortPath: WorkspacePaths.FormatHomePath(project.Path, home),
            isExpanded: defaultExpanded,
            items: defaultItems,
            onCollapsedChanged: (_, collapsed) => _defaultCollapsed[project.Id] = collapsed,
            reveal: g => _fileOpener?.Reveal(g.FullPath)));

        foreach (var ws in project.Workspaces)
        {
            var groupItems = Items.Where(r => r.Item.WorkspaceId == ws.Id).ToList();
            if (filter.Length > 0
                && groupItems.Count == 0
                && !ws.DisplayName.Contains(filter, StringComparison.OrdinalIgnoreCase)
                && (ws.Task?.Key is null || !ws.Task.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            WorkspaceGroups.Add(new WorkspaceGroupViewModel(
                workspace: ws,
                displayName: ws.DisplayName,
                fullPath: ws.Path,
                shortPath: WorkspacePaths.FormatHomePath(ws.Path, home),
                isExpanded: !ws.IsCollapsed,
                items: groupItems,
                onCollapsedChanged: (g, collapsed) =>
                {
                    if (g.Workspace is not null) _projects.SetWorkspaceCollapsed(project, g.Workspace.Id, collapsed);
                },
                reveal: g => _fileOpener?.Reveal(g.FullPath),
                openTask: g =>
                {
                    if (!string.IsNullOrWhiteSpace(g.TaskUrl)) _fileOpener?.OpenUrl(g.TaskUrl);
                },
                remove: g => _workspaces is not null && g.Workspace is not null
                    ? _workspaces.RemoveWithConfirmAsync(project, g.Workspace)
                    : Task.CompletedTask,
                togglePin: (g, pinned) =>
                {
                    if (g.Workspace is not null) _projects.SetWorkspacePinned(project, g.Workspace.Id, pinned);
                }));
        }
    }

    private async Task RefreshGitStateAsync(Project? project)
    {
        var version = ++_gitCheckVersion;
        if (project is null || !ProjectLocation.IsOnThisComputer(project) || _git is null || !Directory.Exists(project.Path))
        {
            IsGitProject = false;
            DefaultBranchName = null;
            return;
        }
        var root = await _git.FindRepositoryRootAsync(project.Path).ConfigureAwait(false);
        if (version != _gitCheckVersion) return;
        if (root is null)
        {
            UiContext.PostToUi(() =>
            {
                if (version != _gitCheckVersion) return;
                IsGitProject = false;
                DefaultBranchName = null;
            });
            return;
        }
        var status = await _git.GetStatusAsync(root).ConfigureAwait(false);
        if (version != _gitCheckVersion) return;
        UiContext.PostToUi(() =>
        {
            if (version != _gitCheckVersion) return;
            IsGitProject = true;
            var newBranch = status?.Branch;
            var branchChanged = DefaultBranchName != newBranch;
            DefaultBranchName = newBranch;
            if (branchChanged && HasWorkspaces) Rebuild();
        });
        if (_workspaces is not null)
        {
            await _workspaces.SyncAsync(project).ConfigureAwait(false);
        }
    }

    /// <summary>Creates, updates or drops the subagent list of an item, and hands it to the item's row.</summary>
    private void SyncSubagents(string itemId)
    {
        var runs = _subagents!.Of(itemId);
        if (!_subagentLists.TryGetValue(itemId, out var list))
        {
            if (runs.Count == 0)
            {
                return;
            }
            list = new SubagentListViewModel(
                () => _projects.ActivateItem(itemId),
                subId => WeakReferenceMessenger.Default.Send(new FocusSubagentRequested(itemId, subId)));
            _subagentLists[itemId] = list;
        }
        list.Sync(runs, DateTimeOffset.Now);
        if (Items.FirstOrDefault(r => r.Id == itemId) is { } row)
        {
            row.Subagents = list;
        }
    }

    /// <summary>Combines the non-default / multi-account label (if any) with the model's short name.</summary>
    private string? SubtitleOf(Project project, ProjectItem item)
    {
        var model = ModelNameOf(item);
        var account = AccountBadgeOf(project, item);
        if (string.IsNullOrEmpty(account)) return model;
        if (string.IsNullOrEmpty(model)) return account;
        return $"{account} · {model}";
    }

    private string? AccountBadgeOf(Project project, ProjectItem item)
    {
        if (item.Kind != ProjectItemKind.Agent || item.AgentId is null || _accounts is null || _settings is null)
        {
            return null;
        }
        var definition = _catalog.Find(item.AgentId);
        if (definition?.Accounts is null) return null;
        var list = _accounts.GetAccounts(definition);
        if (list.Count < 2) return null;

        var profile = _settings.Current.Agents.ProfileOf(definition.Id);
        var resolved = _accounts.Resolve(definition, profile, project, item.Launch);
        if (resolved.Account is not { } acc) return null;
        return acc.IsDefaultOrigin && acc.Label == "Default"
            ? AppLangResources.Get(AppLangResourceKind.AccountDefaultName)
            : acc.Label;
    }

    /// <summary>The model's short name: its label without the agent's own name in front ("Fable 5.2"), or the custom id.</summary>
    private string? ModelNameOf(ProjectItem item)
    {
        var model = item.Launch?.Model;
        if (item.Kind != ProjectItemKind.Agent || string.IsNullOrEmpty(model))
        {
            return null;
        }
        var definition = item.AgentId is null ? null : _catalog.Find(item.AgentId);
        var label = definition?.Capabilities.Model?.Options.FirstOrDefault(o => o.Id == model)?.LabelFor(AgentLanguage.Current) ?? model;
        var words = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var first = definition?.Name.Split(' ')[0];
        return words.Length > 1 && first is not null && string.Equals(words[0], first, StringComparison.OrdinalIgnoreCase)
            ? string.Join(' ', words.Skip(1))
            : label;
    }
}
