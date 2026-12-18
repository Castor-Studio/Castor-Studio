using Dock.Model.Controls;
using Dock.Model.Core;

namespace CastorApplication.Docking;

// The panels of custom sources: one per source, created and removed while the app runs, unlike
// the four the Studio page is made of. Closing one hides it rather than dropping it: the saved
// layout keeps it among the root's hidden dockables, so a source whose panel was closed does not
// get it back at the next launch. Deleting the source is what drops it for good.
public sealed partial class StudioDockFactory
{
    private const double CustomSourcePanelMinWidth = 220;
    private const double CustomSourcePanelMinHeight = 120;

    /// <summary>
    /// The panel of this source, wherever it is: docked, detached, hidden, or in a detached window
    /// still held back from the last launch (<paramref name="pendingWindows"/>).
    /// </summary>
    public IDockable? FindCustomSourcePanel(IRootDock main, Guid sourceId, IEnumerable<IDockWindow>? pendingWindows = null)
    {
        var id = StudioDockIds.CustomSourcePanel(sourceId);
        if (FindDockable(main, dockable => dockable.Id == id) is { } placed) return placed;
        if (main.HiddenDockables?.FirstOrDefault(dockable => dockable.Id == id) is { } hidden) return hidden;

        foreach (var window in pendingWindows ?? [])
        {
            if (window.Layout is { } floating && FindDockable(floating, dockable => dockable.Id == id) is { } held) return held;
        }

        return null;
    }

    /// <summary>
    /// Gives a source's panel what it shows and is called. Creates it, in the custom sources dock,
    /// when the layout has none: a source that was just added. A panel the layout already holds,
    /// hidden or not, stays where it is.
    /// </summary>
    public IDockable AttachCustomSourcePanel(
        IRootDock main, Guid sourceId, string title, object context, IEnumerable<IDockWindow>? pendingWindows = null)
    {
        if (FindCustomSourcePanel(main, sourceId, pendingWindows) is { } existing)
        {
            existing.Context = context;
            ApplyCustomSourcePanelDefaults(existing, title);
            return existing;
        }

        var panel = new CustomSourceTool { Id = StudioDockIds.CustomSourcePanel(sourceId), Context = context };
        ApplyCustomSourcePanelDefaults(panel, title);
        ReturnHome(panel, main);
        SetActiveDockable(panel);
        return panel;
    }

    /// <summary>Brings a source's panel on screen: back from hidden, or focused where it is.</summary>
    public void ShowCustomSourcePanel(IRootDock main, Guid sourceId)
    {
        if (FindCustomSourcePanel(main, sourceId) is not { } panel) return;

        if (main.HiddenDockables?.Remove(panel) == true)
        {
            ReturnHome(panel, main);
        }

        SetActiveDockable(panel);
        ActivateWindow(panel);
    }

    /// <summary>Takes a source's panel off screen, keeping it in the layout as hidden.</summary>
    public void HideCustomSourcePanel(IRootDock main, IDockable panel)
    {
        if (main.HiddenDockables?.Contains(panel) == true) return;

        TakeOut(main, panel);
        main.HiddenDockables ??= CreateList<IDockable>();
        main.HiddenDockables.Add(panel);
    }

    /// <summary>Drops a source's panel for good: its source is gone.</summary>
    public void RemoveCustomSourcePanel(IRootDock main, Guid sourceId, ICollection<IDockWindow>? pendingWindows = null)
    {
        if (FindCustomSourcePanel(main, sourceId, pendingWindows) is not { } panel) return;

        if (main.HiddenDockables?.Remove(panel) == true)
        {
            panel.Context = null;
            return;
        }

        // A window held back from the last launch is not initialised nor on screen yet: the panel
        // is only taken out of its model, and the window dropped if nothing else is left in it.
        if (pendingWindows?.FirstOrDefault(window => window.Layout is { } floating && DetachFrom(floating, panel)) is { } pending)
        {
            if (pending.Layout is { } layout && !HoldsPanels(layout)) pendingWindows.Remove(pending);
            panel.Context = null;
            return;
        }

        TakeOut(main, panel);
        panel.Context = null;
    }

    /// <summary>Drops the panels of every custom source not listed: a layout saved with sources since deleted.</summary>
    public void RemoveCustomSourcePanelsExcept(IRootDock main, ISet<Guid> sourceIds, ICollection<IDockWindow>? pendingWindows = null)
    {
        var all = FindAllDockables(main)
            .Concat((main.Windows ?? []).SelectMany(window => window.Layout is { } floating ? FindAllDockables(floating) : []))
            .Concat(main.HiddenDockables ?? [])
            .Concat((pendingWindows ?? []).SelectMany(window => window.Layout is { } floating ? FindAllDockables(floating) : []));

        foreach (var id in all.Select(dockable => dockable.Id).ToList())
        {
            if (StudioDockIds.TryGetCustomSource(id, out var sourceId) && !sourceIds.Contains(sourceId))
            {
                RemoveCustomSourcePanel(main, sourceId, pendingWindows);
            }
        }
    }

    /// <summary>
    /// With no panel left in it, the custom sources dock would show as an empty space beside the
    /// preview: it is taken out, and the preview gets the room back.
    /// </summary>
    public void CollapseEmptyCustomSourcesDock(IRootDock main)
    {
        if (FindDocked(main, dockable => dockable.Id == StudioDockIds.CustomSourcesDock) is not IDock dock
            || dock.VisibleDockables is { Count: > 0 })
        {
            return;
        }

        var row = dock.Owner as IDock;
        RemoveDockable(dock, collapse: false);
        if (row is not null) Unwrap(row);
    }

    // A close button or menu on a custom source's panel hides it; the four Studio panels cannot be
    // closed at all.
    public override void CloseDockable(IDockable? dockable)
    {
        if (dockable is CustomSourceTool panel && MainRootOf(panel) is { } main)
        {
            HideCustomSourcePanel(main, panel);
            return;
        }

        base.CloseDockable(dockable);
    }

    // The title follows the source's renames, and so does the bar of a window it is alone in.
    public static void ApplyCustomSourcePanelDefaults(IDockable panel, string title)
    {
        panel.Title = title;
        panel.CanClose = true;
        panel.CanFloat = true;
        panel.MinWidth = CustomSourcePanelMinWidth;
        panel.MinHeight = CustomSourcePanelMinHeight;

        if (panel.Owner is IDock { Id: not StudioDockIds.CustomSourcesDock, VisibleDockables.Count: 1 } holder)
        {
            holder.Title = title;
        }
    }

    // Takes a panel out of wherever it is shown, closing what is left empty behind it: a detached
    // window, or the custom sources dock beside the preview.
    private void TakeOut(IRootDock main, IDockable panel)
    {
        var window = DetachedWindowOf(panel);
        var owner = panel.Owner as IDock;

        RemoveDockable(panel, collapse: false);
        panel.Owner = null;

        if (window is { Layout: { } floating } && !HoldsPanels(floating))
        {
            // RemoveWindow tears the window down from here: it is not taken for the user closing
            // it, which would try to dock back what it held (OnWindowClosing).
            RemoveWindow(window);
            return;
        }

        if (owner is not null && owner.Id != StudioDockIds.CustomSourcesDock && owner.VisibleDockables is { Count: 0 })
        {
            // A dock the user built by dropping the panel somewhere else: it goes with it.
            var parent = owner.Owner as IDock;
            RemoveDockable(owner, collapse: false);
            if (parent is not null) Unwrap(parent);
        }

        CollapseEmptyCustomSourcesDock(main);
    }

    // A proportional dock left with a single child hands it its place and size, and a splitter
    // with nothing on one side goes: what Dock does when a row empties, done here for a dock we
    // took out ourselves.
    private void Unwrap(IDock dock)
    {
        if (dock is not IProportionalDock || dock.VisibleDockables is not { } children) return;

        RemoveStraySplitters(children);

        if (dock.Owner is not IDock parent || parent.VisibleDockables is not { } siblings) return;
        var index = siblings.IndexOf(dock);
        if (index < 0) return;

        var remaining = children.Where(child => child is not IProportionalDockSplitter).ToList();
        if (remaining.Count == 0)
        {
            siblings.RemoveAt(index);
            RemoveStraySplitters(siblings);
        }
        else if (remaining.Count == 1)
        {
            var only = remaining[0];
            children.Remove(only);
            only.Proportion = dock.Proportion;
            siblings[index] = only;
            InitDockable(only, parent);
        }
        else
        {
            return;
        }

        if (ReferenceEquals(parent.ActiveDockable, dock)) parent.ActiveDockable = remaining.FirstOrDefault();
        if (ReferenceEquals(parent.DefaultDockable, dock)) parent.DefaultDockable = remaining.FirstOrDefault();
        if (ReferenceEquals(parent.FocusedDockable, dock)) parent.FocusedDockable = remaining.FirstOrDefault();
    }

    private static void RemoveStraySplitters(IList<IDockable> children)
    {
        for (var index = children.Count - 1; index >= 0; index--)
        {
            var isSplitter = children[index] is IProportionalDockSplitter;
            var stray = isSplitter && (index == 0 || index == children.Count - 1 || children[index - 1] is IProportionalDockSplitter);
            if (stray) children.RemoveAt(index);
        }
    }

    // Removes a dockable from the dock holding it, anywhere under scope, by reading the model
    // rather than Owner links, which a layout not yet initialised does not have.
    private static bool DetachFrom(IDock scope, IDockable target)
    {
        if (scope.VisibleDockables is not { } children) return false;
        if (children.Remove(target))
        {
            if (ReferenceEquals(scope.ActiveDockable, target)) scope.ActiveDockable = children.FirstOrDefault();
            return true;
        }

        return children.OfType<IDock>().Any(child => DetachFrom(child, target));
    }

    private bool HoldsPanels(IDock scope) =>
        FindDockable(scope, dockable => dockable is ITool or IDocument) is not null;

    private IRootDock? MainRootOf(IDockable dockable)
    {
        if (FindRoot(dockable) is not { } root) return null;
        return root.Window is { Owner: IRootDock owner } && !ReferenceEquals(owner, root) ? owner : root;
    }

    private static List<IDockable> FindAllDockables(IDock scope)
    {
        var found = new List<IDockable>();
        Walk(scope);
        return found;

        void Walk(IDock dock)
        {
            foreach (var child in Snapshot(dock))
            {
                found.Add(child);
                if (child is IDock childDock) Walk(childDock);
            }
        }
    }
}
