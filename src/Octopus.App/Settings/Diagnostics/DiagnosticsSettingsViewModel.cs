using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using Octopus.App.Localization;
using Octopus.App.Sidebar;
using Octopus.App.Common;
using Octopus.Platform;
using Octopus.Storage;

namespace Octopus.App.Settings.Diagnostics;

/// <summary>
/// The diagnostics page: what the sidebar's work cost the last time (its tree rebuilds and the session history
/// reads), where the session index and the stars live, and the button that drops the index and reads the agents'
/// folders again. Nothing here changes behavior: it shows what happened, and one cache can be reset.
/// </summary>
public sealed partial class DiagnosticsSettingsViewModel : ObservableObject
{
    private readonly ProjectPanelViewModel? _panel;
    private readonly IAppPaths? _paths;

    public DiagnosticsSettingsViewModel(ProjectPanelViewModel? panel = null, IAppPaths? paths = null)
    {
        _panel = panel;
        _paths = paths;
        _uptime = DateTime.Now - Process.GetCurrentProcess().StartTime;
    }

    /// <summary>How long the last full sidebar tree rebuild took.</summary>
    public int LastRebuildMilliseconds => _panel?.LastRebuildMilliseconds ?? 0;
    /// <summary>How many times the sidebar tree was rebuilt since the app started.</summary>
    public int RebuildCount => _panel?.RebuildCount ?? 0;
    /// <summary>How long the last session history read took (all agents of one project).</summary>
    public int LastHistoryLoadMilliseconds => _panel?.LastHistoryLoadMilliseconds ?? 0;

    private readonly TimeSpan _uptime;
    /// <summary>How long the app has been running.</summary>
    public string UptimeText =>
        _uptime.TotalMinutes < 60 ? string.Format(AppLangResources.Get(AppLangResourceKind.DiagnosticsUptimeMinutes), (int)_uptime.TotalMinutes)
        : string.Format(AppLangResources.Get(AppLangResourceKind.DiagnosticsUptimeHours), (int)_uptime.TotalHours);

    /// <summary>Where the persisted session index lives (the cache directory; safe to delete at any time).</summary>
    public string IndexPath => _paths is null ? "" : Path.Combine(_paths.CacheDirectory, "session-index.json");
    /// <summary>Where the stars and renames live (the data directory).</summary>
    public string MarksPath => _paths is null ? "" : Path.Combine(_paths.DataDirectory, "session-history.json");

    [ObservableProperty] public partial bool IndexRebuilt { get; private set; }

    /// <summary>Drops the persisted session index and makes the sidebar read the agents' folders again.</summary>
    [RelayCommand]
    private void RebuildSessionIndex()
    {
        WeakReferenceMessenger.Default.Send(new RebuildSessionIndexRequested());
        IndexRebuilt = true;
        _ = Task.Delay(2500).ContinueWith(_ => UiContext.Run(() => IndexRebuilt = false));
    }
}
