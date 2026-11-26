using Octopus.App.Files.Lsp;
using Xunit;

namespace Octopus.App.Tests;

/// <summary>
/// The language server manager keeps one process per workspace warm and shuts it down once the last attached editor
/// closes: the reference counting below is what makes "close the tab, the server goes away" work without killing a
/// server another open editor still uses.
/// </summary>
public class LanguageServerIdleTests
{
    private static readonly TimeSpan LongIdle = TimeSpan.FromMinutes(5);

    [Fact]
    public void A_server_with_attachments_is_not_shut_down_when_one_detaches()
    {
        var idled = 0;
        var disposed = 0;
        using var server = new LanguageServerManager.RunningServer(
            () => true, LongIdle, _ => idled++, () => disposed++);

        Assert.True(server.TryAcquire());
        Assert.True(server.TryAcquire());
        server.Release();
        Assert.Equal(0, idled);

        server.Release();
        Assert.Equal(0, idled); // the idle countdown only starts; a 5 minute delay has not passed

        server.Dispose();
        Assert.Equal(1, disposed);
    }

    [Fact]
    public async Task The_last_detach_shuts_the_server_down_after_the_idle_delay()
    {
        var idled = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = 0;
        var server = new LanguageServerManager.RunningServer(
            () => true, TimeSpan.FromMilliseconds(40), s => { idled.TrySetResult(s); s.Dispose(); }, () => disposed++);

        Assert.True(server.TryAcquire());
        server.Release();

        var finished = await Task.WhenAny(idled.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(idled.Task, finished);
        Assert.Equal(1, disposed);

        // A server that is closing can no longer take a new attachment: the manager starts a fresh one instead.
        Assert.False(server.TryAcquire());
    }

    [Fact]
    public void Zero_delay_shuts_down_as_soon_as_the_last_editor_detaches()
    {
        var idled = 0;
        using var server = new LanguageServerManager.RunningServer(
            () => true, TimeSpan.Zero, s => { idled++; s.Dispose(); }, () => { });

        Assert.True(server.TryAcquire());
        server.Release();
        Assert.Equal(1, idled);
    }

    [Fact]
    public void A_dead_server_takes_no_attachments()
    {
        using var server = new LanguageServerManager.RunningServer(
            () => false, LongIdle, _ => { }, () => { });
        Assert.False(server.TryAcquire());
    }

    [Fact]
    public void The_default_idle_delay_is_45_seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(45), LanguageServerManager.DefaultIdleShutdownDelay);
    }
}
