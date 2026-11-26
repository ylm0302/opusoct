using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Octopus.Acp.Protocol;
using Octopus.Core.Agents;
using Octopus.App.AgentGui;
using Octopus.App.Composition;
using Octopus.App.Services;
using Octopus.App.Shell;
using Octopus.App.Workspace;
using Octopus.Core.Settings;
using Octopus.Storage;
using Xunit;

namespace Octopus.App.Tests;

/// <summary>
/// A generated web page is part of the conversation, not a popup: the tool call that wrote it carries an
/// "open page in browser" entry that opens the system browser only when it is clicked — never on its own, however
/// the session ends.
/// </summary>
public class GeneratedPageTests
{
    [AvaloniaFact]
    public async Task Sending_a_message_that_writes_html_shows_a_click_only_browser_entry()
    {
        var tempDir = Directory.CreateTempSubdirectory("octopus-acp-html-").FullName;
        var page = Path.Combine(tempDir, "page.html");
        File.WriteAllText(page, "<html><body><h1>ok</h1></body></html>");

        var fakeFactory = AppHost.Get<FakeAcpSessionFactory>();
        var settings = AppHost.Get<ISettingsStore>();
        settings.Update(s => s.Agents.DefaultSurface = AgentSurface.Gui);
        var projects = AppHost.Get<IProjectService>();
        var project = projects.AddProject(tempDir, "acp-html");
        var opener = AppHost.Get<IItemOpener>();
        var registry = AppHost.Get<ITabContentRegistry>();

        fakeFactory.ConfigureNext = session =>
        {
            session.Initialized = new AcpInitializeResult { ProtocolVersion = 1, AgentCapabilities = new() };
            session.PromptHandler = (s, prompt, attachments, ct) =>
            {
                // The agent writes the page (a finished edit with the page as its location).
                s.Emit(new AcpToolCallEvent(new AcpToolCallUpdate
                {
                    ToolCallId = "tc-write-page",
                    Kind = "edit",
                    Title = "Edit page.html",
                    Status = "completed",
                    Locations = [new AcpToolLocation { Path = page }],
                }));
                s.Emit(new AcpTextDeltaEvent("assistant", "The page is ready: page.html", null));
                return Task.FromResult(new AcpPromptResult { StopReason = "end_turn" });
            };
        };

        var item = opener.OpenAgent("opencode")!;
        var view = Assert.IsType<AgentGuiTabView>(registry.GetOrCreate(project, item));
        var vm = Assert.IsType<AgentGuiTabViewModel>(view.DataContext);
        var window = new Window { Width = 1000, Height = 640, Content = view };
        window.Show();
        try
        {
            await AgentGuiTests.WaitUntilAsync(() => vm.State == AgentGuiState.Ready);

            // The message is sent automatically; the turn writes the page and ends.
            vm.InputText = "Make a landing page";
            await vm.SendPromptAsync();

            var turn = vm.Timeline.OfType<AssistantTurnItem>().Single();
            var tool = Assert.Single(turn.ToolCalls);
            Assert.Equal(page, tool.PrimaryPath);
            Assert.True(tool.CanOpenInBrowser);

            // The page finished, the turn ended — and nothing opened the browser on its own.
            var fileOpener = (FakeFileOpener)AppHost.Get<Octopus.Platform.IFileOpener>();
            Assert.Empty(fileOpener.Opened);
            Assert.Empty(fileOpener.Urls);

            // The click is what opens it: the page itself, in the system browser.
            tool.OpenInBrowserCommand.Execute(null);
            Assert.Equal([page], fileOpener.Opened);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void A_bash_command_that_writes_a_page_offers_the_browser_entry()
    {
        var opened = new List<string>();
        var tool = new ToolCallItemViewModel("tc", openFile: opened.Add);
        tool.Apply(new AcpToolCallUpdate
        {
            ToolCallId = "tc",
            Kind = "execute",
            Title = "Write the landing page",
            Status = "completed",
            Command = "cat > page.html <<'EOF'\n<h1>hi</h1>\nEOF",
        });
        Assert.False(tool.CanOpenFile); // an execute call has no file location
        Assert.Equal("page.html", tool.BrowserPath);
        Assert.True(tool.CanOpenInBrowser);

        tool.OpenInBrowserCommand.Execute(null);
        Assert.Equal("page.html", opened.Single());
    }

    [AvaloniaFact]
    public void A_page_named_only_in_the_output_is_found_and_web_urls_are_not()
    {
        var tool = new ToolCallItemViewModel("tc");
        tool.Apply(new AcpToolCallUpdate
        {
            ToolCallId = "tc",
            Kind = "execute",
            Title = "Build the demo",
            Status = "completed",
            Command = "npm run build",
            Stdout = "wrote dist/demo.html and https://example.com/x.html",
        });
        Assert.Equal("dist/demo.html", tool.BrowserPath);

        // Only a web URL: nothing on this machine to open.
        var webOnly = new ToolCallItemViewModel("tc2");
        webOnly.Apply(new AcpToolCallUpdate
        {
            ToolCallId = "tc2",
            Kind = "execute",
            Status = "completed",
            Stdout = "see https://example.com/x.html",
        });
        Assert.Null(webOnly.BrowserPath);
        Assert.False(webOnly.CanOpenInBrowser);
    }

    [AvaloniaFact]
    public void The_file_header_offers_the_browser_only_for_a_web_page()
    {
        var bar = new Octopus.App.Files.FileHeaderBar();
        var window = new Window { Width = 500, Height = 120, Content = bar };
        window.Show();
        try
        {
            var button = bar.FindControl<Avalonia.Controls.Button>("BrowserButton")!;
            Assert.False(button.IsVisible);

            bar.BrowserPath = "/proj/page.html";
            Assert.True(button.IsVisible);

            bar.BrowserPath = "/proj/App.cs";
            Assert.False(button.IsVisible);

            // The click is what opens it, in the system browser.
            bar.BrowserPath = "/proj/page.html";
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            var opener = (FakeFileOpener)AppHost.Get<Octopus.Platform.IFileOpener>();
            Assert.Equal(["/proj/page.html"], opener.Opened);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void A_plain_file_tool_call_has_no_browser_entry()
    {
        var opened = new List<string>();
        var tool = new ToolCallItemViewModel("tc", openFile: opened.Add);
        tool.Apply(new AcpToolCallUpdate
        {
            ToolCallId = "tc",
            Kind = "edit",
            Title = "Edit App.cs",
            Status = "completed",
            Locations = [new AcpToolLocation { Path = "/proj/App.cs" }],
        });
        Assert.True(tool.CanOpenFile);
        Assert.False(tool.CanOpenInBrowser);

        // An html call on the same shape gets the entry, and the entry opens the page.
        var page = new ToolCallItemViewModel("tc2", openFile: opened.Add);
        page.Apply(new AcpToolCallUpdate
        {
            ToolCallId = "tc2",
            Kind = "edit",
            Title = "Edit page.html",
            Status = "completed",
            Locations = [new AcpToolLocation { Path = "/proj/page.html" }],
        });
        Assert.True(page.CanOpenInBrowser);
        page.OpenInBrowserCommand.Execute(null);
        Assert.Equal("/proj/page.html", opened.Single());
    }
}
