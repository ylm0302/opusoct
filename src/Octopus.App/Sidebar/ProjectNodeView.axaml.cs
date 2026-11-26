using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Octopus.App.Common;
using TKCode.Arc;
using Octopus.App.Localization;

namespace Octopus.App.Sidebar;

/// <summary>
/// One project of the sidebar tree: the header row (a folder, the name, the activity badges) and, when open, its
/// rows (a "new session" starter for the other projects, the current project's details block, and the past
/// sessions). The header row carries the project's context menu — what the rail's square had before the rail went
/// away. No panel events are subscribed here: a rebuild swaps the nodes wholesale and nothing may be left listening.
/// </summary>
public partial class ProjectNodeView : UserControl
{
    public ProjectNodeView()
    {
        InitializeComponent();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // The menu follows the node the view is showing; a rebuilt tree re-attaches it to the new nodes.
        if (DataContext is ProjectNodeViewModel node && node.Chip is { } chip)
        {
            var entries = new List<MenuFactory.Entry>
            {
                new(AppLangResources.Get(AppLangResourceKind.RenameProject), chip.RenameCommand, Glyph: ArcIcons.Pencil),
                new(AppLangResources.Get(AppLangResourceKind.ChangeProjectIcon), chip.ChangeIconCommand, Glyph: ArcIcons.Image),
                new(AppLangResources.Get(AppLangResourceKind.MoveToGroup), null, Glyph: ArcIcons.Folder) { Children = ProjectChipView.GroupMenuOf(chip) },
            };
            if (chip.HasAgentAccounts)
            {
                entries.Add(new(AppLangResources.Get(AppLangResourceKind.ProjectAgentAccountsMenu), null, Glyph: ArcIcons.Sparkles)
                {
                    Children = ProjectChipView.AgentAccountsMenuOf(chip),
                });
            }
            if (node.IsCurrent && node.Panel.CanCreateWorkspace)
            {
                entries.Add(new(AppLangResources.Get(AppLangResourceKind.WorkspaceNewBranch), node.Panel.NewBranchWorkspaceCommand,
                    SeparatorBefore: true, Glyph: ArcIcons.GitBranch));
            }
            entries.Add(new(AppLangResources.Get(AppLangResourceKind.RevealInFileManager), chip.RevealCommand, Glyph: ArcIcons.FolderOpen));
            entries.Add(new(AppLangResources.Get(AppLangResourceKind.RemoveProject), chip.RemoveCommand, IsDestructive: true, SeparatorBefore: true, Glyph: ArcIcons.Trash2));
            MenuFactory.Attach(NodeHeadButton, entries);
            // The row's ··· button opens the same menu on a plain click; the header itself keeps its click for
            // folding the project (a right-click there opens the menu).
            MenuFactory.Attach(NodeMoreButton, entries);
            NodeHeadButton.SetValue(TKCode.Arc.ContextMenu.OpensOnClickProperty, false);
        }
    }

    /// <summary>Starts a session in this project: it becomes the current one and the default agent (or a terminal)
    /// opens in it, in the main window.</summary>
    private void OnNewSessionClick(object? sender, RoutedEventArgs e) =>
        (DataContext as ProjectNodeViewModel)?.Panel.StartSession((ProjectNodeViewModel)DataContext!);

    /// <summary>A double-click on a history row's title starts the in-place rename editor.</summary>
    private void OnHistoryTitleDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: SessionHistoryRowViewModel row })
        {
            e.Handled = true;
            row.BeginRenameCommand.Execute(null);
        }
    }

    /// <summary>The rename editor's keys: Enter keeps the text, Escape puts the old title back.</summary>
    private void OnHistoryTitleKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Control { DataContext: SessionHistoryRowViewModel row }) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            row.CommitRename();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            row.CancelRename();
        }
    }

    /// <summary>Leaving the editor (without Escape) keeps the edited text: a click elsewhere is a save, not a cancel.</summary>
    private void OnHistoryTitleLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SessionHistoryRowViewModel row })
        {
            row.CommitRename();
        }
    }
}
