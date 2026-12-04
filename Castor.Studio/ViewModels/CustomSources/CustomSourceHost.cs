using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using CastorApplication.Models.Studio;
using CastorApplication.Services.Diagnostics;
using CastorApplication.Services.Studio;
using CastorApplication.ViewModels.Scenes;
using CastorApplication.ViewModels.Studio;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// Keeps every custom source of every scene alive, whichever scene is on program: each one gets
/// its view model when it appears in a scene and loses it when it leaves. Its text goes to the
/// engine as a plain text source, and only when it changed.
/// </summary>
public sealed class CustomSourceHost : IDisposable
{
    private sealed class Entry(CustomSourceViewModel viewModel, SceneItemViewModel scene)
    {
        public CustomSourceViewModel ViewModel { get; } = viewModel;
        public SceneItemViewModel Scene { get; } = scene;

        // The text the engine holds now; null until it accepted one.
        public string? Shown { get; set; }

        // Whether the engine shows the scene item now. A scene item starts visible: scenes are
        // loaded with every source showing.
        public bool Visible { get; set; } = true;

        // A refused text is not sent again on every tick: only once something asks for it.
        public bool Refused { get; set; }
    }

    private readonly StudioWorkspaceViewModel _workspace;
    private readonly ISourceRuntime _runtime;
    private readonly CustomSourceCatalog _catalog;
    private readonly CustomSourceStateStore? _store;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, Action, IDisposable> _scheduleTicks;
    private readonly Dictionary<SourceItemViewModel, Entry> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<SceneItemViewModel> _observedScenes = new(ReferenceEqualityComparer.Instance);
    private readonly ObservableCollection<CustomSourceViewModel> _sources = [];
    private readonly Dictionary<Guid, JsonObject> _states;
    private IDisposable? _ticks;
    private TimeSpan? _tickInterval;

    /// <param name="scheduleTicks">
    /// Calls the action at this interval until disposed. Defaults to a dispatcher timer, so every
    /// tick runs on the UI thread like the commands of the docks.
    /// </param>
    internal CustomSourceHost(
        StudioWorkspaceViewModel workspace,
        ISourceRuntime runtime,
        CustomSourceCatalog catalog,
        CustomSourceStateStore? store = null,
        TimeProvider? time = null,
        Func<TimeSpan, Action, IDisposable>? scheduleTicks = null)
    {
        _workspace = workspace;
        _runtime = runtime;
        _catalog = catalog;
        _store = store;
        _time = time ?? TimeProvider.System;
        _scheduleTicks = scheduleTicks ?? ScheduleOnDispatcher;
        _states = store?.Load() ?? [];
        Sources = new ReadOnlyObservableCollection<CustomSourceViewModel>(_sources);

        _workspace.Scenes.CollectionChanged += OnCollectionChanged;
        Synchronize();
    }

    /// <summary>Every custom source of every scene, in the order they appeared.</summary>
    public ReadOnlyObservableCollection<CustomSourceViewModel> Sources { get; }

    public CustomSourceCatalog Catalog => _catalog;

    // Something asked to see a source's dock: the Studio page shows it.
    public event EventHandler<CustomSourceViewModel>? PanelRequested;

    // The interval ticks run at now, null when nothing changes on its own.
    internal TimeSpan? TickInterval => _tickInterval;

    public CustomSourceViewModel? Find(Guid sourceId) =>
        _entries.Values.FirstOrDefault(entry => entry.ViewModel.Source.Id == sourceId)?.ViewModel;

    public void RequestPanel(SourceItemViewModel source)
    {
        if (_entries.TryGetValue(source, out var entry)) PanelRequested?.Invoke(this, entry.ViewModel);
    }

    /// <summary>
    /// Lets every source settle, computes its text again and sends what changed. Every source,
    /// not only those that asked for ticks: one that just stopped changing on its own (a countdown
    /// to a date that passed) still has its last text to show.
    /// </summary>
    public void Tick()
    {
        foreach (var entry in _entries.Values.ToList())
        {
            // Settling may already have sent the text, or taken the source away.
            entry.ViewModel.Advance();
            if (_entries.ContainsKey(entry.ViewModel.Source) && !entry.Refused) Show(entry);
        }

        // Ticks stop once nothing changes on its own anymore.
        Reschedule();
    }

    /// <summary>Writes the live state of every source, for the next launch.</summary>
    public void SaveState()
    {
        foreach (var entry in _entries.Values) Keep(entry.ViewModel);
        _store?.Save(_states);
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Synchronize();

    // Scenes and sources come and go by additions, removals and whole reloads alike: rather than
    // follow each kind of change, the set of custom sources is read again and compared.
    private void Synchronize()
    {
        var scenes = new HashSet<SceneItemViewModel>(_workspace.Scenes, ReferenceEqualityComparer.Instance);
        foreach (var gone in _observedScenes.Where(scene => !scenes.Contains(scene)).ToList())
        {
            gone.Sources.CollectionChanged -= OnCollectionChanged;
            _observedScenes.Remove(gone);
        }

        foreach (var scene in scenes)
        {
            if (_observedScenes.Add(scene)) scene.Sources.CollectionChanged += OnCollectionChanged;
        }

        var present = new Dictionary<SourceItemViewModel, SceneItemViewModel>(ReferenceEqualityComparer.Instance);
        foreach (var scene in _workspace.Scenes)
        {
            foreach (var source in scene.Sources)
            {
                // A kind this build does not know (a file from a newer one) stays a plain text
                // showing what it showed last.
                if (source.IsCustomSource && _catalog.Find(source.CustomSource?.Type) != null) present[source] = scene;
            }
        }

        foreach (var source in _entries.Keys.Where(source => !present.ContainsKey(source)).ToList()) Remove(source);
        foreach (var (source, scene) in present)
        {
            if (!_entries.ContainsKey(source)) Add(source, scene);
        }

        Reschedule();
    }

    private void Add(SourceItemViewModel source, SceneItemViewModel scene)
    {
        var type = _catalog.Find(source.CustomSource!.Type)!;
        var settings = source.CustomSource.Settings?.DeepClone().AsObject();
        var viewModel = type.Create(type, new CustomSourceContext(source, settings, _time, _workspace));

        if (_states.TryGetValue(source.Id, out var state))
        {
            try
            {
                viewModel.RestoreState(state.DeepClone().AsObject());
            }
            catch (Exception exception) when (exception is InvalidOperationException or FormatException)
            {
                AppLog.Warning($"Custom sources: state of {source.Id} unreadable, starting from scratch: {exception.Message}");
            }
        }

        var entry = new Entry(viewModel, scene);
        _entries[source] = entry;
        viewModel.DisplayChanged += OnDisplayChanged;
        viewModel.StateChanged += OnStateChanged;
        _sources.Add(viewModel);
        Show(entry);
    }

    private void Remove(SourceItemViewModel source)
    {
        var entry = _entries[source];
        _entries.Remove(source);
        entry.ViewModel.DisplayChanged -= OnDisplayChanged;
        entry.ViewModel.StateChanged -= OnStateChanged;
        _sources.Remove(entry.ViewModel);
        entry.ViewModel.Dispose();
        source.LiveText = null;

        // A removed source takes its state with it.
        if (_states.Remove(source.Id)) _store?.Save(_states);
    }

    private void OnDisplayChanged(object? sender, EventArgs e)
    {
        if (sender is not CustomSourceViewModel viewModel || !_entries.TryGetValue(viewModel.Source, out var entry)) return;

        entry.Refused = false;
        Show(entry);
        Reschedule();
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (sender is not CustomSourceViewModel viewModel || !_entries.ContainsKey(viewModel.Source)) return;

        Keep(viewModel);
        _store?.Save(_states);
    }

    private void Keep(CustomSourceViewModel viewModel)
    {
        if (viewModel.SaveState() is { } state) _states[viewModel.Source.Id] = state;
        else _states.Remove(viewModel.Source.Id);
    }

    // The source keeps its own style; only its text is the one computed now.
    private void Show(Entry entry)
    {
        if (!_runtime.IsAvailable) return;

        var viewModel = entry.ViewModel;
        var source = viewModel.Source;
        var text = viewModel.Format();
        if (text != entry.Shown)
        {
            var settings = (source.TextSettings ?? TextSourceSettings.Default) with { Text = text };
            var result = _runtime.UpdateTextSource(entry.Scene.Id, source.Id, settings);
            if (!Accepted(entry, result)) return;

            entry.Shown = text;
            source.LiveText = text;
        }

        // After the text: a source coming on screen comes with its new text, never the old one.
        var shown = viewModel.IsShown;
        if (shown != entry.Visible)
        {
            if (!Accepted(entry, _runtime.SetSourceVisible(entry.Scene.Id, source.Id, shown))) return;
            entry.Visible = shown;
        }

        entry.Refused = false;
        viewModel.Error = "";
    }

    private static bool Accepted(Entry entry, SourceRuntimeResult result)
    {
        if (result.IsSuccess) return true;

        entry.Refused = true;
        entry.ViewModel.Error = result.Message;
        return false;
    }

    // One clock for every source, at the pace of the one that needs it most; none at all while
    // nothing changes on its own.
    private void Reschedule()
    {
        var interval = _entries.Values
            .Select(entry => entry.ViewModel.RefreshInterval)
            .Where(candidate => candidate > TimeSpan.Zero)
            .Min();
        if (interval == _tickInterval) return;

        _ticks?.Dispose();
        _ticks = interval is { } every ? _scheduleTicks(every, Tick) : null;
        _tickInterval = interval;
    }

    private static IDisposable ScheduleOnDispatcher(TimeSpan interval, Action tick)
    {
        var timer = new DispatcherTimer(interval, DispatcherPriority.Background, (_, _) => tick());
        timer.Start();
        return new Stopper(timer.Stop);
    }

    private sealed class Stopper(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }

    public void Dispose()
    {
        _ticks?.Dispose();
        _ticks = null;
        _workspace.Scenes.CollectionChanged -= OnCollectionChanged;
        foreach (var scene in _observedScenes) scene.Sources.CollectionChanged -= OnCollectionChanged;
        _observedScenes.Clear();
        foreach (var entry in _entries.Values) entry.ViewModel.Dispose();
        _entries.Clear();
        _sources.Clear();
    }
}
