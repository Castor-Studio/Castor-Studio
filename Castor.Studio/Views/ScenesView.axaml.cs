using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using CastorApplication.Controls;
using CastorApplication.ViewModels.Scenes;

namespace CastorApplication.Views;

public partial class ScenesView : UserControl
{
    // The source being dragged. The drag clipboard only carries text, and the drop needs the
    // ViewModel itself, not an id to resolve again.
    private SourceItemViewModel? _draggedSource;

    public ScenesView()
    {
        InitializeComponent();
        // A source's menu on the picture also carries the list actions: a source has one menu,
        // wherever it is clicked.
        ScenePreview.SourceActions = SourceListActions;
    }

    // Right-click on a row: the source is selected on the preview and its menu opens, the same
    // as on the picture, composition commands included when the engine composes it.
    private void OnSourceContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (sender is not Control { DataContext: SourceItemViewModel source } row) return;
        if (DataContext is not ScenesViewModel viewModel || source.IsRenaming) return;

        var composition = viewModel.Composition;
        composition.Select(source.Id);
        SourceMenu.Create(composition, source, SourceListActions(source.Id, row)).Open(row);
        e.Handled = true;
    }

    // From the preview, a flyout opened by the menu hangs off the preview itself.
    private IEnumerable<Control> SourceListActions(Guid sourceId) => SourceListActions(sourceId, ScenePreview);

    // What can be done from the list: rename, a text's content, a color's look, a file's loop,
    // an image's file, remove. Remove comes last and in red, like "Supprimer" in a scene's menu.
    private IEnumerable<Control> SourceListActions(Guid sourceId, Control anchor)
    {
        if (DataContext is not ScenesViewModel viewModel) yield break;
        if (viewModel.SelectedScene?.Sources.FirstOrDefault(item => item.Id == sourceId) is not { } source) yield break;

        yield return SourceMenu.Item("Renommer", CompositionIcons.Rename,
            () => viewModel.BeginRenameSourceCommand.Execute(source));
        if (source.HasTextStyle)
        {
            yield return SourceMenu.Item(source.TextEditLabel + "…", SourceIcons.Text,
                () => OpenTextEditor(source, anchor));
        }
        if (source.IsCustomSource)
        {
            // What it shows is set from its panel, on the Studio page.
            yield return SourceMenu.Item("Afficher le panneau", SourceIcons.Sparkles,
                () => viewModel.ShowCustomSourcePanelCommand.Execute(source));
        }
        if (source.IsColorSource)
        {
            yield return SourceMenu.Item("Modifier la couleur…", SourceIcons.Palette,
                () => OpenColorEditor(source, anchor));
        }
        if (source.IsLoopable)
        {
            yield return SourceMenu.Item("Lire en boucle", CompositionIcons.Loop,
                () => viewModel.ToggleMediaLoopCommand.Execute(source), isChecked: source.Loop);
        }
        if (source.IsImageSource)
        {
            yield return SourceMenu.Item("Remplacer l'image…", SourceIcons.Photo,
                () => viewModel.ReplaceImageFileCommand.Execute(source));
            yield return SourceMenu.Item("Décharger quand masquée", CompositionIcons.Restore,
                () => viewModel.ToggleImageUnloadCommand.Execute(source), isChecked: source.UnloadWhenHidden);
        }

        yield return new Separator();
        yield return SourceMenu.Item("Retirer de la scène", CompositionIcons.Remove,
            () => viewModel.RemoveSourceCommand.Execute(source), isDanger: true);
    }

    private void OnEditTextSourceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SourceItemViewModel source } button) OpenTextEditor(source, button);
    }

    // Content and style are edited in a flyout beside what asked for it; every change goes to
    // the engine as it is made, so closing the flyout is all there is to "confirm".
    private void OpenTextEditor(SourceItemViewModel source, Control anchor)
    {
        if (DataContext is not ScenesViewModel viewModel) return;

        viewModel.BeginEditTextSourceCommand.Execute(source);
        if (viewModel.TextSourceEditor is not { } editor || editor.Source != source) return;

        var flyout = new Flyout
        {
            Placement = PlacementMode.LeftEdgeAlignedTop,
            Content = new TextSourceEditorView { DataContext = editor }
        };
        flyout.Closed += (_, _) =>
        {
            if (viewModel.TextSourceEditor == editor) viewModel.EndEditTextSourceCommand.Execute(null);
        };
        flyout.ShowAt(anchor);
    }

    private void OnEditColorSourceClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: SourceItemViewModel source } button) OpenColorEditor(source, button);
    }

    // Color, opacity and size are edited in a flyout beside what asked for it; every change goes
    // to the engine as it is made, so closing the flyout is all there is to "confirm".
    private void OpenColorEditor(SourceItemViewModel source, Control anchor)
    {
        if (DataContext is not ScenesViewModel viewModel) return;

        viewModel.BeginEditColorSourceCommand.Execute(source);
        if (viewModel.ColorSourceEditor is not { } editor || editor.Source != source) return;

        var flyout = new Flyout
        {
            Placement = PlacementMode.LeftEdgeAlignedTop,
            Content = new ColorSourceEditorView { DataContext = editor }
        };
        flyout.Closed += (_, _) =>
        {
            if (viewModel.ColorSourceEditor == editor) viewModel.EndEditColorSourceCommand.Execute(null);
        };
        flyout.ShowAt(anchor);
    }

    private void OnSourceNameDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control { DataContext: SourceItemViewModel source }) return;
        if (DataContext is not ScenesViewModel viewModel) return;

        viewModel.BeginRenameSourceCommand.Execute(source);
        e.Handled = true;
    }

    // The field appears when the rename starts: take the focus and select the name so typing
    // replaces it. Posted, because the box can only be focused once it is laid out.
    private void OnSourceRenameBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty || e.NewValue is not true || sender is not TextBox box) return;

        Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            box.SelectAll();
        }, DispatcherPriority.Loaded);
    }

    private void OnSourceRenameBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is not TextBox { IsVisible: true, DataContext: SourceItemViewModel { IsRenaming: true } }) return;
        if (DataContext is ScenesViewModel viewModel)
            viewModel.ConfirmRenameSourceCommand.Execute(null);
    }

    // Only the handle starts a drag: the rest of the row keeps its buttons clickable (loop,
    // remove).
    private async void OnSourceHandlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control { DataContext: SourceItemViewModel source }) return;
        if (!e.GetCurrentPoint(null).Properties.IsLeftButtonPressed) return;

        _draggedSource = source;

        var payload = new DataTransfer();
        payload.Add(DataTransferItem.CreateText(source.Id.ToString()));

        try
        {
            await DragDrop.DoDragDropAsync(e, payload, DragDropEffects.Move);
        }
        finally
        {
            _draggedSource = null;
        }
    }

    private void OnSourceDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = _draggedSource != null ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnSourceDrop(object? sender, DragEventArgs e)
    {
        if (_draggedSource == null) return;
        if (sender is not Control { DataContext: SourceItemViewModel target }) return;
        if (DataContext is not ScenesViewModel viewModel) return;

        viewModel.MoveSourceHere(_draggedSource, target);
        e.Handled = true;
    }
}
