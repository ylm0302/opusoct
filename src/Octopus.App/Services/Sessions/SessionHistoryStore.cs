using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Octopus.Agents.Sessions;
using Octopus.Platform;

namespace Octopus.App.Services.Sessions;

/// <summary>
/// The user's own marks on saved sessions (stars and renames, kept in the data directory, so they survive restarts)
/// and the on-disk index of what was read from the agents' folders (kept in the cache directory, safe to drop).
/// After a restart, unfolding a project lists its sessions from the index without reading the agents' folders
/// first: every cached session's file is checked for the same write time and existence, and a changed, missing or
/// extra file drops that scope's cache so the next read goes back to disk (the read then refreshes the index).
/// </summary>
public sealed class SessionHistoryStore(IAppPaths paths)
{
    private const char KeySeparator = '\u001F'; // unit separator: never in a path or an agent id

    private readonly string _marksPath = Path.Combine(paths.DataDirectory, "session-history.json");
    private readonly string _indexPath = Path.Combine(paths.CacheDirectory, "session-index.json");
    private readonly object _gate = new();
    private MarksDocument _marks = LoadMarks(paths);
    private IndexDocument _index = new();

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // ---------------- stars ----------------

    /// <summary>Whether the user starred this session: starred sessions sort to the top of their project's history.</summary>
    public bool IsStarred(string agentId, string sessionId)
    {
        lock (_gate) return _marks.Stars.Contains(Key(agentId, sessionId));
    }

    /// <summary>Stars (or unstars) a session and saves the marks file at once.</summary>
    public void SetStarred(string agentId, string sessionId, bool starred)
    {
        lock (_gate)
        {
            var set = new HashSet<string>(_marks.Stars, StringComparer.Ordinal);
            if (starred) set.Add(Key(agentId, sessionId)); else set.Remove(Key(agentId, sessionId));
            _marks = new MarksDocument([.. set], _marks.Renames);
            SaveMarks();
        }
    }

    // ---------------- renames ----------------

    /// <summary>The title the user gave this session, or null when it keeps the agent's own title.</summary>
    public string? CustomTitle(string agentId, string sessionId)
    {
        lock (_gate) return _marks.Renames.TryGetValue(Key(agentId, sessionId), out var title) ? title : null;
    }

    /// <summary>Renames a session (null clears the custom title) and saves the marks file at once.</summary>
    public void SetCustomTitle(string agentId, string sessionId, string? title)
    {
        lock (_gate)
        {
            var map = new Dictionary<string, string>(_marks.Renames, StringComparer.Ordinal);
            var key = Key(agentId, sessionId);
            if (string.IsNullOrWhiteSpace(title)) map.Remove(key); else map[key] = title.Trim();
            _marks = new MarksDocument(_marks.Stars, map);
            SaveMarks();
        }
    }

    /// <summary>Drops a session's marks after its file was deleted, so a recreated session starts clean.</summary>
    public void Forget(string agentId, string sessionId)
    {
        lock (_gate)
        {
            var key = Key(agentId, sessionId);
            var set = new HashSet<string>(_marks.Stars, StringComparer.Ordinal);
            var map = new Dictionary<string, string>(_marks.Renames, StringComparer.Ordinal);
            if (set.Remove(key) | map.Remove(key))
            {
                _marks = new MarksDocument([.. set], map);
                SaveMarks();
            }
        }
    }

    // ---------------- index (the persisted read cache) ----------------

    /// <summary>
    /// The sessions read earlier for one agent in one scope folder, when every cached session's file is still there
    /// with the write time it was read at. False when the scope was never read, or anything changed since.
    /// </summary>
    public bool TryGetSessions(string agentId, string scope, out IReadOnlyList<AgentSessionInfo> sessions)
    {
        sessions = [];
        ScopeCache? cached;
        lock (_gate)
        {
            if (!_index.Scopes.TryGetValue(Key(agentId, scope), out cached) || cached.Sessions is not { Count: > 0 })
            {
                return false;
            }
        }
        // Validating outside the lock: file stats only, no store state is touched.
        foreach (var s in cached.Sessions)
        {
            try
            {
                if (!File.Exists(s.FilePath) || File.GetLastWriteTimeUtc(s.FilePath).Ticks != cached.Stamps.GetValueOrDefault(s.FilePath))
                {
                    return false;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
        sessions = cached.Sessions;
        return true;
    }

    /// <summary>Stores what one agent's folders gave for one scope, with the write times to validate next time.</summary>
    public void SaveSessions(string agentId, string scope, IReadOnlyList<AgentSessionInfo> sessions)
    {
        var stamps = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var s in sessions)
        {
            try
            {
                if (File.Exists(s.FilePath)) stamps[s.FilePath] = File.GetLastWriteTimeUtc(s.FilePath).Ticks;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // A file that cannot be stated now is checked for existence on validation: not recorded, so it misses.
            }
        }
        lock (_gate)
        {
            var map = new Dictionary<string, ScopeCache>(_index.Scopes, StringComparer.Ordinal);
            map[Key(agentId, scope)] = new ScopeCache(sessions, stamps);
            _index = new IndexDocument(map);
            SaveIndex();
        }
    }

    /// <summary>Drops the whole index (the settings' "rebuild session index"): every read goes back to disk once.</summary>
    public void ClearIndex()
    {
        lock (_gate)
        {
            _index = new IndexDocument();
            SaveIndex();
        }
    }

    // ---------------- plumbing ----------------

    private static string Key(string a, string b) => a + KeySeparator + b;

    private static MarksDocument LoadMarks(IAppPaths paths)
    {
        var path = Path.Combine(paths.DataDirectory, "session-history.json");
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize(File.ReadAllText(path), SessionHistoryJsonContext.Default.MarksDocument) is { } marks)
            {
                return marks;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged marks file is ignored: stars and renames are a convenience, never worth failing over.
        }
        return new MarksDocument();
    }

    private void SaveMarks() => WriteJson(_marksPath, SessionHistoryJsonContext.Default.MarksDocument, _marks);

    private void SaveIndex() => WriteJson(_indexPath, SessionHistoryJsonContext.Default.IndexDocument, _index);

    private static void WriteJson<T>(string path, JsonTypeInfo<T> type, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, type));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing breaks when a mark or the index cannot be written: the next read just misses.
        }
    }
}

internal sealed record MarksDocument(List<string> Stars, Dictionary<string, string> Renames)
{
    public MarksDocument() : this([], []) { }
}

internal sealed record IndexDocument(Dictionary<string, ScopeCache> Scopes)
{
    public IndexDocument() : this([]) { }
}

internal sealed record ScopeCache(IReadOnlyList<AgentSessionInfo> Sessions, Dictionary<string, long> Stamps);

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(MarksDocument))]
[JsonSerializable(typeof(IndexDocument))]
[JsonSerializable(typeof(ScopeCache))]
[JsonSerializable(typeof(AgentSessionInfo))]
internal sealed partial class SessionHistoryJsonContext : JsonSerializerContext;
