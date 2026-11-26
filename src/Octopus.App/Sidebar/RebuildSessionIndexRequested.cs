namespace Octopus.App.Sidebar;

/// <summary>Sent (through the messenger) when the settings' diagnostics page asks the sidebar to drop every cached
/// session read and read the agents' folders again: the persisted index is cleared first, so the reads go to disk.</summary>
public sealed record RebuildSessionIndexRequested;
