using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Octopus.App.Common;
using Octopus.App.Localization;

namespace Octopus.App.Sidebar;

/// <summary>
/// The 230 px panel: the device echo, the offline banner, the project filter and the tree of every project of the
/// device. Each project folds out over its items (<see cref="ProjectNodeView"/>); the current project's node carries
/// the details (the name editor, the path, the workspace section and the reorderable item list). A folder dragged from
/// the Finder onto the panel becomes a project.
/// </summary>
public partial class ProjectPanelView : UserControl
{
    public ProjectPanelView()
    {
        InitializeComponent();
        // Real files only, and the panel's handlers see even drags a nested control already handled (Arc's
        // reorderable rows): for those (application formats, no files) the panel leaves the effects alone.
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOverFolder, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DragLeaveEvent, OnDragLeaveFolder, RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(DragDrop.DropEvent, OnDropFolder, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private ProjectPanelViewModel? Model => DataContext as ProjectPanelViewModel;

    private void OnDragOverFolder(object? sender, DragEventArgs e)
    {
        if (Model is not { CanAcceptFolderDrop: true } || e.DataTransfer.TryGetFiles() is not { Length: > 0 })
        {
            // Not a folder drop (the rail's squares, a row reorder): keep whatever the inner control decided.
            DropOverlay.IsVisible = false;
            return;
        }
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
        DropOverlay.IsVisible = true;
    }

    private void OnDragLeaveFolder(object? sender, DragEventArgs e)
    {
        if (DropOverlay.IsVisible)
        {
            DropOverlay.IsVisible = false;
        }
    }

    private void OnDropFolder(object? sender, DragEventArgs e)
    {
        DropOverlay.IsVisible = false;
        if (Model is not { CanAcceptFolderDrop: true } || e.DataTransfer.TryGetFiles() is not { Length: > 0 })
        {
            return;
        }
        e.DragEffects = DragDropEffects.Copy;
        e.Handled = true;
        var folders = new List<string>();
        foreach (var file in e.DataTransfer.TryGetFiles() ?? [])
        {
            if (file.TryGetLocalPath() is { } path && Directory.Exists(path))
            {
                folders.Add(path);
            }
        }
        if (folders.Count > 0)
        {
            Model.AddDroppedFolders(folders);
        }
    }
}
