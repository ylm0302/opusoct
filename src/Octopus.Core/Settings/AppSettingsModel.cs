using Octopus.Core.Agents;

namespace Octopus.Core.Settings;

/// <summary>The content of settings.json.</summary>
public sealed class AppSettingsModel
{
    public int Version { get; set; } = 2;
    public AppearanceSettings Appearance { get; set; } = new();
    public WindowSettings? Window { get; set; }
    public SidebarSettings Sidebar { get; set; } = new();
    public RightPanelSettings RightPanel { get; set; } = new();
    public TerminalSettings Terminal { get; set; } = new();
    public AgentSettings Agents { get; set; } = new();
    public UpdateSettings Updates { get; set; } = new();
    public TraySettings Tray { get; set; } = new();
    public RemoteSettings Remote { get; set; } = new();
    public WorkspaceSettings Workspaces { get; set; } = new();
    public WorkspaceCleanupSettings WorkspaceCleanup { get; set; } = new();
    public ExperimentalSettings Experiments { get; set; } = new();
    public HistorySettings History { get; set; } = new();
    public AgentGuiSettings AgentGui { get; set; } = new();
}

/// <summary>Opt-in / preview capabilities controlled from the Experiments settings page.</summary>
public sealed class ExperimentalSettings
{
    /// <summary>Use Arc's Monaco-based <c>CodeEditor</c> for code tabs and Markdown source mode (off: lightweight read-only viewer).</summary>
    public bool CodeEditor { get; set; } = true;

    /// <summary>Use Arc's Monaco-based <c>DiffEditor</c> for git diffs (off: read-only unified diff view).</summary>
    public bool DiffEditor { get; set; } = true;

    /// <summary>
    /// Start installed local language servers (LSP) on demand for code tabs to provide completion, hover docs,
    /// diagnostics and go-to-definition. Requires <see cref="CodeEditor"/>.
    /// </summary>
    public bool LanguageServer { get; set; }
}

/// <summary>Global preferences for isolated branch workspaces (git worktrees).</summary>
public sealed class WorkspaceSettings
{
    /// <summary>
    /// Custom root folder where new branch workspaces are created (<c>&lt;root&gt;/&lt;project&gt;/&lt;branch&gt;</c>).
    /// Null or empty uses the default <c>~/.octopus/workspaces</c>. Supports a leading <c>~</c>.
    /// </summary>
    public string? RootDirectory { get; set; }
}

/// <summary>Automatic branch workspace (git worktree) cleanup rules.</summary>
public sealed class WorkspaceCleanupSettings
{
    public const int DefaultInactiveDays = 30;
    public const int MinInactiveDays = 1;
    public const int MaxInactiveDays = 365;
    public const int DefaultCheckIntervalMinutes = 60;
    public const int MinCheckIntervalMinutes = 15;
    public const int MaxCheckIntervalMinutes = 1440;
    public const int DefaultUnchangedGraceHours = 1;
    public const int MaxUnchangedGraceHours = 168;

    /// <summary>Remove workspaces whose pull request or branch is merged into the default branch and contains all local content.</summary>
    public bool DeleteMerged { get; set; }
    /// <summary>Remove workspaces with no commits ahead of the default branch and no local edits.</summary>
    public bool DeleteUnchanged { get; set; }
    /// <summary>Remove workspaces with no activity for at least <see cref="InactiveDays"/> days.</summary>
    public bool DeleteInactive { get; set; }
    /// <summary>Days without activity before a workspace qualifies for the inactive rule.</summary>
    public int InactiveDays { get; set; } = DefaultInactiveDays;
    /// <summary>Delete the local branch together with the worktree when the branch is merged; unmerged branches are always kept.</summary>
    public bool DeleteMergedBranch { get; set; } = true;
    /// <summary>How often scheduled automatic cleanup checks run, in minutes.</summary>
    public int CheckIntervalMinutes { get; set; } = DefaultCheckIntervalMinutes;
    /// <summary>Minimum age (in hours) before an unchanged workspace is automatically removed.</summary>
    public int UnchangedGraceHours { get; set; } = DefaultUnchangedGraceHours;
    /// <summary>Run non-interactive <c>git fetch --all --prune</c> before checking merge status.</summary>
    public bool FetchBeforeCheck { get; set; }

    public bool HasAutoRulesEnabled() => DeleteMerged || DeleteUnchanged || DeleteInactive;
}

/// <summary>The icon in the notification area (Windows, Linux) or the menu bar (macOS).</summary>
/// <summary>Remote operation: whether other devices may reach this computer (design/12-远程操作.md §7.1).</summary>
public sealed class RemoteSettings
{
    /// <summary>The port other devices of the local network connect to.</summary>
    public const int DefaultLanPort = 47600;

    /// <summary>The name other devices see; null or empty: the computer's name.</summary>
    public string? DeviceName { get; set; }
    /// <summary>Listen for paired devices on the local network. Off until the person turns it on.</summary>
    public bool LanEnabled { get; set; }
    public int LanPort { get; set; } = DefaultLanPort;

    /// <summary>The relay service this computer uses to reach hosts outside its network, and to be reached; null: none. Its access token is not here but in the keystore.</summary>
    public string? RelayUrl { get; set; }
    /// <summary>Stay connected to the relay so that paired devices can reach this computer through it. Off until the person turns it on.</summary>
    public bool RelayHostEnabled { get; set; }
    /// <summary>
    /// Devices signed in to the same account may come in with this computer's access password (design/16). On unless
    /// the person turns it off; the password itself is in the keystore.
    /// </summary>
    public bool PasswordAccessEnabled { get; set; } = true;
}

public sealed class TraySettings
{
    public bool Enabled { get; set; } = true;
    /// <summary>The window's close button hides the window to the tray instead of quitting; Quit in the tray menu (or the app menu) quits.</summary>
    public bool CloseToTray { get; set; }
}

/// <summary>Automatic updates (design/10-自动更新.md §9).</summary>
public sealed class UpdateSettings
{
    /// <summary><c>auto</c> (download, install on quit), <c>notify</c> (tell only) or <c>off</c> (check only when asked).</summary>
    public string Mode { get; set; } = Octopus.Core.Updates.UpdateSettingValues.Auto;
    /// <summary><c>stable</c> or <c>preview</c>; null follows the running version (a preview receives previews).</summary>
    public string? Channel { get; set; }
    /// <summary>The version the person chose to skip; only a newer one is offered.</summary>
    public string? SkippedVersion { get; set; }
}

/// <summary>The layout style (density) of the desktop interface.</summary>
public static class UiDensityValues
{
    /// <summary>Tighter spacing and row heights to display more information at once (system default).</summary>
    public const string Compact = "compact";
    /// <summary>More generous spacing and breathing room.</summary>
    public const string Comfortable = "comfortable";

    public static bool IsKnown(string? value) => value is Compact or Comfortable;
}


public sealed class AppearanceSettings
{
    /// <summary><c>system</c>, <c>light</c> or <c>dark</c>.</summary>
    public string Theme { get; set; } = "system";
    /// <summary>macOS-native text smoothing (subpixel antialiasing); true by default.</summary>
    public bool FontSmoothing { get; set; } = true;
    /// <summary>The interface's base font size in px (12-18); 14 by default.</summary>
    public double InterfaceFontSize { get; set; } = 13;
    /// <summary>The base font size of code in chats and diff views in px (10-16); 12 by default.</summary>
    public double CodeFontSize { get; set; } = 12;
    /// <summary>Accent seed color (<c>#AARRGGBB</c>); null is the default accent.</summary>
    public string? Accent { get; set; }
    /// <summary>Interface layout style: <c>compact</c> (default) or <c>comfortable</c>.</summary>
    public string Density { get; set; } = UiDensityValues.Compact;
    /// <summary>BCP 47 tag; null is the language the app starts with.</summary>
    public string? Language { get; set; }
}

public sealed class WindowSettings
{
    public int X { get; set; }
    public int Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsMaximized { get; set; }
}

public sealed class SidebarSettings
{
    public bool IsCollapsed { get; set; }
    public double Width { get; set; } = 260;
}

/// <summary>The panel on the right: files of the project folder and, in a git repository, source control.</summary>
public sealed class RightPanelSettings
{
    public bool IsOpen { get; set; }
    public double Width { get; set; } = 300;
    /// <summary>The tab shown last: <c>files</c>, <c>git</c> or <c>tunnels</c>.</summary>
    public string Tab { get; set; } = "files";
}

public sealed class TerminalSettings
{
    /// <summary>Null is the platform's default monospace stack.</summary>
    public string? FontFamily { get; set; }
    public double FontSize { get; set; } = 13;
    public int ScrollbackLines { get; set; } = 10_000;
    /// <summary>Absolute path of the shell; null detects the user's shell.</summary>
    public string? Shell { get; set; }
    /// <summary>Agents that were open come back when the app starts. Off: every start begins without them (files stay).</summary>
    public bool RestoreItemsOnStartup { get; set; } = true;
    /// <summary>Restored agents continue their previous session when supported instead of starting fresh.</summary>
    public bool ResumeAgentsOnRestart { get; set; } = true;
    /// <summary>Ask before pasting text with several lines into a program that does not use bracketed paste.</summary>
    public bool ConfirmMultilinePaste { get; set; } = true;
}

public sealed class AgentSettings
{
    public string? DefaultAgentId { get; set; }
    /// <summary>Global default surface for ACP-capable agents (<see cref="AgentSurface.Gui"/> or <see cref="AgentSurface.Terminal"/>). Non-ACP agents always use Terminal.</summary>
    public AgentSurface DefaultSurface { get; set; } = AgentSurface.Terminal;
    /// <summary>How ACP adapters (e.g. Claude/Codex official adapters) are resolved when not installed natively.</summary>
    public AcpAdapterPolicy AcpAdapterPolicy { get; set; } = AcpAdapterPolicy.UseLocalRunners;
    /// <summary>Advertises <c>elicitation.form</c> to ACP agents whose dialect supports structured form questions.</summary>
    public bool AcpEnableFormElicitation { get; set; } = true;
    /// <summary>The permission level of every agent that has none of its own.</summary>
    public string DefaultPermission { get; set; } = PermissionModes.Default;
    /// <summary>
    /// Agents started here use the operating system's proxy, unless their environment already names one
    /// (<c>HTTP_PROXY</c>, <c>HTTPS_PROXY</c> or <c>ALL_PROXY</c>). Off: agents start with the environment as it is.
    /// </summary>
    public bool UseSystemProxy { get; set; } = true;
    public Dictionary<string, AgentProfile> Profiles { get; set; } = [];

    /// <summary>The last expanded/collapsed choice for each agent on the settings page.</summary>
    public Dictionary<string, bool> ExpansionStates { get; set; } = [];

    /// <summary>The profile of an agent; a new, unsaved one when the user has not configured it.</summary>
    public AgentProfile ProfileOf(string agentId) =>
        Profiles.TryGetValue(agentId, out var profile) ? profile : new AgentProfile();
}

/// <summary>The sort order of the sidebar's session history sections.</summary>
public static class HistorySortValues
{
    public const string Updated = "updated";
    public const string Created = "created";
    public static bool IsKnown(string? value) => value is Updated or Created;
}

/// <summary>The sidebar's session history sections: starred sessions, renames and how old sessions are treated.</summary>
public sealed class HistorySettings
{
    /// <summary>What the rows follow: <see cref="HistorySortValues.Updated"/> (default) or <see cref="HistorySortValues.Created"/>. Starred rows stay on top either way.</summary>
    public string SortBy { get; set; } = HistorySortValues.Updated;
    /// <summary>Sessions older than this many days are deleted automatically (starred sessions are kept); 0, the default, never deletes anything.</summary>
    public int RetentionDays { get; set; }
}

/// <summary>How an agent's GUI conversation behaves and looks. Every default matches the behavior before these settings existed.</summary>
public sealed class AgentGuiSettings
{
    /// <summary>Which key sends the message: <c>enter</c> (default; Cmd/Ctrl+Enter also sends, Shift+Enter breaks the line) or <c>cmdEnter</c> (Enter breaks the line).</summary>
    public string SendKey { get; set; } = SendKeyValues.Enter;
    /// <summary>The timeline follows the newest output while the user sits at its bottom; scrolling up pauses the follow. On by default.</summary>
    public bool FollowStream { get; set; } = true;
    /// <summary>Per-message timestamps in the timeline: <c>off</c> (default), <c>relative</c> or <c>absolute</c>.</summary>
    public string Timestamps { get; set; } = TimestampValues.Off;
    /// <summary>How tool calls and thinking blocks start out: <c>completed</c> (default: finished ones folded), <c>expanded</c> or <c>collapsed</c>.</summary>
    public string ToolCollapse { get; set; } = ToolCollapseValues.Completed;
    /// <summary>How file edits are shown in the timeline: <c>single</c> (default), <c>split</c> (side by side) or <c>off</c> (the path only).</summary>
    public string InlineDiff { get; set; } = InlineDiffValues.Single;
    /// <summary>The chat text's font size in px (11-18); 13 like the interface.</summary>
    public double ChatFontSize { get; set; } = 13;
    /// <summary>The chat text's line height multiplier (1.2-2.0); 1.55.</summary>
    public double ChatLineHeight { get; set; } = 1.55;
    /// <summary>The chat's own density: <c>compact</c> (default) or <c>comfortable</c>, without touching the rest of the interface.</summary>
    public string ChatDensity { get; set; } = UiDensityValues.Compact;
    /// <summary>The empty state shows the quick prompt buttons (overview, diff, tests). On by default.</summary>
    public bool EmptyStateShortcuts { get; set; } = true;
    /// <summary>Sending while a turn runs: <c>queue</c> (default: the message waits for the turn to end), <c>interrupt</c> (the turn is cancelled) or <c>append</c> (the message joins the running turn).</summary>
    public string SendWhileRunning { get; set; } = SendWhileRunningValues.Queue;
    /// <summary>How long after a cancel request the turn is given to end on its own, in seconds (1-10); 2 as before.</summary>
    public int CancelGraceSeconds { get; set; } = 2;
    /// <summary>Show the send button beside the composer. On by default.</summary>
    public bool ShowSendButton { get; set; } = true;
    /// <summary>Show the "continue in terminal" button of the composer's menu. On by default.</summary>
    public bool ShowContinueInTerminal { get; set; } = true;
    /// <summary>A permission card takes the keyboard focus when it appears (Enter picks the highlighted action). On by default.</summary>
    public bool ApprovalAutoFocus { get; set; } = true;
    /// <summary>With "always allow" remembered per session: how many minutes a remembered approval stays valid (1-120); 10, or 0 to turn remembering off.</summary>
    public int ApprovalRememberMinutes { get; set; } = 10;
    /// <summary>Which folders and file types the @ file picker skips.</summary>
    public MentionExcludeSettings MentionExclude { get; set; } = new();
}

public static class SendKeyValues
{
    public const string Enter = "enter";
    public const string CmdEnter = "cmdEnter";
    public static bool IsKnown(string? value) => value is Enter or CmdEnter;
}

public static class TimestampValues
{
    public const string Off = "off";
    public const string Relative = "relative";
    public const string Absolute = "absolute";
    public static bool IsKnown(string? value) => value is Off or Relative or Absolute;
}

public static class ToolCollapseValues
{
    public const string Completed = "completed";
    public const string Expanded = "expanded";
    public const string Collapsed = "collapsed";
    public static bool IsKnown(string? value) => value is Completed or Expanded or Collapsed;
}

public static class InlineDiffValues
{
    public const string Off = "off";
    public const string Single = "single";
    public const string Split = "split";
    public static bool IsKnown(string? value) => value is Off or Single or Split;
}

public static class SendWhileRunningValues
{
    public const string Queue = "queue";
    public const string Interrupt = "interrupt";
    public const string Append = "append";
    public static bool IsKnown(string? value) => value is Queue or Interrupt or Append;
}

/// <summary>The folders, file types and custom rules the @ file picker skips: build output and artifacts never belong in a prompt.</summary>
public sealed class MentionExcludeSettings
{
    /// <summary>Folder names skipped wherever they appear (bin, obj, dist, build, node_modules, .next…).</summary>
    public string[] Directories { get; set; } = ["bin", "obj", "dist", "build", "node_modules", ".next"];
    /// <summary>File extensions skipped (.dll, .pdb, .class, .pyc, .o…), with the dot.</summary>
    public string[] Extensions { get; set; } = [".dll", ".pdb", ".class", ".pyc", ".o"];
    /// <summary>Custom rules, one per line: a trailing <c>/</c> skips a folder name, a <c>*.</c> pattern skips matching file names.</summary>
    public string[] Custom { get; set; } = [];
}
