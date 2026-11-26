using Avalonia.Headless.XUnit;
using Octopus.Agents.Sessions;
using Octopus.App.Composition;
using Octopus.App.Sidebar;
using Octopus.Core.Settings;
using Octopus.Platform;
using Octopus.Storage;
using Xunit;

namespace Octopus.App.Tests;

/// <summary>
/// The sidebar's session history store and its ordering: stars and renames persist across store instances, the
/// persisted index answers only while the session files keep their write time, and the history rows follow the
/// sort setting with starred rows on top.
/// </summary>
public class SessionHistoryTests
{
    private static AgentSessionInfo Session(string id, string title, DateTimeOffset updated, string filePath) =>
        new("claude", "/home/u/.claude", id, title, updated - TimeSpan.FromHours(2), updated, 4, null, null, filePath);

    [AvaloniaFact]
    public void Stars_and_renames_persist_across_store_instances()
    {
        var paths = AppHost.Get<IAppPaths>();
        var store = new Octopus.App.Services.Sessions.SessionHistoryStore(paths);

        store.SetStarred("claude", "s1", true);
        store.SetCustomTitle("claude", "s2", "重构侧栏");
        store.SetCustomTitle("claude", "s3", "  ");

        // A second store (the next app start) reads the same marks back.
        var again = new Octopus.App.Services.Sessions.SessionHistoryStore(paths);
        Assert.True(again.IsStarred("claude", "s1"));
        Assert.False(again.IsStarred("claude", "s2"));
        Assert.Equal("重构侧栏", again.CustomTitle("claude", "s2"));
        Assert.Null(again.CustomTitle("claude", "s3")); // blank means "keep the agent's own title"

        again.Forget("claude", "s1");
        Assert.False(again.IsStarred("claude", "s1"));
        // And that, too, survives a restart.
        Assert.False(new Octopus.App.Services.Sessions.SessionHistoryStore(paths).IsStarred("claude", "s1"));
    }

    [AvaloniaFact]
    public void Index_answers_only_while_the_files_keep_their_write_time()
    {
        var dir = Directory.CreateTempSubdirectory("octopus-hist-index-").FullName;
        var fileA = Path.Combine(dir, "a.jsonl");
        var fileB = Path.Combine(dir, "b.jsonl");
        File.WriteAllText(fileA, "{}");
        File.WriteAllText(fileB, "{}");
        var paths = AppHost.Get<IAppPaths>();
        var store = new Octopus.App.Services.Sessions.SessionHistoryStore(paths);

        var sessions = new List<AgentSessionInfo>
        {
            Session("s1", "One", DateTimeOffset.Now - TimeSpan.FromHours(1), fileA),
            Session("s2", "Two", DateTimeOffset.Now - TimeSpan.FromHours(3), fileB),
        };
        Assert.False(store.TryGetSessions("claude", "/proj", out _));
        store.SaveSessions("claude", "/proj", sessions);

        Assert.True(store.TryGetSessions("claude", "/proj", out var cached));
        Assert.Equal(2, cached.Count);

        // The file changed (a session grew): the cache misses and the next read goes to disk.
        File.WriteAllText(fileB, "{} more");
        Assert.False(store.TryGetSessions("claude", "/proj", out _));

        // A deleted session file also invalidates the scope.
        store.SaveSessions("claude", "/proj", sessions);
        File.Delete(fileA);
        Assert.False(store.TryGetSessions("claude", "/proj", out _));

        // The rebuild button drops the whole index, whatever the files look like.
        File.WriteAllText(fileA, "{}");
        store.SaveSessions("claude", "/proj", sessions);
        store.ClearIndex();
        Assert.False(store.TryGetSessions("claude", "/proj", out _));
    }

    [AvaloniaFact]
    public async Task Closing_a_sessions_tab_brings_the_session_back_to_the_history()
    {
        var dir = Directory.CreateTempSubdirectory("octopus-hist-close-").FullName;
        var file1 = Path.Combine(dir, "s1.jsonl");
        var file2 = Path.Combine(dir, "s2.jsonl");
        File.WriteAllText(file1, "{}");
        File.WriteAllText(file2, "{}");

        var a = new AgentSessionInfo("claude", "/home/u/.claude", "s1", "One", DateTimeOffset.Now - TimeSpan.FromHours(2), DateTimeOffset.Now - TimeSpan.FromHours(1), 1, null, null, file1);
        var b = new AgentSessionInfo("claude", "/home/u/.claude", "s2", "Two", DateTimeOffset.Now - TimeSpan.FromHours(3), DateTimeOffset.Now - TimeSpan.FromHours(2), 1, null, null, file2);
        var sessions = AppHost.Get<Octopus.Agents.Sessions.IAgentSessionService>();
        ((FakeAgentSessionService)sessions).Groups["claude"] = new AgentSessionGroup(
            AppHost.Get<Octopus.Agents.IAgentCatalog>().Find("claude")!, true,
            [new AgentSessionAccount("/home/u/.claude", "Team", true, [a, b])]);

        var panel = AppHost.Get<ProjectPanelViewModel>();
        var projects = AppHost.Get<Octopus.App.Services.IProjectService>();
        var project = projects.AddProject(dir);
        var node = panel.ProjectNodes.First(n => n.Id == project.Id);
        await panel.EnsureNodeHistoryAsync(node);
        Assert.Equal(["s1", "s2"], node.HistorySessions.Select(r => r.Info.SessionId).ToArray());

        // The session gets a tab (its item is live): its row folds away, the other one stays.
        var tab = new Octopus.Core.Projects.ProjectItem { Kind = Octopus.Core.Projects.ProjectItemKind.Agent, AgentId = "claude", Title = "One", AcpSessionId = "s1" };
        projects.AddItem(project, tab);
        var rowOfS2 = node.HistorySessions.Single();
        Assert.Equal("s2", rowOfS2.Info.SessionId);

        // The tab is closed: the session comes back to the history (its file was just written), not gone for good.
        projects.RemoveItem(tab.Id);
        await AgentGuiTests.WaitUntilAsync(() => node.HistorySessions.Count == 2);
        Assert.Equal(["s1", "s2"], node.HistorySessions.Select(r => r.Info.SessionId).ToArray());
    }

    [AvaloniaFact]
    public async Task History_rows_follow_the_sort_setting_with_starred_rows_on_top()
    {
        var dir = Directory.CreateTempSubdirectory("octopus-hist-sort-").FullName;
        var file = Path.Combine(dir, "s.jsonl");
        File.WriteAllText(file, "{}");
        var settings = AppHost.Get<ISettingsStore>();
        settings.Update(s => s.History.SortBy = HistorySortValues.Updated);

        var old = new AgentSessionInfo("claude", "/home/u/.claude", "old", "Old", DateTimeOffset.Now - TimeSpan.FromDays(2), DateTimeOffset.Now - TimeSpan.FromDays(1), 1, null, null, file);
        var newer = new AgentSessionInfo("claude", "/home/u/.claude", "newer", "Newer", DateTimeOffset.Now - TimeSpan.FromHours(1), DateTimeOffset.Now, 1, null, null, file);
        var starred = new AgentSessionInfo("claude", "/home/u/.claude", "star", "Starred and older", DateTimeOffset.Now - TimeSpan.FromDays(3), DateTimeOffset.Now - TimeSpan.FromDays(2), 1, null, null, file);
        var sessions = AppHost.Get<Octopus.Agents.Sessions.IAgentSessionService>();
        ((FakeAgentSessionService)sessions).Groups["claude"] = new AgentSessionGroup(
            AppHost.Get<Octopus.Agents.IAgentCatalog>().Find("claude")!, true,
            [new AgentSessionAccount("/home/u/.claude", "Team", true, [starred, newer, old])]);

        // The "star" session is starred before the read: it belongs on top, old as it is.
        AppHost.Get<Octopus.App.Services.Sessions.SessionHistoryStore>().SetStarred("claude", "star", true);

        var panel = AppHost.Get<ProjectPanelViewModel>();
        var project = AppHost.Get<Octopus.App.Services.IProjectService>().AddProject(dir);
        var node = panel.ProjectNodes.First(n => n.Id == project.Id);
        await panel.EnsureNodeHistoryAsync(node);

        // Newest first, starred first of all.
        Assert.Equal(["star", "newer", "old"], node.HistorySessions.Select(r => r.Info.SessionId).ToArray());

        // A star moves a row to the top without a reload.
        var newerRow = node.HistorySessions.First(r => r.Info.SessionId == "newer");
        newerRow.ToggleStarCommand.Execute(null);
        Assert.Equal(["newer", "star", "old"], node.HistorySessions.Select(r => r.Info.SessionId).ToArray());

        // The "created" sort follows the setting instead; stars stay on top.
        settings.Update(s => s.History.SortBy = HistorySortValues.Created);
        panel.SortHistoryRowsForTests(node);
        // Both starred (newer, star) keep the top by creation time, then the unstarred old one.
        Assert.Equal(["newer", "star", "old"], node.HistorySessions.Select(r => r.Info.SessionId).ToArray());
    }
}
