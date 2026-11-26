using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Octopus.Agents.Sessions;
using Octopus.App.Services.Sessions;

namespace Octopus.App.Sidebar;

/// <summary>
/// One past session of a project shown in its tree node's history section: the agent's icon, the session's
/// title (the user can rename it with a double-click) and its star. Clicking the row continues the session: the
/// agent's tab opens in the main window with the conversation's history and its input box ready — typing
/// continues right where the session left off. The delete button (shown under the pointer) removes the session
/// from the agent's storage for good. Starred sessions sort to the top of their section.
/// </summary>
public sealed partial class SessionHistoryRowViewModel : ObservableObject
{
    private readonly Func<SessionHistoryRowViewModel, Task> _resume;
    private readonly Func<SessionHistoryRowViewModel, Task> _delete;
    private readonly SessionHistoryStore? _marks;
    /// <summary>Notified after a star or a rename: the owning node re-sorts its rows.</summary>
    private readonly Action<SessionHistoryRowViewModel>? _changed;

    public SessionHistoryRowViewModel(
        string projectId,
        AgentSessionInfo info,
        string agentName,
        string whenText,
        Func<SessionHistoryRowViewModel, Task> resume,
        Func<SessionHistoryRowViewModel, Task> delete,
        SessionHistoryStore? marks = null,
        Action<SessionHistoryRowViewModel>? changed = null)
    {
        ProjectId = projectId;
        Info = info;
        AgentName = agentName;
        WhenText = whenText;
        _resume = resume;
        _delete = delete;
        _marks = marks;
        _changed = changed;
        IsStarred = marks?.IsStarred(info.AgentId, info.SessionId) == true;
        DisplayTitle = CustomTitleOf(info);
    }

    public string ProjectId { get; }
    public AgentSessionInfo Info { get; }
    public string AgentId => Info.AgentId;
    /// <summary>The agent's own name, for its icon's fallback tile and its tooltip.</summary>
    public string AgentName { get; }
    public string WhenText { get; }

    /// <summary>The title the row shows: the user's rename when there is one, the agent's own title otherwise.</summary>
    [ObservableProperty] public partial string DisplayTitle { get; private set; }

    /// <summary>The user's star: starred rows sort first and are never auto-cleaned.</summary>
    [ObservableProperty] public partial bool IsStarred { get; private set; }

    /// <summary>True while the title is being edited in place (double-click): the row swaps its label for a text box.</summary>
    [ObservableProperty] public partial bool IsEditingTitle { get; set; }
    /// <summary>The text of the in-place title editor.</summary>
    [ObservableProperty] public partial string EditedTitle { get; set; } = "";

    /// <summary>The session's tab (or, as a fallback, its document) is being opened.</summary>
    [ObservableProperty] public partial bool IsBusy { get; set; }
    /// <summary>The session's file is being deleted.</summary>
    [ObservableProperty] public partial bool IsDeleting { get; set; }

    /// <summary>Continues the session in the main window.</summary>
    [RelayCommand] private Task ResumeAsync() => _resume(this);

    /// <summary>Deletes the session from the agent's storage; the row goes with it.</summary>
    [RelayCommand] private Task DeleteAsync() => _delete(this);

    /// <summary>Stars or unstars the session; the section re-sorts so starred rows float to the top.</summary>
    [RelayCommand]
    private void ToggleStar()
    {
        _marks?.SetStarred(AgentId, Info.SessionId, !IsStarred);
        IsStarred = !IsStarred;
        _changed?.Invoke(this);
    }

    /// <summary>Starts the in-place title editor with the current title.</summary>
    [RelayCommand]
    private void BeginRename()
    {
        EditedTitle = DisplayTitle;
        IsEditingTitle = true;
    }

    /// <summary>Commits the rename (an empty text cancels it); the agent's own title is untouched.</summary>
    public void CommitRename()
    {
        if (!IsEditingTitle) return;
        IsEditingTitle = false;
        var title = EditedTitle.Trim();
        if (title.Length > 0 && !string.Equals(title, DisplayTitle, StringComparison.Ordinal))
        {
            _marks?.SetCustomTitle(AgentId, Info.SessionId, title);
            DisplayTitle = title;
            _changed?.Invoke(this);
        }
    }

    /// <summary>Leaves the editor keeping the title as it was.</summary>
    public void CancelRename()
    {
        if (!IsEditingTitle) return;
        IsEditingTitle = false;
        EditedTitle = "";
    }

    private string CustomTitleOf(AgentSessionInfo info) =>
        _marks?.CustomTitle(info.AgentId, info.SessionId) is { Length: > 0 } title
            ? title
            : (string.IsNullOrWhiteSpace(info.Title) ? info.SessionId : info.Title);
}
