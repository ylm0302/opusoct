using Octopus.Core.Settings;

namespace Octopus.Storage;

internal static class SettingsNormalizer
{
    public static AppSettingsModel Normalize(AppSettingsModel? settings)
    {
        settings ??= new AppSettingsModel();
        settings.Appearance ??= new();
        settings.Sidebar ??= new();
        settings.Terminal ??= new();
        settings.Agents ??= new();
        settings.Updates ??= new();
        settings.Tray ??= new();
        settings.Remote ??= new();
        settings.Workspaces ??= new();
        settings.Workspaces.RootDirectory = string.IsNullOrWhiteSpace(settings.Workspaces.RootDirectory)
            ? null
            : settings.Workspaces.RootDirectory.Trim();
        settings.WorkspaceCleanup ??= new();
        settings.Experiments ??= new();
        settings.History ??= new();
        settings.AgentGui ??= new();
        settings.AgentGui.MentionExclude ??= new();
        settings.AgentGui.MentionExclude.Directories ??= [];
        settings.AgentGui.MentionExclude.Extensions ??= [];
        settings.AgentGui.MentionExclude.Custom ??= [];
        if (!HistorySortValues.IsKnown(settings.History.SortBy)) settings.History.SortBy = HistorySortValues.Updated;
        settings.History.RetentionDays = Math.Clamp(settings.History.RetentionDays, 0, 3650);
        if (!SendKeyValues.IsKnown(settings.AgentGui.SendKey)) settings.AgentGui.SendKey = SendKeyValues.Enter;
        if (!TimestampValues.IsKnown(settings.AgentGui.Timestamps)) settings.AgentGui.Timestamps = TimestampValues.Off;
        if (!ToolCollapseValues.IsKnown(settings.AgentGui.ToolCollapse)) settings.AgentGui.ToolCollapse = ToolCollapseValues.Completed;
        if (!InlineDiffValues.IsKnown(settings.AgentGui.InlineDiff)) settings.AgentGui.InlineDiff = InlineDiffValues.Single;
        if (!SendWhileRunningValues.IsKnown(settings.AgentGui.SendWhileRunning)) settings.AgentGui.SendWhileRunning = SendWhileRunningValues.Queue;
        if (!UiDensityValues.IsKnown(settings.AgentGui.ChatDensity)) settings.AgentGui.ChatDensity = UiDensityValues.Compact;
        settings.AgentGui.ChatFontSize = Math.Clamp(settings.AgentGui.ChatFontSize, 11, 18);
        settings.AgentGui.ChatLineHeight = Math.Clamp(settings.AgentGui.ChatLineHeight, 1.2, 2.0);
        settings.AgentGui.CancelGraceSeconds = Math.Clamp(settings.AgentGui.CancelGraceSeconds, 1, 10);
        settings.AgentGui.ApprovalRememberMinutes = Math.Clamp(settings.AgentGui.ApprovalRememberMinutes, 0, 120);
        settings.WorkspaceCleanup.InactiveDays = settings.WorkspaceCleanup.InactiveDays <= 0
            ? WorkspaceCleanupSettings.DefaultInactiveDays
            : Math.Clamp(settings.WorkspaceCleanup.InactiveDays, WorkspaceCleanupSettings.MinInactiveDays, WorkspaceCleanupSettings.MaxInactiveDays);
        settings.WorkspaceCleanup.CheckIntervalMinutes = settings.WorkspaceCleanup.CheckIntervalMinutes <= 0
            ? WorkspaceCleanupSettings.DefaultCheckIntervalMinutes
            : Math.Clamp(settings.WorkspaceCleanup.CheckIntervalMinutes, WorkspaceCleanupSettings.MinCheckIntervalMinutes, WorkspaceCleanupSettings.MaxCheckIntervalMinutes);
        settings.WorkspaceCleanup.UnchangedGraceHours = settings.WorkspaceCleanup.UnchangedGraceHours < 0
            ? WorkspaceCleanupSettings.DefaultUnchangedGraceHours
            : Math.Clamp(settings.WorkspaceCleanup.UnchangedGraceHours, 0, WorkspaceCleanupSettings.MaxUnchangedGraceHours);
        if (!UiDensityValues.IsKnown(settings.Appearance.Density))
            settings.Appearance.Density = UiDensityValues.Compact;
        // 0 is allowed: the system then picks a free port (tests, and a second instance on one machine).
        if (settings.Remote.LanPort is < 0 or > 65535) settings.Remote.LanPort = Octopus.Core.Settings.RemoteSettings.DefaultLanPort;
        if (!Octopus.Core.Updates.UpdateSettingValues.IsKnownMode(settings.Updates.Mode))
            settings.Updates.Mode = Octopus.Core.Updates.UpdateSettingValues.Auto;
        if (!Octopus.Core.Updates.UpdateSettingValues.IsKnownChannel(settings.Updates.Channel))
            settings.Updates.Channel = null;
        settings.Agents.Profiles ??= [];
        settings.Agents.ExpansionStates ??= [];
        foreach (var key in settings.Agents.Profiles.Where(p => p.Value is null).Select(p => p.Key).ToList())
            settings.Agents.Profiles[key] = new();
        foreach (var profile in settings.Agents.Profiles.Values)
        {
            profile.ExtraArgs ??= [];
            profile.Env ??= [];
            profile.Features ??= [];
        }
        // Version 2: the interface now follows Codex Desktop's scale, whose base text is 13 px. Only the old
        // default moves; a size the person picked themselves is left alone, and 0 still means "the style's own".
        if (settings.Version < 2)
        {
            if (Math.Abs(settings.Appearance.InterfaceFontSize - 14) < 0.01)
            {
                settings.Appearance.InterfaceFontSize = 13;
            }
            settings.Version = 2;
        }
        settings.Sidebar.Width = Clamp(settings.Sidebar.Width, 200, 480);
        settings.Terminal.FontSize = Clamp(settings.Terminal.FontSize, 8, 32);
        settings.Terminal.ScrollbackLines = (int)Clamp(settings.Terminal.ScrollbackLines, 100, 100_000);
        return settings;
    }

    private static double Clamp(double value, double min, double max) =>
        double.IsNaN(value) ? min : Math.Clamp(value, min, max);
}
