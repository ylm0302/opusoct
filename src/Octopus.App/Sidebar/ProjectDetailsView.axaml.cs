using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Octopus.App.Launcher;
using TKCode.Arc;

namespace Octopus.App.Sidebar;

/// <summary>
/// The current project's block under its tree node: the compact reorderable item list, the "+ item" launcher anchor
/// and the workspace groups. Built only while the node is the current one (the content control stays empty otherwise).
/// The project's name is renamed from its row's ··· menu (a dialog), so the block never repeats it or shifts the tree.
/// </summary>
public partial class ProjectDetailsView : UserControl
{
    private ProjectPanelViewModel? _model;

    public ProjectDetailsView()
    {
        InitializeComponent();
        ItemList.ItemTitleSelector = item => (item as ItemRowViewModel)?.Title ?? "";
        ItemList.ContainerPrepared += (_, e) => MakeCompact(e.Container);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        _model = DataContext as ProjectPanelViewModel;
    }

    private static readonly AttachedProperty<bool> s_compactWiredProperty =
        AvaloniaProperty.RegisterAttached<ProjectDetailsView, TemplatedControl, bool>("CompactWired");
    private static readonly AttachedProperty<IDisposable?> s_rowBackgroundSubProperty =
        AvaloniaProperty.RegisterAttached<ProjectDetailsView, TemplatedControl, IDisposable?>("RowBackgroundSub");

    /// <summary>
    /// Arc's reorderable row is a card with a large grip on the left and a position number; a sidebar row is flat and
    /// 30px high, with a small grip at its right end that shows under the pointer. The parts are Arc's own (its grip
    /// cannot be created from outside), restyled with local values, so dragging and the keyboard work as in Arc.
    /// </summary>
    private void MakeCompact(Control container)
    {
        if (container is not TemplatedControl item || item.GetValue(s_compactWiredProperty))
        {
            return;
        }
        item.SetValue(s_compactWiredProperty, true);
        Control? currentHandle = null;
        void Show()
        {
            if (currentHandle is { } h) h.Opacity = item.IsPointerOver || h.IsKeyboardFocusWithin ? 1 : 0;
        }
        void OnHandleFocus(object? s, RoutedEventArgs _) => Show();

        item.PropertyChanged += (_, change) =>
        {
            if (change.Property == IsPointerOverProperty) Show();
        };
        item.DetachedFromVisualTree += (_, _) =>
        {
            item.GetValue(s_rowBackgroundSubProperty)?.Dispose();
            item.SetValue(s_rowBackgroundSubProperty, null);
        };
        item.TemplateApplied += (_, e) =>
        {
            item.GetValue(s_rowBackgroundSubProperty)?.Dispose();
            item.SetValue(s_rowBackgroundSubProperty, null);
            if (currentHandle is not null)
            {
                currentHandle.GotFocus -= OnHandleFocus;
                currentHandle.LostFocus -= OnHandleFocus;
                currentHandle = null;
            }
            if (e.NameScope.Find<Border>("PART_Row") is not { } row
                || e.NameScope.Find<Control>("PART_Handle") is not { } handle)
            {
                return;
            }
            currentHandle = handle;
            // The block's own color: invisible at rest, and it covers the rows a lifted row passes over.
            if (item.IsAttachedToVisualTree())
            {
                item.SetValue(s_rowBackgroundSubProperty, row.Bind(Border.BackgroundProperty, DetailsRoot.GetObservable(Panel.BackgroundProperty)));
            }
            row.BorderThickness = default;
            row.BoxShadow = default;
            row.MinHeight = 0;
            row.Padding = default;
            if (e.NameScope.Find<ContentPresenter>("PART_ContentPresenter") is { } content)
            {
                content.Margin = default;
            }
            var presenter = e.NameScope.Find<ContentPresenter>("PART_ContentPresenter");
            foreach (var part in (handle.Parent as Panel)?.Children ?? [])
            {
                // What is left beside the grip and the content is the position number.
                if (!ReferenceEquals(part, handle) && !ReferenceEquals(part, presenter))
                {
                    part.IsVisible = false;
                }
            }
            Grid.SetColumn(handle, 2);
            handle.Width = 18;
            handle.Height = 24;
            handle.Margin = new Thickness(0, 0, 2, 0);
            handle.GotFocus += OnHandleFocus;
            handle.LostFocus += OnHandleFocus;
            Show();
        };
    }

    private void OnAddItemClick(object? sender, RoutedEventArgs e) => LauncherRequest.Raise(AddItemButton);

    private void OnItemsReordered(object? sender, ReorderableListReorderedEventArgs e) =>
        _model?.CommitMove(e.OldIndex, e.NewIndex);
}
