using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Octopus.App.Common;
using Octopus.App.Explorer.Files;
using Octopus.App.Localization;
using Octopus.Core.Projects;
using TKCode.Arc.Icons.Lucide;

namespace Octopus.App.Sidebar;

/// <summary>
/// One project of the sidebar tree: a collapsible header row (the project's tile, name and activity badges) and,
/// when open, the project's item rows. The current project's node carries the details (name editor, path, the
/// reorderable item list, the workspace tree and the session history) through <see cref="Details"/>: null for the
/// others, so their heavy controls are never built.
/// </summary>
public sealed partial class ProjectNodeViewModel : ObservableObject
{
    private readonly Action<ProjectNodeViewModel> _toggle;

    public ProjectNodeViewModel(
        Project project,
        ProjectPanelViewModel panel,
        bool isCurrent,
        bool isExpanded,
        Action<ProjectNodeViewModel> toggle,
        ProjectChipViewModel? chip = null,
        Bitmap? image = null)
    {
        Panel = panel;
        _toggle = toggle;
        Apply(project, isCurrent, isExpanded, chip, image);
    }

    /// <summary>
    /// Points a node (new or reused) at the project's current state. Reusing the node keeps its item rows and its
    /// loaded session history, so a rebuild does not throw them away and read the agents' folders again.
    /// </summary>
    public void Apply(Project project, bool isCurrent, bool isExpanded, ProjectChipViewModel? chip, Bitmap? image = null)
    {
        Project = project;
        Chip = chip;
        Name = project.Name;
        FolderName = FolderNameOf(project.Path);
        Path = project.Path;
        Initial = InitialOf(project.Name);
        Background = image is not null
            ? Brushes.Transparent
            : (Color.TryParse(project.Color, out var color) ? new SolidColorBrush(color) : Brushes.Gray);
        Image = image;
        IconKind = ProjectIcons.Parse(project.Icon);
        Pixel = PixelIcons.Parse(project.Icon);
        IsCurrent = isCurrent;
        IsExpanded = isExpanded;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(FolderName));
        OnPropertyChanged(nameof(Path));
        OnPropertyChanged(nameof(Initial));
        OnPropertyChanged(nameof(Background));
        OnPropertyChanged(nameof(Image));
        OnPropertyChanged(nameof(HasImage));
        OnPropertyChanged(nameof(IconKind));
        OnPropertyChanged(nameof(ShowIcon));
        OnPropertyChanged(nameof(Pixel));
        OnPropertyChanged(nameof(ShowPixel));
        OnPropertyChanged(nameof(ShowInitial));
        OnPropertyChanged(nameof(Chip));
    }

    public Project Project { get; private set; } = null!;
    /// <summary>The panel: the current project's details (name, path, items, workspace groups) bind through it.</summary>
    public ProjectPanelViewModel Panel { get; }

    public string Id => Project.Id;
    public string Name { get; private set; } = "";
    /// <summary>The folder the project points at (its last path segment): what the tree row shows, so the sidebar
    /// reads as a list of folders rather than of (possibly renamed) projects.</summary>
    public string FolderName { get; private set; } = "";
    public string Path { get; private set; } = "";
    public string Initial { get; private set; } = "";
    /// <summary>The small tile's fill: the project's color, or transparent when it uses a custom picture.</summary>
    public IBrush Background { get; private set; } = Brushes.Transparent;
    /// <summary>The project's picture thumbnail; shown instead of the color, the icon and the initial.</summary>
    public Bitmap? Image { get; private set; }
    public bool HasImage => Image is not null;
    /// <summary>The project's chosen Lucide icon; null for none (or a pixel icon).</summary>
    public LucideIconKind? IconKind { get; private set; }
    /// <summary>The project's chosen built-in pixel icon; null for none.</summary>
    public PixelIcon? Pixel { get; private set; }
    public bool ShowIcon => !HasImage && IconKind is not null;
    public bool ShowPixel => !HasImage && Pixel is not null;
    public bool ShowInitial => !HasImage && IconKind is null && Pixel is null;

    /// <summary>The square of the current project: the header row carries the accent.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Details))]
    public partial bool IsCurrent { get; set; }
    /// <summary>Open: the project's rows are listed under the header.</summary>
    [ObservableProperty] public partial bool IsExpanded { get; set; }

    /// <summary>The details block, built only for the current project (the content control stays empty otherwise).</summary>
    public ProjectPanelViewModel? Details => IsCurrent ? Panel : null;

    /// <summary>The project's menu (rename, icon, groups, accounts, reveal, remove): what the rail's square had.
    /// Null when the rail view model is not around (tests).</summary>
    public ProjectChipViewModel? Chip { get; private set; }

    /// <summary>The project's past sessions: what the agents saved in its folders. Loaded once, the first time the
    /// node is unfolded; clicking a row opens the conversation in the main window.</summary>
    public ObservableCollection<SessionHistoryRowViewModel> HistorySessions { get; } = [];

    /// <summary>True while the project's saved sessions are being read.</summary>
    [ObservableProperty] public partial bool IsHistoryLoading { get; set; }
    /// <summary>The history section folds like the project does; open by default.</summary>
    [ObservableProperty] public partial bool HistoryExpanded { get; set; } = true;
    /// <summary>True once the sessions were read; re-unfolding shows them without reading again.</summary>
    [ObservableProperty] public partial bool HistoryLoaded { get; set; }
    public bool HasHistory => HistoryLoaded && (IsHistoryLoading || HistorySessions.Count > 0);
    public int HistoryCount => HistorySessions.Count;

    /// <summary>How many saved sessions the section lists before the "show more" row appears (Codex's preview count).</summary>
    public const int HistoryPreviewLimit = 5;

    /// <summary>True when every saved session is listed; false keeps the Codex-style preview of the first five.</summary>
    [ObservableProperty] public partial bool HistoryShowAll { get; set; }

    /// <summary>More saved sessions than the preview holds: the section offers a "show more" row.</summary>
    public bool HasMoreHistory => HistorySessions.Count > HistoryPreviewLimit;

    /// <summary>
    /// The rows the section lists: the first five, or all of them once expanded. A stable collection (not a list built
    /// on every read) so the rows' containers survive a rebuild; <see cref="RefreshVisibleHistory"/> replaces it only
    /// when the visible rows really changed.
    /// </summary>
    private readonly BatchObservableCollection<SessionHistoryRowViewModel> _visibleHistorySessions = [];

    public IReadOnlyList<SessionHistoryRowViewModel> VisibleHistorySessions => _visibleHistorySessions;

    /// <summary>The "show more" / "show less" row's text, following the language.</summary>
    public string HistoryToggleText => AppLangResources.Get(HistoryShowAll
        ? AppLangResourceKind.AgentGuiUserTurnCollapse
        : AppLangResourceKind.AgentGuiUserTurnExpand);

    [RelayCommand] private void ToggleHistory() => HistoryExpanded = !HistoryExpanded;

    [RelayCommand] private void ToggleHistoryShowAll() => HistoryShowAll = !HistoryShowAll;

    partial void OnHistoryShowAllChanged(bool value)
    {
        RefreshVisibleHistory();
        OnPropertyChanged(nameof(HistoryToggleText));
    }

    /// <summary>Rebuilds the visible rows when they differ: a single reset instead of clearing and re-adding one by one.</summary>
    public void RefreshVisibleHistory()
    {
        var count = HistoryShowAll ? HistorySessions.Count : Math.Min(HistorySessions.Count, HistoryPreviewLimit);
        var same = _visibleHistorySessions.Count == count;
        for (var i = 0; same && i < count; i++)
        {
            same = ReferenceEquals(_visibleHistorySessions[i], HistorySessions[i]);
        }
        if (same)
        {
            return;
        }
        var rows = new List<SessionHistoryRowViewModel>(count);
        for (var i = 0; i < count; i++)
        {
            rows.Add(HistorySessions[i]);
        }
        _visibleHistorySessions.ReplaceAll(rows);
    }

    /// <summary>Drops the loaded sessions after the project moved to another folder: the next expand reads them anew.</summary>
    public void ResetHistory()
    {
        HistorySessions.Clear();
        HistoryLoaded = false;
        IsHistoryLoading = false;
        HistoryShowAll = false;
        _visibleHistorySessions.ReplaceAll([]);
        NotifyHistoryChanged();
    }

    /// <summary>Notifies the history section's visibility after a read finished.</summary>
    public void NotifyHistoryChanged()
    {
        OnPropertyChanged(nameof(HasHistory));
        OnPropertyChanged(nameof(HistoryCount));
        OnPropertyChanged(nameof(HasMoreHistory));
        OnPropertyChanged(nameof(HistoryToggleText));
        RefreshVisibleHistory();
    }

    /// <summary>The project's terminals and agents (agents and terminals only, open files are tabs). Empty for the
    /// current project: its rows are the panel's own items, shared by reference for the activity counts.</summary>
    public ObservableCollection<ItemRowViewModel> Items { get; } = [];

    /// <summary>At least one agent or terminal runs in the project: the header shows a small spinner.</summary>
    [ObservableProperty] public partial bool IsWorking { get; private set; }
    /// <summary>An agent of the project stopped to ask the user: a yellow dot wins over the spinner.</summary>
    [ObservableProperty] public partial bool NeedsInput { get; private set; }
    /// <summary>A turn finished while the user was in another project: a green dot until the tab is viewed.</summary>
    [ObservableProperty] public partial bool IsDone { get; private set; }

    /// <summary>Recomputes the header badges from the rows shown for this project.</summary>
    public void RefreshActivity()
    {
        var rows = IsCurrent ? Panel.Items : Items;
        IsWorking = rows.Any(r => r.IsWorking);
        NeedsInput = rows.Any(r => r.NeedsAttention);
        IsDone = rows.Any(r => r.IsDone);
    }

    [RelayCommand] private void Toggle() => _toggle(this);

    private static string InitialOf(string name) =>
        string.IsNullOrWhiteSpace(name) ? "?" : char.ConvertFromUtf32(char.ConvertToUtf32(name.Trim(), 0)).ToUpperInvariant();

    /// <summary>The last segment of a path, for either separator (a project on an SSH host keeps forward slashes).</summary>
    private static string FolderNameOf(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var index = trimmed.LastIndexOfAny(['/', '\\']);
        return index >= 0 && index + 1 < trimmed.Length ? trimmed[(index + 1)..] : trimmed;
    }
}
