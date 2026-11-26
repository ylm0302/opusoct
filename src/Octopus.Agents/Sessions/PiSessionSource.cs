using System.Text;
using System.Text.Json;

namespace Octopus.Agents.Sessions;

/// <summary>
/// Reads pi's saved sessions. pi keeps one JSONL per conversation under
/// <c>&lt;account&gt;/sessions/--&lt;working directory, / turned into -&gt;--/&lt;timestamp&gt;_&lt;id&gt;.jsonl</c>
/// (the account is <c>~/.pi/agent</c>, or <c>PI_CODING_AGENT_DIR</c>). The first line is the session (id, time, cwd);
/// the others are model/thinking changes and messages whose content is a list of text, thinking and toolCall blocks;
/// tool results arrive as their own messages. Thinking and system records are left out of the transcript.
/// </summary>
public sealed class PiSessionSource : ISessionSource
{
    public const string Id = "pi";

    /// <summary>Longest title taken from the first prompt, in characters.</summary>
    public const int MaxTitleLength = 80;

    private const int MaxToolInputLength = 200;
    private const int MaxToolOutputLength = 4 * 1024;
    private const int HeaderLines = 6;

    private static readonly StringComparison PathComparison =
        OperatingSystem.IsMacOS() || OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public string AgentId => Id;

    /// <summary>pi's configuration folder, which also holds <c>sessions/</c>.</summary>
    public string? DefaultDirectory(string home) => Path.Combine(home, ".pi", "agent");

    public Task<IReadOnlyList<AgentSessionInfo>> ListAsync(string accountDirectory, string projectPath, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<AgentSessionInfo>>(() => List(accountDirectory, projectPath, cancellationToken), cancellationToken);

    public Task<SessionTranscript> ReadAsync(AgentSessionInfo session, CancellationToken cancellationToken = default) =>
        Task.Run(() => new SessionTranscript(session, ReadTurns(session.FilePath, cancellationToken)), cancellationToken);

    private static List<AgentSessionInfo> List(string accountDirectory, string projectPath, CancellationToken ct)
    {
        var root = Path.Combine(accountDirectory, "sessions");
        if (!Directory.Exists(root))
        {
            return [];
        }
        var target = NormalizePath(projectPath);
        var result = new List<AgentSessionInfo>();
        foreach (var directory in Directories(root))
        {
            ct.ThrowIfCancellationRequested();
            var files = Files(directory);
            if (files.Count == 0)
            {
                continue;
            }
            // Every file of a folder shares the working directory the folder is named after; the newest file tells it.
            if (!CoversProject(files[^1], target, ct))
            {
                continue;
            }
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                if (Describe(file, accountDirectory, ct) is { } info)
                {
                    result.Add(info);
                }
            }
        }
        return [.. result.OrderByDescending(s => s.UpdatedAt)];
    }

    /// <summary>Whether the session file was started in the project folder or one of its subfolders.</summary>
    private static bool CoversProject(string file, string target, CancellationToken ct)
    {
        var cwd = ReadSessionHeader(file, ct)?.Cwd;
        if (string.IsNullOrEmpty(cwd))
        {
            return false;
        }
        var path = NormalizePath(cwd);
        return string.Equals(path, target, PathComparison)
            || path.StartsWith(target.EndsWith('/') ? target : target + "/", PathComparison);
    }

    private static AgentSessionInfo? Describe(string file, string accountDirectory, CancellationToken ct)
    {
        var id = SessionIdOf(file);
        string? cwd = null, model = null, title = null;
        DateTimeOffset? started = null, updated = null;
        var messages = 0;
        foreach (var line in Lines(file))
        {
            ct.ThrowIfCancellationRequested();
            using var document = TryParse(line);
            if (document is null)
            {
                continue;
            }
            var record = document.RootElement;
            var type = String(record, "type");
            if (type == "session")
            {
                started ??= Time(record, "timestamp");
                id = String(record, "id") ?? id;
                cwd ??= String(record, "cwd");
                continue;
            }
            if (type != "message" || !record.TryGetProperty("message", out var message))
            {
                continue;
            }
            var role = String(message, "role");
            var at = Time(record, "timestamp") ?? Time(message, "timestamp");
            if (at is { } time && (updated is null || time > updated))
            {
                updated = time;
            }
            if (role is not ("user" or "assistant"))
            {
                continue;
            }
            messages++;
            if (role == "user")
            {
                title ??= Shorten(ContentText(message), MaxTitleLength * 2);
            }
            else
            {
                model = String(message, "model") ?? model;
            }
        }
        if (messages == 0)
        {
            return null;
        }
        var written = new DateTimeOffset(File.GetLastWriteTimeUtc(file), TimeSpan.Zero);
        var first = started ?? updated ?? written;
        var last = updated ?? written;
        var name = title is { Length: > 0 } ? title : (cwd is { Length: > 0 } ? Path.GetFileName(cwd.TrimEnd('/')) : id);
        return new AgentSessionInfo(
            Id,
            accountDirectory,
            id,
            NormalizeTitle(name, MaxTitleLength) ?? id,
            first,
            last,
            messages,
            model,
            GitBranch: null,
            file);
    }

    private static List<SessionTurn> ReadTurns(string file, CancellationToken ct)
    {
        var turns = new List<Turn>();
        var calls = new Dictionary<string, Turn>(StringComparer.Ordinal);
        foreach (var line in Lines(file))
        {
            ct.ThrowIfCancellationRequested();
            using var document = TryParse(line);
            if (document is null)
            {
                continue;
            }
            var record = document.RootElement;
            if (String(record, "type") != "message" || !record.TryGetProperty("message", out var message))
            {
                continue;
            }
            var at = Time(record, "timestamp") ?? Time(message, "timestamp");
            var role = String(message, "role");
            if (role == "user")
            {
                var text = ContentText(message);
                if (text.Length > 0)
                {
                    turns.Add(new Turn { Role = SessionTurnRole.User, Text = text, Timestamp = at });
                }
                continue;
            }
            if (role == "toolResult")
            {
                var callId = String(message, "toolCallId");
                if (callId is not null && calls.TryGetValue(callId, out var call))
                {
                    call.Output = Shorten(ContentText(message), MaxToolOutputLength);
                }
                continue;
            }
            if (role != "assistant")
            {
                continue;
            }
            var spoken = ContentText(message);
            if (spoken.Length > 0)
            {
                turns.Add(new Turn { Role = SessionTurnRole.Assistant, Text = spoken, Timestamp = at });
            }
            if (!message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            {
                continue;
            }
            foreach (var block in content.EnumerateArray())
            {
                if (block.ValueKind != JsonValueKind.Object || String(block, "type") != "toolCall")
                {
                    continue;
                }
                var tool = new Turn
                {
                    Role = SessionTurnRole.Tool,
                    ToolName = String(block, "name"),
                    Text = SummarizeArguments(block),
                    Timestamp = at,
                };
                turns.Add(tool);
                if (String(block, "id") is { Length: > 0 } callId)
                {
                    calls[callId] = tool;
                }
            }
        }
        return [.. turns.Select(t => new SessionTurn(t.Role, t.Text, t.Timestamp, t.ToolName, t.Output))];
    }

    private static string ContentText(JsonElement message)
    {
        if (!message.TryGetProperty("content", out var content))
        {
            return "";
        }
        if (content.ValueKind == JsonValueKind.String)
        {
            return (content.GetString() ?? "").Trim();
        }
        if (content.ValueKind != JsonValueKind.Array)
        {
            return "";
        }
        var text = new StringBuilder();
        foreach (var block in content.EnumerateArray())
        {
            if (block.ValueKind != JsonValueKind.Object || String(block, "type") != "text")
            {
                continue;
            }
            if (String(block, "text") is not { Length: > 0 } part)
            {
                continue;
            }
            if (text.Length > 0)
            {
                text.AppendLine();
            }
            text.Append(part.Trim());
        }
        return text.ToString().Trim();
    }

    /// <summary>A one-line summary of a tool call: the first telling argument (a command, a path, a pattern).</summary>
    private static string SummarizeArguments(JsonElement block)
    {
        if (!block.TryGetProperty("arguments", out var arguments) || arguments.ValueKind != JsonValueKind.Object)
        {
            return "";
        }
        foreach (var name in (string[])["command", "cmd", "path", "file_path", "filePath", "pattern", "query", "url"])
        {
            if (arguments.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
                && value.GetString() is { Length: > 0 } text)
            {
                return Shorten(text.Replace('\n', ' '), MaxToolInputLength);
            }
        }
        foreach (var property in arguments.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String
                && property.Value.GetString() is { Length: > 0 } text)
            {
                return Shorten(text.Replace('\n', ' '), MaxToolInputLength);
            }
        }
        return Shorten(arguments.GetRawText().Replace('\n', ' '), MaxToolInputLength);
    }

    private static SessionHeader? ReadSessionHeader(string file, CancellationToken ct)
    {
        var read = 0;
        foreach (var line in Lines(file))
        {
            ct.ThrowIfCancellationRequested();
            using var document = TryParse(line);
            if (document is null)
            {
                continue;
            }
            var record = document.RootElement;
            if (String(record, "type") == "session")
            {
                return new SessionHeader(String(record, "id"), String(record, "cwd"));
            }
            if (++read >= HeaderLines)
            {
                break;
            }
        }
        return null;
    }

    private static IEnumerable<string> Lines(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 64 * 1024);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0)
            {
                yield return line;
            }
        }
    }

    private static JsonDocument? TryParse(string line)
    {
        try
        {
            return JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<string> Directories(string root)
    {
        try
        {
            return [.. Directory.EnumerateDirectories(root)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The session files of a folder, oldest first by write time (the newest tells the working directory).</summary>
    private static List<string> Files(string directory)
    {
        try
        {
            return [.. Directory.EnumerateFiles(directory, "*.jsonl")
                .OrderBy(File.GetLastWriteTimeUtc)];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string SessionIdOf(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var separator = name.IndexOf('_');
        return separator >= 0 && separator + 1 < name.Length ? name[(separator + 1)..] : name;
    }

    private static string NormalizePath(string path)
    {
        var trimmed = path.TrimEnd('/', '\\').Replace('\\', '/');
        return OperatingSystem.IsMacOS() || OperatingSystem.IsLinux() ? "/" + trimmed.TrimStart('/') : trimmed;
    }

    private static string? String(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTimeOffset? Time(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var milliseconds))
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        }
        if (value.ValueKind == JsonValueKind.String && DateTimeOffset.TryParse(value.GetString(), out var parsed))
        {
            return parsed;
        }
        return null;
    }

    private static string? NormalizeTitle(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }
        var collapsed = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return collapsed.Length <= max ? collapsed : collapsed[..max].TrimEnd() + "…";
    }

    private static string Shorten(string? text, int max)
    {
        text ??= "";
        return text.Length <= max ? text : text[..max] + "…";
    }

    private sealed record SessionHeader(string? Id, string? Cwd);

    /// <summary>A turn while its tool result may still arrive: tool results are separate messages.</summary>
    private sealed class Turn
    {
        public SessionTurnRole Role { get; init; }
        public string Text { get; init; } = "";
        public DateTimeOffset? Timestamp { get; init; }
        public string? ToolName { get; init; }
        public string? Output { get; set; }
    }
}
