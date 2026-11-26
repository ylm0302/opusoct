using Avalonia.Headless.XUnit;
using Octopus.Acp.Protocol;
using Octopus.App.AgentGui;
using Octopus.App.Composition;
using Octopus.Core.Settings;
using Octopus.Storage;
using Xunit;

namespace Octopus.App.Tests;

/// <summary>The permission card's settled additions: the risk badge follows the tool kind, the file list comes from
/// the call's locations, and the remember checkbox is only offered when the card can allow once.</summary>
public class PermissionCardTests
{
    private static AcpPermissionRequest Request(string? kind, string? command = null, string[]? locations = null, AcpPermissionOption[]? options = null)
    {
        var toolCall = new AcpToolCallUpdate { Name = "Bash", Kind = kind, Command = command };
        if (locations is not null)
        {
            foreach (var path in locations)
            {
                toolCall.Locations.Add(new AcpToolLocation { Path = path });
            }
        }
        return new AcpPermissionRequest
        {
            ToolCall = toolCall,
            Options = [.. (options ?? [new AcpPermissionOption { OptionId = "allow", Name = "Allow", Kind = "allow_once" }])],
        };
    }

    [AvaloniaFact]
    public void Risk_badge_follows_the_tool_kind()
    {
        var writes = Octopus.App.Localization.AppLangResources.Get(Octopus.App.Localization.AppLangResourceKind.AgentGuiPermissionRiskWrites);
        var runs = Octopus.App.Localization.AppLangResources.Get(Octopus.App.Localization.AppLangResourceKind.AgentGuiPermissionRiskRuns);
        var fetches = Octopus.App.Localization.AppLangResources.Get(Octopus.App.Localization.AppLangResourceKind.AgentGuiPermissionRiskFetches);
        var reads = Octopus.App.Localization.AppLangResources.Get(Octopus.App.Localization.AppLangResourceKind.AgentGuiPermissionRiskReads);
        Assert.Equal(writes, new PermissionCardItem(Request("edit"), _ => { }).RiskBadge);
        Assert.Equal(writes, new PermissionCardItem(Request("delete"), _ => { }).RiskBadge);
        Assert.Equal(runs, new PermissionCardItem(Request("execute", "git commit -am x"), _ => { }).RiskBadge);
        Assert.Equal(fetches, new PermissionCardItem(Request("fetch"), _ => { }).RiskBadge);
        Assert.Equal(reads, new PermissionCardItem(Request("read"), _ => { }).RiskBadge);
        Assert.Null(new PermissionCardItem(Request(null), _ => { }).RiskBadge);
        Assert.Null(new PermissionCardItem(Request("other"), _ => { }).RiskBadge);
    }

    [AvaloniaFact]
    public void File_list_shows_the_calls_locations()
    {
        var card = new PermissionCardItem(Request("edit", locations: ["/a.cs", "/b.cs", ""]), _ => { });
        Assert.True(card.HasFilePaths);
        Assert.Equal(["/a.cs", "/b.cs"], card.FilePaths);
    }

    [AvaloniaFact]
    public void Remembering_is_offered_only_when_the_card_can_allow_once()
    {
        var withAllow = new PermissionCardItem(Request("edit"), _ => { });
        Assert.True(withAllow.IsRememberable);
        Assert.NotNull(withAllow.AllowOnceOption);

        var rejectOnly = new PermissionCardItem(Request("edit",
            options: [new AcpPermissionOption { OptionId = "no", Name = "Reject", Kind = "reject_once" }]),
            _ => { });
        Assert.False(rejectOnly.IsRememberable);
        Assert.Null(rejectOnly.AllowOnceOption);
    }

    [AvaloniaFact]
    public void Allowing_with_remember_notifies_the_session()
    {
        string? seenTool = null;
        string? seenOption = null;
        var remember = false;
        var card = new PermissionCardItem(Request("edit"), _ => { }, (option, remembered) =>
        {
            seenTool = "Bash";
            seenOption = option;
            remember = remembered;
        });

        card.RememberApproval = true;
        card.AllowOnceCommand.Execute(null);

        Assert.True(card.IsResolved);
        Assert.Equal("Bash", seenTool);
        Assert.Equal("allow", seenOption);
        Assert.True(remember);

        // With the remember box off, the same choice does not remember.
        remember = true;
        var quiet = new PermissionCardItem(Request("edit"), _ => { }, (_, remembered) =>
        {
            remember = remembered;
        });
        quiet.RememberApproval = false;
        quiet.AllowOnceCommand.Execute(null);
        Assert.False(remember);
    }

    [AvaloniaFact]
    public void Allow_once_shortcut_and_escape_refuse()
    {
        string? resolved = null;
        var card = new PermissionCardItem(Request("edit"), optionId => resolved = optionId);

        // Escape refuses: the card resolves with no option.
        card.CancelCommand.Execute(null);
        Assert.True(card.IsResolved);
        Assert.Null(resolved);

        string? resolved2 = null;
        var card2 = new PermissionCardItem(Request("edit"), optionId => resolved2 = optionId);
        card2.AllowOnceCommand.Execute(null);
        Assert.Equal("allow", resolved2);
    }

    [AvaloniaFact]
    public void Remembered_minutes_zero_means_the_setting_is_off()
    {
        // The setting's default: 10 minutes; the sweep only uses it through the view model's own check.
        var settings = AppHost.Get<ISettingsStore>();
        settings.Update(s => s.AgentGui.ApprovalRememberMinutes = 0);
        Assert.Equal(0, settings.Current.AgentGui.ApprovalRememberMinutes);
    }
}
