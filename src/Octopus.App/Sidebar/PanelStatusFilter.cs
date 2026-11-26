namespace Octopus.App.Sidebar;

/// <summary>
/// The quick filter above the project tree: everything, the items at work, or the ones that stopped to ask the user.
/// </summary>
public enum PanelStatusFilter
{
    /// <summary>Every row (the history included).</summary>
    All,
    /// <summary>Agents and terminals working on a turn.</summary>
    Running,
    /// <summary>Agents waiting for the user, or whose turn failed.</summary>
    Waiting,
}
