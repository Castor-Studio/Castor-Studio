using System.ComponentModel;
using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.Services.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;
using CastorApplication.ViewModels.Studio;

namespace Castor.Studio.Tests;

public sealed class CustomSourceHostTests
{
    [Fact]
    public void A_custom_source_in_a_scene_is_brought_to_life_and_shows_its_text_in_its_own_style()
    {
        var style = TextSourceSettings.Default with { FontFamily = "Consolas", FontSize = 140, Text = "Compteur" };
        var (workspace, scene) = Workspace(CounterDefinition(prefix: "N°", style: style));
        var runtime = new TextRuntime();

        using var host = CreateHost(workspace, runtime);

        var counter = Assert.IsType<CounterSource>(Assert.Single(host.Sources));
        Assert.Same(scene.Sources[0], counter.Source);
        Assert.Same(counter, host.Find(scene.Sources[0].Id));
        var update = Assert.Single(runtime.Updates);
        Assert.Equal((scene.Id, scene.Sources[0].Id), (update.SceneId, update.SourceId));
        Assert.Equal(style with { Text = "N°0" }, update.Settings);
        Assert.Equal("N°0", scene.Sources[0].LiveText);
    }

    [Fact]
    public void The_text_goes_to_the_engine_only_when_it_changes()
    {
        var (workspace, scene) = Workspace(CounterDefinition());
        var runtime = new TextRuntime();
        using var host = CreateHost(workspace, runtime);
        var counter = (CounterSource)host.Sources[0];

        counter.Increment();
        host.Tick();
        host.Tick();

        Assert.Equal(["0", "1"], runtime.Updates.Select(update => update.Settings.Text));
        Assert.Equal("1", scene.Sources[0].LiveText);
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_change_the_text()
    {
        var (workspace, scene) = Workspace(CounterDefinition());
        var runtime = new TextRuntime();
        using var host = CreateHost(workspace, runtime);
        var counter = (CounterSource)host.Sources[0];

        counter.SetPrefix("Score : ");

        var custom = scene.Sources[0].CustomSource!;
        Assert.Equal(CounterSource.Key, custom.Type);
        Assert.Equal("Score : ", custom.Settings!["prefix"]!.GetValue<string>());
        Assert.Equal("Score : 0", runtime.Updates[^1].Settings.Text);
        // The style the source was saved with is untouched: only the text is computed.
        Assert.Equal(TextSourceSettings.Default.Text, scene.Sources[0].TextSettings!.Text);
    }

    [Fact]
    public void Custom_sources_follow_the_scenes_and_their_sources()
    {
        var (workspace, scene) = Workspace();
        using var host = CreateHost(workspace, new TextRuntime());
        Assert.Empty(host.Sources);

        // Only the kinds this build knows are brought to life; any other source is left alone.
        scene.Sources.Add(new SourceItemViewModel(new SourceDefinition { Name = "Titre", Kind = SourceKind.Text }));
        scene.Sources.Add(new SourceItemViewModel(CounterDefinition(type: "kind-from-a-newer-build")));
        Assert.Empty(host.Sources);

        var source = new SourceItemViewModel(CounterDefinition());
        scene.Sources.Add(source);
        var counter = (CounterSource)Assert.Single(host.Sources);

        scene.Sources.Remove(source);
        Assert.Empty(host.Sources);
        Assert.True(counter.IsDisposed);
        Assert.Null(source.LiveText);

        var other = new SceneItemViewModel(new SceneDefinition { Name = "Autre", Sources = [CounterDefinition()] });
        workspace.Scenes.Add(other);
        var second = (CounterSource)Assert.Single(host.Sources);

        workspace.Scenes.Remove(other);
        Assert.Empty(host.Sources);
        Assert.True(second.IsDisposed);

        // A scene that left is no longer followed.
        other.Sources.Add(new SourceItemViewModel(CounterDefinition()));
        Assert.Empty(host.Sources);
    }

    [Fact]
    public void A_dock_follows_the_renames_of_its_source()
    {
        var (workspace, scene) = Workspace(CounterDefinition());
        using var host = CreateHost(workspace, new TextRuntime());
        var counter = host.Sources[0];
        var changed = new List<string?>();
        ((INotifyPropertyChanged)counter).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        scene.Sources[0].Name = "Score bleu";

        Assert.Equal("Score bleu", counter.Name);
        Assert.Contains(nameof(CustomSourceViewModel.Name), changed);
    }

    [Fact]
    public void Ticks_run_only_while_a_source_changes_on_its_own_and_at_the_pace_it_needs()
    {
        var (workspace, scene) = Workspace(CounterDefinition(), CounterDefinition());
        var runtime = new TextRuntime();
        var clock = new ManualTicks();
        using var host = CreateHost(workspace, runtime, clock);
        var first = (CounterSource)host.Sources[0];
        var second = (CounterSource)host.Sources[1];
        Assert.Null(host.TickInterval);
        Assert.Empty(clock.Started);

        first.Run(TimeSpan.FromMilliseconds(200));
        Assert.Equal(TimeSpan.FromMilliseconds(200), host.TickInterval);

        second.Run(TimeSpan.FromMilliseconds(100));
        Assert.Equal(TimeSpan.FromMilliseconds(100), host.TickInterval);
        Assert.Equal(1, clock.Stopped);

        // A tick computes again only the sources that change on their own.
        var sent = runtime.Updates.Count;
        first.Suffix = "s";
        clock.Tick();
        Assert.Equal("0s", runtime.Updates[^1].Settings.Text);
        Assert.Equal(sent + 1, runtime.Updates.Count);

        first.Run(null);
        second.Run(null);
        Assert.Null(host.TickInterval);
        Assert.Equal(2, clock.Stopped);
        Assert.Equal("0", scene.Sources[1].LiveText);
    }

    [Fact]
    public void A_refused_text_is_not_sent_again_on_every_tick()
    {
        var (workspace, _) = Workspace(CounterDefinition());
        var runtime = new TextRuntime { Refuse = true };
        using var host = CreateHost(workspace, runtime);
        var counter = (CounterSource)host.Sources[0];
        counter.Run(TimeSpan.FromSeconds(1));
        Assert.Equal("refusé", counter.Error);

        var sent = runtime.Updates.Count;
        counter.Suffix = "s";
        host.Tick();
        host.Tick();
        Assert.Equal(sent, runtime.Updates.Count);

        // Something asking for it again sends it, and a success clears the error.
        runtime.Refuse = false;
        counter.Increment();
        Assert.Equal("1s", runtime.Updates[^1].Settings.Text);
        Assert.Equal("", counter.Error);
    }

    [Fact]
    public void Nothing_is_sent_while_the_engine_is_unavailable()
    {
        var (workspace, scene) = Workspace(CounterDefinition());
        var runtime = new TextRuntime { IsAvailable = false };

        using var host = CreateHost(workspace, runtime);
        ((CounterSource)host.Sources[0]).Increment();

        Assert.Empty(runtime.Updates);
        Assert.Null(scene.Sources[0].LiveText);
    }

    [Fact]
    public void Live_state_survives_a_restart_and_leaves_with_its_source()
    {
        var path = Path.Combine(Path.GetTempPath(), $"castor-custom-{Guid.NewGuid():N}.json");
        try
        {
            var definition = CounterDefinition();
            var (workspace, _) = Workspace(definition);
            using (var host = CreateHost(workspace, new TextRuntime(), store: new CustomSourceStateStore(path)))
            {
                // Kept as soon as it changes: a crash does not lose it.
                ((CounterSource)host.Sources[0]).Increment();
                ((CounterSource)host.Sources[0]).Increment();
                Assert.True(File.Exists(path));
            }

            var (restarted, restartedScene) = Workspace(definition);
            var runtime = new TextRuntime();
            using (var host = CreateHost(restarted, runtime, store: new CustomSourceStateStore(path)))
            {
                Assert.Equal(2, ((CounterSource)host.Sources[0]).Count);
                Assert.Equal("2", Assert.Single(runtime.Updates).Settings.Text);

                restartedScene.Sources.Clear();
            }

            Assert.Empty(new CustomSourceStateStore(path).Load());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Saving_on_exit_keeps_every_live_state()
    {
        var path = Path.Combine(Path.GetTempPath(), $"castor-custom-{Guid.NewGuid():N}.json");
        try
        {
            var (workspace, scene) = Workspace(CounterDefinition());
            using var host = CreateHost(workspace, new TextRuntime(), store: new CustomSourceStateStore(path));
            ((CounterSource)host.Sources[0]).Increment();
            File.Delete(path);

            host.SaveState();

            var state = Assert.Single(new CustomSourceStateStore(path).Load());
            Assert.Equal(scene.Sources[0].Id, state.Key);
            Assert.Equal(1, state.Value["count"]!.GetValue<int>());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void An_unreadable_state_starts_the_source_from_scratch()
    {
        var path = Path.Combine(Path.GetTempPath(), $"castor-custom-{Guid.NewGuid():N}.json");
        try
        {
            var definition = CounterDefinition();
            new CustomSourceStateStore(path).Save(new Dictionary<Guid, JsonObject>
            {
                [definition.Id] = new() { ["broken"] = true }
            });
            var (workspace, _) = Workspace(definition);

            using var host = CreateHost(workspace, new TextRuntime(), store: new CustomSourceStateStore(path));

            Assert.Equal(0, ((CounterSource)host.Sources[0]).Count);

            // A file that is not even JSON is a lost state too, not a crash at startup.
            File.WriteAllText(path, "{ pas du json");
            Assert.Empty(new CustomSourceStateStore(path).Load());
        }
        finally
        {
            File.Delete(path);
        }
    }

    internal static SourceDefinition CounterDefinition(
        string prefix = "", TextSourceSettings? style = null, string type = CounterSource.Key) => new()
        {
            Name = "Compteur",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = style ?? TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = type, Settings = new JsonObject { ["prefix"] = prefix } }
        };

    internal static (StudioWorkspaceViewModel Workspace, SceneItemViewModel Scene) Workspace(params SourceDefinition[] sources)
    {
        var workspace = new StudioWorkspaceViewModel();
        var scene = new SceneItemViewModel(new SceneDefinition { Name = "Plateau", Sources = [.. sources] });
        workspace.Scenes.Add(scene);
        return (workspace, scene);
    }

    private static CustomSourceHost CreateHost(
        StudioWorkspaceViewModel workspace,
        TextRuntime runtime,
        ManualTicks? ticks = null,
        CustomSourceStateStore? store = null) =>
        new(workspace, runtime, CounterSource.Catalog, store, TimeProvider.System, (ticks ?? new ManualTicks()).Start);

    // Ticks happen when the test says so.
    private sealed class ManualTicks
    {
        private Action? _tick;

        public List<TimeSpan> Started { get; } = [];
        public int Stopped { get; private set; }

        public IDisposable Start(TimeSpan interval, Action tick)
        {
            Started.Add(interval);
            _tick = tick;
            return new Stopper(() =>
            {
                Stopped++;
                _tick = null;
            });
        }

        public void Tick() => _tick?.Invoke();

        private sealed class Stopper(Action stop) : IDisposable
        {
            public void Dispose() => stop();
        }
    }

    // Custom sources only ever update text: the rest of the engine is out of reach.
    internal sealed class TextRuntime : ISourceRuntime
    {
        public bool IsAvailable { get; set; } = true;
        public string UnavailableMessage => "moteur indisponible";
        public bool Refuse { get; set; }
        public List<(Guid SceneId, Guid SourceId, TextSourceSettings Settings)> Updates { get; } = [];

        public SourceRuntimeResult UpdateTextSource(Guid sceneId, Guid sourceId, TextSourceSettings settings)
        {
            Updates.Add((sceneId, sourceId, settings));
            return Refuse ? SourceRuntimeResult.Failure("refusé") : SourceRuntimeResult.Success();
        }

        // What the engine was asked to show or hide, in order.
        public List<(Guid SceneId, Guid SourceId, bool Visible)> Visibility { get; } = [];

        public SourceRuntimeResult SetSourceVisible(Guid sceneId, Guid sourceId, bool visible)
        {
            Visibility.Add((sceneId, sourceId, visible));
            return Refuse ? SourceRuntimeResult.Failure("refusé") : SourceRuntimeResult.Success();
        }

        public Task<SourceCatalog> EnumerateSourcesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public SourceRuntimeResult AddSource(Guid sceneId, SourceAddRequest request) => throw new NotSupportedException();
        public SourceRuntimeResult RemoveSource(Guid sceneId, Guid sourceId) => throw new NotSupportedException();
        public SourceRuntimeResult SetMediaLoop(Guid sceneId, Guid sourceId, bool loop) => throw new NotSupportedException();
        public SourceRuntimeResult UpdateColorSource(Guid sceneId, Guid sourceId, ColorSourceSettings settings) => throw new NotSupportedException();
        public SourceRuntimeResult RenameSource(Guid sceneId, Guid sourceId, string requestedName) => throw new NotSupportedException();
        public SourceRuntimeResult UpdateImageSource(Guid sceneId, Guid sourceId, string filePath, bool unloadWhenHidden) => throw new NotSupportedException();
        public SourceOrderResult GetSourceOrder(Guid sceneId) => throw new NotSupportedException();
        public SourceRuntimeResult MoveSource(Guid sceneId, Guid sourceId, int layerIndex) => throw new NotSupportedException();
        public SceneCompositionResult GetSceneComposition(Guid sceneId) => throw new NotSupportedException();
        public SourceTransformResult SetSourceTransform(Guid sceneId, Guid sourceId, SourcePlacement placement) => throw new NotSupportedException();
        public SourceTransformResult SetSourceZoom(Guid sceneId, Guid sourceId, SourceZoom zoom) => throw new NotSupportedException();
    }
}
