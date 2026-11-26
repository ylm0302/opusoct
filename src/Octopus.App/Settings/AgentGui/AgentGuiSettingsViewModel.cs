using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Octopus.App.Localization;
using Octopus.Core.Settings;
using Octopus.Storage;

namespace Octopus.App.Settings.AgentGui;

/// <summary>
/// The conversation page: how an agent's GUI chat behaves and looks — the sending key, what happens when a turn is
/// already running, the approval cards, the chat text's size, the @ picker's skip list, and the session history's
/// sort and retention. Every default matches the behavior before these settings existed.
/// </summary>
public sealed partial class AgentGuiSettingsViewModel : ObservableObject
{
    private readonly ISettingsStore _settings;

    public AgentGuiSettingsViewModel(ISettingsStore settings)
    {
        _settings = settings;
    }

    // ---------------- conversation behavior ----------------

    public string SendKey
    {
        get => _settings.Current.AgentGui.SendKey;
        set => Set(s => s.AgentGui.SendKey = value);
    }

    public string SendWhileRunning
    {
        get => _settings.Current.AgentGui.SendWhileRunning;
        set => Set(s => s.AgentGui.SendWhileRunning = value);
    }

    public double CancelGraceSeconds
    {
        get => _settings.Current.AgentGui.CancelGraceSeconds;
        set => Set(s => s.AgentGui.CancelGraceSeconds = (int)Math.Clamp(value, 1, 10));
    }

    public bool ShowSendButton
    {
        get => _settings.Current.AgentGui.ShowSendButton;
        set => Set(s => s.AgentGui.ShowSendButton = value);
    }

    public bool ShowContinueInTerminal
    {
        get => _settings.Current.AgentGui.ShowContinueInTerminal;
        set => Set(s => s.AgentGui.ShowContinueInTerminal = value);
    }

    public bool FollowStream
    {
        get => _settings.Current.AgentGui.FollowStream;
        set => Set(s => s.AgentGui.FollowStream = value);
    }

    // ---------------- conversation looks ----------------

    public string Timestamps
    {
        get => _settings.Current.AgentGui.Timestamps;
        set => Set(s => s.AgentGui.Timestamps = value);
    }

    public string ToolCollapse
    {
        get => _settings.Current.AgentGui.ToolCollapse;
        set => Set(s => s.AgentGui.ToolCollapse = value);
    }

    public string InlineDiff
    {
        get => _settings.Current.AgentGui.InlineDiff;
        set => Set(s => s.AgentGui.InlineDiff = value);
    }

    public double ChatFontSize
    {
        get => _settings.Current.AgentGui.ChatFontSize;
        set => Set(s => s.AgentGui.ChatFontSize = Math.Clamp(value, 11, 18));
    }

    public double ChatLineHeight
    {
        get => _settings.Current.AgentGui.ChatLineHeight;
        set => Set(s => s.AgentGui.ChatLineHeight = Math.Round(Math.Clamp(value, 1.2, 2.0), 2));
    }

    public string ChatDensity
    {
        get => _settings.Current.AgentGui.ChatDensity;
        set => Set(s => s.AgentGui.ChatDensity = value);
    }

    public bool EmptyStateShortcuts
    {
        get => _settings.Current.AgentGui.EmptyStateShortcuts;
        set => Set(s => s.AgentGui.EmptyStateShortcuts = value);
    }

    // ---------------- approval cards ----------------

    public bool ApprovalAutoFocus
    {
        get => _settings.Current.AgentGui.ApprovalAutoFocus;
        set => Set(s => s.AgentGui.ApprovalAutoFocus = value);
    }

    public double ApprovalRememberMinutes
    {
        get => _settings.Current.AgentGui.ApprovalRememberMinutes;
        set => Set(s => s.AgentGui.ApprovalRememberMinutes = (int)Math.Clamp(value, 0, 120));
    }

    // ---------------- session history ----------------

    public string HistorySortBy
    {
        get => _settings.Current.History.SortBy;
        set => Set(s => s.History.SortBy = value);
    }

    public double HistoryRetentionDays
    {
        get => _settings.Current.History.RetentionDays;
        set => Set(s => s.History.RetentionDays = (int)Math.Clamp(value, 0, 3650));
    }

    // ---------------- @ file picker exclusions ----------------

    /// <summary>The excluded folder names as one comma-separated line; saved back as the array of names.</summary>
    public string ExcludeDirectories
    {
        get => string.Join(", ", _settings.Current.AgentGui.MentionExclude.Directories);
        set => Set(s => s.AgentGui.MentionExclude.Directories = SplitList(value));
    }

    /// <summary>The excluded extensions as one comma-separated line (dots optional; they come back normalized).</summary>
    public string ExcludeExtensions
    {
        get => string.Join(", ", _settings.Current.AgentGui.MentionExclude.Extensions);
        set => Set(s => s.AgentGui.MentionExclude.Extensions = SplitList(value, ensureDot: true));
    }

    /// <summary>The custom rules, one per line: a trailing <c>/</c> skips a folder, a <c>*.</c> pattern skips files.</summary>
    public string ExcludeCustom
    {
        get => string.Join("\n", _settings.Current.AgentGui.MentionExclude.Custom);
        set => Set(s => s.AgentGui.MentionExclude.Custom = SplitLines(value));
    }

    [RelayCommand]
    private void ResetExclusions()
    {
        _settings.Update(s =>
        {
            s.AgentGui.MentionExclude = new MentionExcludeSettings();
        });
        OnPropertyChanged(nameof(ExcludeDirectories));
        OnPropertyChanged(nameof(ExcludeExtensions));
        OnPropertyChanged(nameof(ExcludeCustom));
    }

    // ---------------- plumbing ----------------

    private void Set(Action<AppSettingsModel> write) => _settings.Update(write);

    private static string[] SplitList(string value, bool ensureDot = false)
    {
        var parts = value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!ensureDot) return parts;
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Length > 0 && parts[i][0] != '.') parts[i] = "." + parts[i];
        }
        return parts;
    }

    private static string[] SplitLines(string value) =>
        value.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
