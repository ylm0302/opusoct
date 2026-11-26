using Avalonia.Headless.XUnit;
using Octopus.App.Composition;
using Octopus.Core.Settings;
using Octopus.Storage;
using Xunit;

namespace Octopus.App.Tests.Settings;

/// <summary>The conversation settings: defaults match the pre-settings behavior, values round-trip, and unknown
/// values fall back to the defaults.</summary>
public class AgentGuiSettingsTests
{
    [AvaloniaFact]
    public void Defaults_match_the_behavior_before_the_settings_existed()
    {
        var settings = AppHost.Get<ISettingsStore>();
        var gui = settings.Current.AgentGui;
        Assert.Equal(SendKeyValues.Enter, gui.SendKey);
        Assert.True(gui.FollowStream);
        Assert.Equal(TimestampValues.Off, gui.Timestamps);
        Assert.Equal(ToolCollapseValues.Completed, gui.ToolCollapse);
        Assert.Equal(InlineDiffValues.Single, gui.InlineDiff);
        Assert.Equal(13, gui.ChatFontSize);
        Assert.Equal(1.55, gui.ChatLineHeight, precision: 2);
        Assert.True(gui.EmptyStateShortcuts);
        Assert.Equal(SendWhileRunningValues.Queue, gui.SendWhileRunning);
        Assert.Equal(2, gui.CancelGraceSeconds);
        Assert.True(gui.ShowSendButton);
        Assert.True(gui.ShowContinueInTerminal);
        Assert.True(gui.ApprovalAutoFocus);
        Assert.Equal(10, gui.ApprovalRememberMinutes);
        Assert.Equal(["bin", "obj", "dist", "build", "node_modules", ".next"], gui.MentionExclude.Directories);
        Assert.Equal([".dll", ".pdb", ".class", ".pyc", ".o"], gui.MentionExclude.Extensions);
        Assert.Empty(gui.MentionExclude.Custom);
        Assert.Equal(HistorySortValues.Updated, settings.Current.History.SortBy);
        Assert.Equal(0, settings.Current.History.RetentionDays);
    }

    [AvaloniaFact]
    public void Values_round_trip_through_the_store()
    {
        var settings = AppHost.Get<ISettingsStore>();
        settings.Update(s =>
        {
            s.AgentGui.SendKey = SendKeyValues.CmdEnter;
            s.AgentGui.SendWhileRunning = SendWhileRunningValues.Interrupt;
            s.AgentGui.CancelGraceSeconds = 5;
            s.AgentGui.ApprovalRememberMinutes = 0; // remembering off
            s.AgentGui.MentionExclude = new MentionExcludeSettings
            {
                Directories = ["out"],
                Extensions = [".meta"],
                Custom = ["generated/", "*.min.js"],
            };
            s.History.RetentionDays = 30;
        });

        var gui = settings.Current.AgentGui;
        Assert.Equal(SendKeyValues.CmdEnter, gui.SendKey);
        Assert.Equal(SendWhileRunningValues.Interrupt, gui.SendWhileRunning);
        Assert.Equal(5, gui.CancelGraceSeconds);
        Assert.Equal(0, gui.ApprovalRememberMinutes);
        Assert.Equal(["out"], gui.MentionExclude.Directories);
        Assert.Equal([".meta"], gui.MentionExclude.Extensions);
        Assert.Equal(["generated/", "*.min.js"], gui.MentionExclude.Custom);
        Assert.Equal(30, settings.Current.History.RetentionDays);
    }

    [AvaloniaFact]
    public void Unknown_values_normalize_to_the_defaults()
    {
        var settings = AppHost.Get<ISettingsStore>();
        settings.Update(s =>
        {
            s.AgentGui.SendKey = "space";
            s.AgentGui.Timestamps = "sometimes";
            s.AgentGui.ToolCollapse = "magic";
            s.AgentGui.InlineDiff = "hologram";
            s.AgentGui.SendWhileRunning = "shout";
            s.AgentGui.ChatDensity = "spacious";
            s.History.SortBy = "random";
            s.History.RetentionDays = 99999;
            s.AgentGui.CancelGraceSeconds = 99;
            s.AgentGui.ChatFontSize = 99;
        });

        var gui = settings.Current.AgentGui;
        Assert.Equal(SendKeyValues.Enter, gui.SendKey);
        Assert.Equal(TimestampValues.Off, gui.Timestamps);
        Assert.Equal(ToolCollapseValues.Completed, gui.ToolCollapse);
        Assert.Equal(InlineDiffValues.Single, gui.InlineDiff);
        Assert.Equal(SendWhileRunningValues.Queue, gui.SendWhileRunning);
        Assert.Equal(UiDensityValues.Compact, gui.ChatDensity);
        Assert.Equal(HistorySortValues.Updated, settings.Current.History.SortBy);
        Assert.Equal(3650, settings.Current.History.RetentionDays);
        Assert.Equal(10, gui.CancelGraceSeconds);
        Assert.Equal(18, gui.ChatFontSize);
    }
}
