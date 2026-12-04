using CastorApplication.Docking;
using CastorApplication.Services.Settings;
using Dock.Model.Controls;
using Dock.Model.Core;

namespace Castor.Studio.Tests;

// The panels of custom sources: one per source, created and dropped while the app runs.
public sealed partial class StudioDockFloatingTests
{
    [Fact]
    public void The_preview_keeps_all_its_room_until_a_custom_source_needs_a_panel()
    {
        var (factory, root) = CreateCustomSourceLayout();

        Assert.Null(factory.FindDockable(root, dockable => dockable.Id == StudioDockIds.CustomSourcesDock));
        Assert.Equal([StudioDockIds.PreviewDock, null, StudioDockIds.BottomBar], ChildIds(factory, root, StudioDockIds.StudioColumn));

        var sourceId = Guid.NewGuid();
        var context = new object();
        var panel = factory.AttachCustomSourcePanel(root, sourceId, "Chrono", context);

        Assert.IsType<CustomSourceTool>(panel);
        Assert.Equal(StudioDockIds.CustomSourcePanel(sourceId), panel.Id);
        Assert.Same(context, panel.Context);
        Assert.Equal("Chrono", panel.Title);
        Assert.True(panel.CanClose);
        Assert.True(panel.CanFloat);
        Assert.Equal(StudioDockIds.CustomSourcesDock, Assert.IsAssignableFrom<IToolDock>(panel.Owner).Id);
        // Beside the preview, which keeps most of the room.
        Assert.Equal([StudioDockIds.PreviewRow, null, StudioDockIds.BottomBar], ChildIds(factory, root, StudioDockIds.StudioColumn));
        Assert.Equal([StudioDockIds.PreviewDock, null, StudioDockIds.CustomSourcesDock], ChildIds(factory, root, StudioDockIds.PreviewRow));
        Assert.True(Proportion(factory, root, StudioDockIds.PreviewDock) > Proportion(factory, root, StudioDockIds.CustomSourcesDock));
    }

    [Fact]
    public void Panels_of_several_sources_share_one_dock_and_follow_their_renames()
    {
        var (factory, root) = CreateCustomSourceLayout();
        var sourceId = Guid.NewGuid();
        var first = factory.AttachCustomSourcePanel(root, sourceId, "Chrono", new object());

        var second = factory.AttachCustomSourcePanel(root, Guid.NewGuid(), "Score", new object());
        Assert.Same(first.Owner, second.Owner);

        // Attaching a source that already has a panel only updates it.
        var context = new object();
        Assert.Same(first, factory.AttachCustomSourcePanel(root, sourceId, "Chrono final", context));
        Assert.Equal("Chrono final", first.Title);
        Assert.Same(context, first.Context);
        Assert.Equal(2, ((IDock)first.Owner!).VisibleDockables!.Count);
    }

    [Fact]
    public void Closing_a_panel_hides_it_and_showing_it_brings_it_back()
    {
        var (factory, root) = CreateCustomSourceLayout();
        var sourceId = Guid.NewGuid();
        var panel = factory.AttachCustomSourcePanel(root, sourceId, "Chrono", new object());

        factory.CloseDockable(panel);

        Assert.Contains(panel, root.HiddenDockables!);
        Assert.Null(factory.FindDockable(root, dockable => dockable.Id == panel.Id));
        // The empty dock goes, and the preview gets its room back.
        Assert.Equal([StudioDockIds.PreviewDock, null, StudioDockIds.BottomBar], ChildIds(factory, root, StudioDockIds.StudioColumn));
        // Still found, so the next launch does not create it again.
        Assert.Same(panel, factory.FindCustomSourcePanel(root, sourceId));
        Assert.Same(panel, factory.AttachCustomSourcePanel(root, sourceId, "Chrono", new object()));
        Assert.Contains(panel, root.HiddenDockables!);

        factory.ShowCustomSourcePanel(root, sourceId);

        Assert.DoesNotContain(panel, root.HiddenDockables!);
        Assert.Equal(StudioDockIds.CustomSourcesDock, ((IDock)panel.Owner!).Id);
        Assert.Equal([StudioDockIds.PreviewDock, null, StudioDockIds.CustomSourcesDock], ChildIds(factory, root, StudioDockIds.PreviewRow));
    }

    [Fact]
    public void The_four_studio_panels_cannot_be_closed()
    {
        var (factory, root) = CreateCustomSourceLayout();

        foreach (var id in new[] { StudioDockIds.Preview, StudioDockIds.SceneSelector, StudioDockIds.Status, StudioDockIds.StreamControls })
        {
            Assert.False(factory.FindDockable(root, dockable => dockable.Id == id)!.CanClose, $"{id} can be closed.");
        }
    }

    [Fact]
    public void Removing_a_source_drops_its_panel_wherever_it_is()
    {
        var (factory, root) = CreateCustomSourceLayout();
        var docked = Guid.NewGuid();
        var hidden = Guid.NewGuid();
        factory.AttachCustomSourcePanel(root, docked, "Chrono", new object());
        var hiddenPanel = factory.AttachCustomSourcePanel(root, hidden, "Score", new object());
        factory.CloseDockable(hiddenPanel);

        factory.RemoveCustomSourcePanel(root, hidden);
        factory.RemoveCustomSourcePanel(root, docked);

        Assert.Empty(root.HiddenDockables!);
        Assert.Null(hiddenPanel.Context);
        Assert.Null(factory.FindCustomSourcePanel(root, docked));
        Assert.Equal([StudioDockIds.PreviewDock, null, StudioDockIds.BottomBar], ChildIds(factory, root, StudioDockIds.StudioColumn));
    }

    [Fact]
    public void Removing_a_source_whose_panel_is_detached_closes_its_window()
    {
        var (factory, root) = CreateCustomSourceLayout();
        var sourceId = Guid.NewGuid();
        var panel = factory.AttachCustomSourcePanel(root, sourceId, "Chrono", new object());
        factory.FloatDockable(panel);
        Assert.Single(root.Windows!);
        Assert.Same(panel, factory.FindCustomSourcePanel(root, sourceId));

        factory.RemoveCustomSourcePanel(root, sourceId);

        Assert.Empty(root.Windows!);
        Assert.Null(factory.FindCustomSourcePanel(root, sourceId));
        Assert.Null(factory.FindDockable(root, dockable => dockable.Id == StudioDockIds.CustomSourcesDock));
    }

    [Fact]
    public void Closing_a_detached_panel_closes_its_window_and_keeps_it_hidden()
    {
        var (factory, root) = CreateCustomSourceLayout();
        var sourceId = Guid.NewGuid();
        var panel = factory.AttachCustomSourcePanel(root, sourceId, "Chrono", new object());
        factory.FloatDockable(panel);

        factory.CloseDockable(panel);

        Assert.Empty(root.Windows!);
        Assert.Contains(panel, root.HiddenDockables!);

        factory.ShowCustomSourcePanel(root, sourceId);
        Assert.Equal(StudioDockIds.CustomSourcesDock, ((IDock)panel.Owner!).Id);
    }

    [Fact]
    public void Panels_of_deleted_sources_are_dropped_from_a_saved_layout()
    {
        var (factory, root) = CreateCustomSourceLayout();
        var kept = Guid.NewGuid();
        var deleted = Guid.NewGuid();
        var deletedHidden = Guid.NewGuid();
        factory.AttachCustomSourcePanel(root, kept, "Chrono", new object());
        factory.AttachCustomSourcePanel(root, deleted, "Score", new object());
        factory.CloseDockable(factory.AttachCustomSourcePanel(root, deletedHidden, "Pause", new object()));

        factory.RemoveCustomSourcePanelsExcept(root, new HashSet<Guid> { kept });

        Assert.NotNull(factory.FindCustomSourcePanel(root, kept));
        Assert.Null(factory.FindCustomSourcePanel(root, deleted));
        Assert.Null(factory.FindCustomSourcePanel(root, deletedHidden));
    }

    [Fact]
    public void A_panel_held_in_a_window_from_the_last_launch_is_found_and_dropped_with_it()
    {
        var (factory, root) = CreateCustomSourceLayout();
        var sourceId = Guid.NewGuid();
        var panel = factory.AttachCustomSourcePanel(root, sourceId, "Chrono", new object());
        factory.FloatDockable(panel);
        // What the Studio page does at startup: windows wait for the main one to be on screen.
        var pending = new List<IDockWindow>(root.Windows!);
        root.Windows!.Clear();

        Assert.Same(panel, factory.FindCustomSourcePanel(root, sourceId, pending));
        var context = new object();
        Assert.Same(panel, factory.AttachCustomSourcePanel(root, sourceId, "Chrono", context, pending));
        Assert.Null(factory.FindDockable(root, dockable => dockable.Id == StudioDockIds.CustomSourcesDock));

        factory.RemoveCustomSourcePanelsExcept(root, new HashSet<Guid>(), pending);

        Assert.Empty(pending);
        Assert.Null(panel.Context);
    }

    [Fact]
    public void Custom_source_panels_survive_a_saved_layout()
    {
        var layoutFile = Path.Combine(Path.GetTempPath(), $"castor-dock-layout-{Guid.NewGuid():N}.json");
        var service = new DockLayoutService(layoutFile);

        try
        {
            var (factory, root) = CreateCustomSourceLayout();
            var shown = Guid.NewGuid();
            var hidden = Guid.NewGuid();
            factory.AttachCustomSourcePanel(root, shown, "Chrono", new object());
            factory.CloseDockable(factory.AttachCustomSourcePanel(root, hidden, "Score", new object()));
            service.Save(root);

            var reloaded = Assert.IsAssignableFrom<IRootDock>(service.Load());
            var reader = new StudioDockFactory(null, () => new FakeHostWindow());
            reader.ApplyPanelDefaults(reloaded);
            reader.InitLayout(reloaded);
            reader.CollapseEmptyCustomSourcesDock(reloaded);

            var shownPanel = Assert.IsType<CustomSourceTool>(reader.FindCustomSourcePanel(reloaded, shown));
            Assert.Equal(StudioDockIds.CustomSourcesDock, ((IDock)shownPanel.Owner!).Id);
            var hiddenPanel = Assert.IsType<CustomSourceTool>(reader.FindCustomSourcePanel(reloaded, hidden));
            Assert.Contains(hiddenPanel, reloaded.HiddenDockables!);

            // Its source comes back with the scenes and finds the panel where it was left.
            var context = new object();
            Assert.Same(shownPanel, reader.AttachCustomSourcePanel(reloaded, shown, "Chrono", context));
            Assert.Same(context, shownPanel.Context);
            Assert.True(shownPanel.CanClose);
        }
        finally
        {
            File.Delete(layoutFile);
        }
    }

    // The layout as the Studio page starts it: with no custom source, no dock for them.
    private static (StudioDockFactory Factory, IRootDock Root) CreateCustomSourceLayout()
    {
        var (factory, root) = CreateStudioLayout();
        factory.CollapseEmptyCustomSourcesDock(root);
        return (factory, root);
    }
}
