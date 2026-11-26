namespace Octopus.App.Tests;

/// <summary>Records what the app asked the operating system to open: tests assert the browser only opens on a click.</summary>
public sealed class FakeFileOpener : Octopus.Platform.IFileOpener
{
    private readonly object _gate = new();
    public List<string> Opened { get; } = [];
    public List<string> Revealed { get; } = [];
    public List<string> Urls { get; } = [];

    public void Open(string path)
    {
        lock (_gate) Opened.Add(path);
    }

    public void Reveal(string path)
    {
        lock (_gate) Revealed.Add(path);
    }

    public bool OpenUrl(string url)
    {
        lock (_gate) Urls.Add(url);
        return url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
    }
}
