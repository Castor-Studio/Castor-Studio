using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using Dock.Model.Controls;
using Dock.Model.Core;

namespace CastorApplication.Docking;

// Sending a detached panel back where it belongs. "Where it belongs" is read from a pristine
// copy of the default layout, so CreateLayout stays the single description of the workspace.
public sealed partial class StudioDockFactory
{
    private readonly record struct HomeSlot(string ParentId, int Order);

    private IRootDock? _template;
    private Dictionary<string, HomeSlot>? _homes;

    private IRootDock Template => _template ??= CreateLayout();

    private Dictionary<string, HomeSlot> Homes => _homes ??= BuildHomes(Template);

    // The panels the workspace is made of, in the order the default layout lays them out.
    public IReadOnlyList<StudioPanel> Panels()
    {
        var panels = new List<StudioPanel>();
        Collect(Template);
        return panels;

        void Collect(IDock dock)
        {
            foreach (var child in Snapshot(dock))
            {
                if (child is IDock childDock)
                {
                    Collect(childDock);
                }
                else if (child is ITool or IDocument && child.Id is { Length: > 0 } id)
                {
                    panels.Add(new StudioPanel(id, child.Title));
                }
            }
        }
    }

    // Brings a panel back on screen: the one already there gets the focus, a missing one is built
    // anew from the default layout and docked where it belongs.
    public void ShowPanel(IRootDock main, string id)
    {
        // FindDockable also looks inside detached windows, where the panel may well be.
        if (FindDockable(main, dockable => dockable.Id == id) is { } present)
        {
            SetActiveDockable(present);
            ActivateWindow(present);
            return;
        }

        if (FindDocked(CreateLayout(), dockable => dockable.Id == id) is not { } panel)
        {
            return;
        }

        ReturnHome(panel, main);
        SetActiveDockable(panel);
    }

    // A saved layout carries what each panel could do when it was written, so one saved before
    // panels could be detached keeps them stuck, and one saved before the docks were named makes
    // a detached window show "IToolDock". The file describes an arrangement; what a panel is and
    // what it is allowed to do belongs to CreateLayout, so those are put back on load.
    public void ApplyPanelDefaults(IRootDock layout)
    {
        ApplyDefaults(layout);

        foreach (var window in layout.Windows ?? [])
        {
            if (window.Layout is { } floating)
            {
                ApplyDefaults(floating);
            }
        }

        void ApplyDefaults(IDockable dockable)
        {
            if (dockable.Id is { Length: > 0 } id && FindDocked(Template, d => d.Id == id) is { } template)
            {
                dockable.Title = template.Title;
                dockable.CanFloat = template.CanFloat;
                dockable.CanClose = template.CanClose;
            }

            if (dockable is IDock dock)
            {
                foreach (var child in Snapshot(dock))
                {
                    ApplyDefaults(child);
                }
            }
        }
    }

    // Bound by the panel menus (Styles/DockMenus.axaml). Takes the panel, or the dock holding it.
    public ICommand ReturnHomeCommand => _returnHomeCommand ??= new RelayCommand<IDockable?>(ReturnHome, CanReturnHome);

    private ICommand? _returnHomeCommand;

    // Docks a detached panel back where it belongs, closing the window it was living in.
    public void ReturnHome(IDockable? dockable)
    {
        if (DetachedWindowOf(dockable) is not { } window)
        {
            return;
        }

        ReturnFloatingDockablesHome(window);

        // The window is empty now: drop it from the layout, which closes it.
        RemoveWindow(window);
    }

    private bool CanReturnHome(IDockable? dockable) => DetachedWindowOf(dockable) is not null;

    private IDockWindow? DetachedWindowOf(IDockable? dockable)
    {
        if (dockable is null || FindRoot(dockable) is not { Window: { } window } root)
        {
            return null;
        }

        // The main layout has a window of its own, owned by itself. A detached panel sits in a
        // root whose window is owned by the main layout instead.
        return ReferenceEquals(window.Owner, root) ? null : window;
    }

    // Moves everything a floating window holds back into the main layout, so dismissing the
    // window docks its panels instead of dropping them.
    public void ReturnFloatingDockablesHome(IDockWindow window)
    {
        if (window.Layout is not { } floating || window.Owner is not IRootDock main)
        {
            return;
        }

        foreach (var dockable in Snapshot(floating))
        {
            ReturnHome(dockable, main);
        }
    }

    private void ReturnHome(IDockable dockable, IRootDock main)
    {
        if (dockable is IProportionalDockSplitter)
        {
            return;
        }

        if (TryGetHome(dockable.Id, out var slot))
        {
            if (EnsureHome(slot.ParentId, main) is not { } container)
            {
                return;
            }

            // collapse:false - collapsing the emptied floating root would close the very window
            // whose Closing handler this runs inside. A panel that was hidden has no owner left.
            if (dockable.Owner is not null) RemoveDockable(dockable, collapse: false);
            Insert(container, dockable, slot.Order);
            return;
        }

        // Anything else is a container the user built by dropping panels together: unwrap it
        // and send each panel home on its own.
        if (dockable is IDock dock)
        {
            foreach (var child in Snapshot(dock))
            {
                ReturnHome(child, main);
            }
        }
    }

    // Returns the dock a panel belongs in, rebuilding it when detaching its last panel left it
    // collapsed - and, recursively, whatever used to hold that dock.
    private IDock? EnsureHome(string parentId, IRootDock main)
    {
        if (parentId == StudioDockIds.Root)
        {
            return main;
        }

        if (FindDocked(main, dockable => dockable.Id == parentId) is IDock existing)
        {
            return existing;
        }

        if (FindDocked(Template, dockable => dockable.Id == parentId) is not IDock template
            || !Homes.TryGetValue(parentId, out var slot)
            || EnsureHome(slot.ParentId, main) is not { } owner
            || CreateEmptyLike(template) is not { } container)
        {
            return null;
        }

        Insert(owner, container, slot.Order);
        ReclaimStrays(container, main);
        return container;
    }

    // Emptying a row makes Dock hoist the single panel left in it up into the row's own parent.
    // Once the row is back, take those panels back with it so the layout reads as it did.
    private void ReclaimStrays(IDock container, IRootDock main)
    {
        if (container.Id is not { Length: > 0 } containerId)
        {
            return;
        }

        var strays = FindAllDocked(main, dockable =>
            dockable.Id is { Length: > 0 } id
            && Homes.TryGetValue(id, out var slot)
            && slot.ParentId == containerId
            && !ReferenceEquals(dockable.Owner, container));

        foreach (var stray in strays)
        {
            RemoveDockable(stray, collapse: false);
            Insert(container, stray, OrderOf(stray));
        }
    }

    private void Insert(IDock container, IDockable dockable, int order)
    {
        container.VisibleDockables ??= CreateList<IDockable>();
        var items = container.VisibleDockables;

        var index = items.Count;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] is not IProportionalDockSplitter && OrderOf(items[i]) > order)
            {
                index = i;
                break;
            }
        }

        // Children of a proportional dock are separated by a splitter, or they cannot be resized.
        var needsSplitter = container is IProportionalDock && items.Count > 0;
        if (needsSplitter && index == items.Count)
        {
            InsertSplitter(container, index);
            index++;
        }

        InsertVisibleDockable(container, index, dockable);
        OnDockableAdded(dockable);
        InitDockable(dockable, container);

        if (needsSplitter && index + 1 < items.Count)
        {
            InsertSplitter(container, index + 1);
        }

        RestoreProportions(container);

        container.ActiveDockable ??= dockable;

        if (container is IRootDock root)
        {
            root.DefaultDockable ??= dockable;
        }
    }

    // A row that collapses hands its proportion down to the panel that survived it, so sizes
    // drift a little every time a panel leaves and comes back. Put back what the default
    // layout says, for the panel that just arrived and for the ones that stayed.
    private void RestoreProportions(IDock container)
    {
        foreach (var child in Snapshot(container))
        {
            if (child is IProportionalDockSplitter || child.Id is not { Length: > 0 } id)
            {
                continue;
            }

            if (FindDocked(Template, dockable => dockable.Id == id) is { } template)
            {
                child.Proportion = template.Proportion;
            }
        }
    }

    private void InsertSplitter(IDock container, int index)
    {
        var splitter = CreateProportionalDockSplitter();
        InsertVisibleDockable(container, index, splitter);
        InitDockable(splitter, container);
    }

    private IDock? CreateEmptyLike(IDock template)
    {
        IDock created;
        switch (template)
        {
            case IProportionalDock proportional:
                var proportionalDock = CreateProportionalDock();
                proportionalDock.Orientation = proportional.Orientation;
                created = proportionalDock;
                break;
            case IDocumentDock document:
                var documentDock = CreateDocumentDock();
                documentDock.CanCreateDocument = document.CanCreateDocument;
                created = documentDock;
                break;
            case IToolDock tool:
                var toolDock = CreateToolDock();
                toolDock.Alignment = tool.Alignment;
                created = toolDock;
                break;
            default:
                return null;
        }

        created.Id = template.Id;
        created.Title = template.Title;
        created.Proportion = template.Proportion;
        created.CanClose = template.CanClose;
        created.CanFloat = template.CanFloat;
        created.VisibleDockables = CreateList<IDockable>();
        return created;
    }

    private int OrderOf(IDockable dockable)
        => TryGetHome(dockable.Id, out var slot) ? slot.Order : int.MaxValue;

    // Every panel of the default layout has its place in it. A custom source's panel is not part
    // of it, but they all share one: the custom sources dock, after the ones already there.
    private bool TryGetHome(string? id, out HomeSlot slot)
    {
        if (id is { Length: > 0 } && Homes.TryGetValue(id, out slot))
        {
            return true;
        }

        slot = new HomeSlot(StudioDockIds.CustomSourcesDock, int.MaxValue - 1);
        return StudioDockIds.IsCustomSourcePanel(id);
    }

    private static Dictionary<string, HomeSlot> BuildHomes(IRootDock template)
    {
        var homes = new Dictionary<string, HomeSlot>();
        Walk(template);
        return homes;

        void Walk(IDock parent)
        {
            if (parent.VisibleDockables is not { } children || parent.Id is not { Length: > 0 } parentId)
            {
                return;
            }

            var order = 0;
            foreach (var child in children)
            {
                if (child is IProportionalDockSplitter)
                {
                    continue;
                }

                if (child.Id is { Length: > 0 } id)
                {
                    homes[id] = new HomeSlot(parentId, order);
                }

                order++;

                if (child is IDock childDock)
                {
                    Walk(childDock);
                }
            }
        }
    }

    // FindDockable also reaches into floating windows; homing only ever means the docked tree.
    private static IDockable? FindDocked(IDock scope, Func<IDockable, bool> predicate)
    {
        if (predicate(scope))
        {
            return scope;
        }

        foreach (var child in Snapshot(scope))
        {
            if (predicate(child))
            {
                return child;
            }

            if (child is IDock childDock && FindDocked(childDock, predicate) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static List<IDockable> FindAllDocked(IDock scope, Func<IDockable, bool> predicate)
    {
        var found = new List<IDockable>();
        Walk(scope);
        return found;

        void Walk(IDock dock)
        {
            foreach (var child in Snapshot(dock))
            {
                if (predicate(child))
                {
                    found.Add(child);
                }

                if (child is IDock childDock)
                {
                    Walk(childDock);
                }
            }
        }
    }

    private static List<IDockable> Snapshot(IDock dock)
        => dock.VisibleDockables is { } dockables ? new List<IDockable>(dockables) : new List<IDockable>();
}
