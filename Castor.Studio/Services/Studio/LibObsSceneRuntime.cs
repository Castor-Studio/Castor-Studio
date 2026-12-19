using CastorApplication.Models.Settings;
using CastorApplication.Models.Studio;
using CastorApplication.Services.Diagnostics;
using CastorApplication.Services.Settings;
using LibObs;

namespace CastorApplication.Services.Studio;

internal sealed class LibObsSceneRuntime : ISceneRuntime, ISourceRuntime, IRecordingRuntime, IStreamingRuntime, IReplayRuntime, IScenePreviewRuntime, IAiSceneSourceProvider, IDisposable
{
    private const string FfmpegOutputId = "ffmpeg_output";
    private const string LibVpxVp9EncoderName = "libvpx-vp9";
    private const string LibOpusEncoderName = "libopus";
    private const string WinRtRuntimeRelativePath = "obs-runtime\\bin\\64bit\\libobs-winrt.dll";
    // Memory cap of the replay buffer, far above what its duration needs at a live bitrate.
    private const int ReplayBufferMaxSizeMegabytes = 512;
    private const int MaxReplayBufferSeconds = 600;
    // Writing a buffer to disk takes about a second; a save queued behind another waits for
    // that one too.
    private static readonly TimeSpan ReplayClipSaveTimeout = TimeSpan.FromSeconds(20);

    private sealed record NativeSource(
        ObsSource Source,
        ObsSceneItem Item,
        bool IsMedia,
        bool ProvidesVideo,
        bool IsText = false,
        bool IsImage = false,
        bool IsColor = false)
    {
        // libobs knows a single crop: the operator's and the zoom's are added up in it. What the
        // zoom added is kept to return one without the other.
        public SourceZoom Zoom { get; set; } = SourceZoom.None;
        public SourceCrop ZoomCrop { get; set; } = SourceCrop.None;

        // A restored zoom on a source with no image yet: without its size there is no window to
        // crop, so the zoom is applied once the first image gives one.
        public bool ZoomPending { get; set; }
    }

    // One native display per window that asked for a preview - a Studio panel and the
    // Scenes page (or two detached panels) can each hold their own live session instead of
    // taking turns on a single global one.
    private sealed class PreviewSession
    {
        // libobs's graphics thread reads this field every frame while the UI thread replaces it: a
        // reference swaps atomically, with no lock. Taking one here would deadlock with the
        // operations waiting on that same thread.
        private volatile CompositionOverlay _overlay = CompositionOverlay.Empty;

        public required ObsView View { get; init; }
        public required ObsSource SceneSource { get; init; }
        public required Guid SceneId { get; init; }
        public required uint CanvasWidth { get; init; }
        public required uint CanvasHeight { get; init; }
        public required ObsDisplay Display { get; init; }

        /// <summary>What is painted over this session's picture.</summary>
        public CompositionOverlay Overlay
        {
            get => _overlay;
            set => _overlay = value;
        }
    }

    // What every running output goes through, recording or live: the libobs signals awaited
    // by start and stop, and whether the stop was asked for.
    private abstract class OutputSession
    {
        public required ObsOutput Output { get; init; }
        public TaskCompletionSource<ObsOutputStateChangedEventArgs> Started { get; } = NewOutputSignal();
        public TaskCompletionSource<ObsOutputStateChangedEventArgs> Stopped { get; } = NewOutputSignal();
        public EventHandler<ObsOutputStateChangedEventArgs>? StateHandler { get; set; }
        public bool StopRequested { get; set; }
        // Set on the stop signal: what the output held is free again even before the release.
        public bool Ended { get; set; }
    }

    // One running recording. The program-following session renders the program channel;
    // a dedicated one has its own view and video mix, so it keeps showing its scene.
    private sealed class RecordingSession : OutputSession
    {
        public required Guid Id { get; init; }
        public required bool FollowsProgram { get; init; }
        public required RecordingContainer Container { get; init; }
        public ObsEncoder? VideoEncoder { get; init; }
        public ObsEncoder? AudioEncoder { get; init; }
        public ObsView? View { get; init; }
        public Guid SceneId { get; set; }
    }

    // One running live, keyed by its platform. Unlike recordings, lives all show the program
    // channel and share the runtime's single pair of streaming encoders: the picture is
    // encoded once, however many platforms receive it.
    private sealed class StreamingSession : OutputSession
    {
        public required string ProviderId { get; init; }
        public required string PlatformName { get; init; }
        public required ObsService Service { get; init; }
    }

    // The replay buffer: a view rendering only output channel 0, encoders of its own, and the
    // replay_buffer output keeping their last packets. It lives while the program channel is
    // in use.
    private sealed class ReplayBufferSession : OutputSession
    {
        public required ObsView View { get; init; }
        public required ObsEncoder VideoEncoder { get; init; }
        public required ObsEncoder AudioEncoder { get; init; }
        public required string Directory { get; init; }
        public EventHandler<ObsReplaySavedEventArgs>? SavedHandler { get; set; }
        // The save libobs is writing, if any. One at a time: libobs reads the file name from the
        // output settings on its encoder thread, so the name only changes while no save is
        // in flight.
        public ReplayClipSave? InFlight { get; set; }
        // Saves asked for while another is written: libobs would merge them into the next clip
        // anyway, so they all get that one.
        public List<TaskCompletionSource<ReplayClipResult>> Queued { get; } = [];
        // Every path handed out by this buffer: a clip being written is not on disk yet.
        public HashSet<string> IssuedPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool HasStarted { get; set; }
        public bool IsActive => HasStarted && !Ended;
    }

    private sealed class ReplayClipSave(string path, IEnumerable<TaskCompletionSource<ReplayClipResult>> waiters)
    {
        public string Path { get; } = path;
        public List<TaskCompletionSource<ReplayClipResult>> Waiters { get; } = [.. waiters];
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, ObsScene> _scenes = [];
    private readonly Dictionary<Guid, Dictionary<Guid, NativeSource>> _sources = [];
    private readonly Dictionary<IntPtr, PreviewSession> _previewSessions = [];
    private readonly SettingsService? _settingsService;
    private readonly VideoCanvasResolutionResolver _resolutionResolver;
    private readonly Dictionary<Guid, RecordingSession> _recordings = [];
    private readonly Dictionary<string, StreamingSession> _streams = new(StringComparer.Ordinal);
    // Created with the lives started together, released with the last of them.
    private ObsEncoder? _streamingVideoEncoder;
    private ObsEncoder? _streamingAudioEncoder;
    private Guid? _streamingSceneId;
    // The program channel (0) never carries a scene directly: it carries this transition, which
    // shows the live or recording scene and animates the change to the next one. A live and a
    // program recording running together share it.
    private ObsTransition? _programTransition;
    private SceneTransitionKind _programTransitionKind;
    private Guid? _programSceneId;
    private ReplayBufferSession? _replayBuffer;
    // The audio format the running outputs were started with: libobs cannot reset audio while
    // one of them is active, so a live and a recording running together must agree on it.
    private (int SampleRate, int Channels)? _audioFormat;
    private SceneTransition _transition = SceneTransition.Default;
    private bool _initialized;
    private bool _disposed;
    private string _unavailableMessage = "";
    private ObsVideoSettings? _videoSettings;
    private ApplicationSettings? _pendingVideoSettings;
    private Timer? _pendingZoomTimer;

    public bool IsAvailable => _initialized && !_disposed;
    public string UnavailableMessage => _unavailableMessage;

    public ObsSource? AcquireSceneSource(Guid sceneId)
    {
        lock (_gate)
        {
            if (!IsAvailable || !_scenes.TryGetValue(sceneId, out var scene)) return null;
            return scene.Source;
        }
    }

    public ObsSourceAudioCapture? AddSourceAudioCapture(Guid sceneId, Guid sourceId, ObsSourceAudioCallback callback)
    {
        lock (_gate)
        {
            if (!IsAvailable || !_sources.TryGetValue(sceneId, out var sources) ||
                !sources.TryGetValue(sourceId, out var source)) return null;
            // Owned by the source: disposing it (source removed) also stops the callbacks.
            return source.Source.AddAudioCaptureCallback(callback);
        }
    }

    public event EventHandler<RecordingStateChangedEventArgs>? StateChanged;
    public event EventHandler<StreamingStateChangedEventArgs>? StreamingStateChanged;
    public event EventHandler<ReplayBufferStateChangedEventArgs>? ReplayBufferStateChanged;
    public event EventHandler<ReplayClipSavedEventArgs>? ReplayClipSaved;
    public event EventHandler? PreviewResetRequested;

    public LibObsSceneRuntime(
        SettingsService? settingsService = null,
        VideoCanvasResolutionResolver? resolutionResolver = null)
    {
        _settingsService = settingsService;
        _resolutionResolver = resolutionResolver ?? new VideoCanvasResolutionResolver(settingsService);
        try
        {
            Obs.Startup();
            var settings = settingsService?.Load() ?? new ApplicationSettings();
            _transition = settings.ToSceneTransition();
            _videoSettings = CreatePreviewVideoSettings(settings, _resolutionResolver.Resolve(settings));
            Obs.ResetVideo(_videoSettings);
            Obs.ResetAudio(new ObsAudioSettings());
            Obs.LoadModules().EnsureSuccess();
            _initialized = true;
            if (_settingsService != null)
                _settingsService.SettingsSaved += OnSettingsSaved;
        }
        catch (Exception exception)
        {
            _unavailableMessage = $"LibObs n'a pas pu être initialisé : {exception.Message}";
            AppLog.Error("libobs startup failed", exception);
            TryShutdownAfterFailedStartup();
        }
    }

    public SceneRuntimeResult CreateScene(Guid sceneId, string requestedName)
    {
        if (!TryValidateRequest(requestedName, out var failure)) return failure;

        lock (_gate)
        {
            if (_scenes.ContainsKey(sceneId))
                return SceneRuntimeResult.Failure("Cette scène existe déjà dans LibObs.");

            ObsScene? scene = null;
            try
            {
                scene = ObsScene.Create(requestedName.Trim());
                var effectiveName = scene.Name;
                _scenes.Add(sceneId, scene);
                _sources.Add(sceneId, []);
                scene = null;
                return SceneRuntimeResult.Success(effectiveName);
            }
            catch (Exception exception)
            {
                scene?.Dispose();
                return SceneRuntimeResult.Failure($"Création impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SceneRuntimeResult RenameScene(Guid sceneId, string requestedName)
    {
        if (!TryValidateRequest(requestedName, out var failure)) return failure;

        lock (_gate)
        {
            if (!_scenes.TryGetValue(sceneId, out var scene))
                return SceneRuntimeResult.Failure("Cette scène n'existe pas dans LibObs.");

            try
            {
                using var source = scene.Source;
                source.Name = requestedName.Trim();
                return SceneRuntimeResult.Success(scene.Name);
            }
            catch (Exception exception)
            {
                return SceneRuntimeResult.Failure($"Renommage impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SceneRuntimeResult RemoveScene(Guid sceneId)
    {
        if (!IsAvailable) return SceneRuntimeResult.Unavailable(UnavailableMessageForOperation());

        lock (_gate)
        {
            if (_recordings.Values.Any(session => !session.Ended && session.SceneId == sceneId))
                return SceneRuntimeResult.Failure("Cette scène est utilisée par l'enregistrement en cours.");
            if (_streamingSceneId == sceneId)
                return SceneRuntimeResult.Failure("Cette scène est utilisée par le live en cours.");
            if (!_scenes.TryGetValue(sceneId, out var scene))
                return SceneRuntimeResult.Failure("Cette scène n'existe pas dans LibObs.");

            try
            {
                DisposePreviewSessionsForScene(sceneId);

                if (_sources.TryGetValue(sceneId, out var sources))
                {
                    foreach (var nativeSource in sources.Values)
                        RemoveNativeSource(nativeSource);
                    sources.Clear();
                }

                scene.Remove();
                scene.Dispose();
                _sources.Remove(sceneId);
                _scenes.Remove(sceneId);
                return SceneRuntimeResult.Success();
            }
            catch (Exception exception)
            {
                return SceneRuntimeResult.Failure($"Suppression impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public Task<SourceCatalog> EnumerateSourcesAsync(CancellationToken cancellationToken) =>
        Task.Run(() => EnumerateSources(cancellationToken), cancellationToken);

    public SourceRuntimeResult AddSource(Guid sceneId, SourceAddRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
        if (request.SourceId == Guid.Empty)
            return SourceRuntimeResult.Failure("L'identifiant de la source est obligatoire.");
        if (string.IsNullOrWhiteSpace(request.RequestedName))
            return SourceRuntimeResult.Failure("Le nom de la source est obligatoire.");

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_scenes.TryGetValue(sceneId, out var scene) || !_sources.TryGetValue(sceneId, out var sources))
                return SourceRuntimeResult.Failure("Cette scène n'existe pas dans LibObs.");
            if (sources.ContainsKey(request.SourceId))
                return SourceRuntimeResult.Failure("Cette source existe déjà dans LibObs.");

            ObsSource? source = null;
            ObsSceneItem? item = null;
            try
            {
                source = CreateNativeSource(request);
                item = scene.Add(source);
                var effectiveName = source.Name;
                sources.Add(request.SourceId, new NativeSource(
                    source,
                    item,
                    request is SourceAddRequest.Media,
                    request is not SourceAddRequest.Audio,
                    request is SourceAddRequest.Text,
                    request is SourceAddRequest.Image,
                    request is SourceAddRequest.ColorFill));
                source = null;
                item = null;
                return SourceRuntimeResult.Success(effectiveName);
            }
            catch (Exception exception)
            {
                TryRollbackSource(source, item);
                return SourceRuntimeResult.Failure($"Ajout impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceRuntimeResult RemoveSource(Guid sceneId, Guid sourceId)
    {
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceRuntimeResult.Failure("Cette source n'existe pas dans LibObs.");

            try
            {
                RemoveNativeSource(source);
                sources.Remove(sourceId);
                return SourceRuntimeResult.Success();
            }
            catch (Exception exception)
            {
                return SourceRuntimeResult.Failure($"Suppression impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceRuntimeResult RenameSource(Guid sceneId, Guid sourceId, string requestedName)
    {
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
        if (string.IsNullOrWhiteSpace(requestedName))
            return SourceRuntimeResult.Failure("Le nom de la source est obligatoire.");

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceRuntimeResult.Failure("Cette source n'existe pas dans LibObs.");

            try
            {
                source.Source.Name = requestedName.Trim();
                return SourceRuntimeResult.Success(source.Source.Name);
            }
            catch (Exception exception)
            {
                return SourceRuntimeResult.Failure($"Renommage impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceRuntimeResult UpdateTextSource(Guid sceneId, Guid sourceId, TextSourceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceRuntimeResult.Failure("Cette source n'existe pas dans LibObs.");
            if (!source.IsText)
                return SourceRuntimeResult.Failure("Seules les sources texte se modifient ainsi.");

            try
            {
                using var data = TextSourceObsSettings.Create(settings);
                source.Source.Update(data);
                return SourceRuntimeResult.Success(source.Source.Name);
            }
            catch (Exception exception)
            {
                return SourceRuntimeResult.Failure($"Mise à jour du texte impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceRuntimeResult UpdateImageSource(Guid sceneId, Guid sourceId, string filePath, bool unloadWhenHidden)
    {
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
        if (string.IsNullOrWhiteSpace(filePath))
            return SourceRuntimeResult.Failure("Le fichier de l'image est obligatoire.");

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceRuntimeResult.Failure("Cette source n'existe pas dans LibObs.");
            if (!source.IsImage)
                return SourceRuntimeResult.Failure("Seules les sources image changent de fichier ainsi.");

            try
            {
                using var settings = CreateImageSettings(filePath, unloadWhenHidden);
                source.Source.Update(settings);
                return SourceRuntimeResult.Success(source.Source.Name);
            }
            catch (Exception exception)
            {
                return SourceRuntimeResult.Failure($"Mise à jour de l'image impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceRuntimeResult SetSourceVisible(Guid sceneId, Guid sourceId, bool visible)
    {
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceRuntimeResult.Failure("Cette source n'existe pas dans LibObs.");

            try
            {
                source.Item.IsVisible = visible;
                return SourceRuntimeResult.Success(source.Source.Name);
            }
            catch (Exception exception)
            {
                return SourceRuntimeResult.Failure($"Affichage impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceRuntimeResult SetMediaLoop(Guid sceneId, Guid sourceId, bool loop)
    {
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceRuntimeResult.Failure("Cette source n'existe pas dans LibObs.");
            if (!source.IsMedia)
                return SourceRuntimeResult.Failure("Seules les sources média peuvent être lues en boucle.");

            try
            {
                using var settings = new ObsData();
                settings.SetBool(ObsKnownSettings.Media.Looping, loop);
                source.Source.Update(settings);
                return SourceRuntimeResult.Success(source.Source.Name);
            }
            catch (Exception exception)
            {
                return SourceRuntimeResult.Failure($"Mise à jour impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceRuntimeResult UpdateColorSource(Guid sceneId, Guid sourceId, ColorSourceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceRuntimeResult.Failure("Cette source n'existe pas dans LibObs.");
            if (!source.IsColor)
                return SourceRuntimeResult.Failure("Seules les sources couleur se modifient ainsi.");

            try
            {
                using var data = CreateColorSettings(settings);
                source.Source.Update(data);
                return SourceRuntimeResult.Success(source.Source.Name);
            }
            catch (Exception exception)
            {
                return SourceRuntimeResult.Failure($"Mise à jour de la couleur impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceOrderResult GetSourceOrder(Guid sceneId)
    {
        if (!IsAvailable) return SourceOrderResult.Unavailable(UnavailableMessageForOperation());

        lock (_gate)
        {
            if (!IsAvailable) return SourceOrderResult.Unavailable(UnavailableMessageForOperation());
            if (!_scenes.TryGetValue(sceneId, out var scene) || !_sources.TryGetValue(sceneId, out var sources))
                return SourceOrderResult.Failure("Cette scène n'existe pas dans LibObs.");

            try
            {
                return SourceOrderResult.Success(ReadLayerOrder(scene, sources));
            }
            catch (Exception exception)
            {
                return SourceOrderResult.Failure($"Lecture de l'ordre impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceRuntimeResult MoveSource(Guid sceneId, Guid sourceId, int layerIndex)
    {
        if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
        if (layerIndex < 0) return SourceRuntimeResult.Failure("Le rang d'une source ne peut pas être négatif.");

        lock (_gate)
        {
            if (!IsAvailable) return SourceRuntimeResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceRuntimeResult.Failure("Cette source n'existe pas dans LibObs.");
            if (layerIndex >= sources.Count)
                return SourceRuntimeResult.Failure("Ce rang dépasse le nombre de sources de la scène.");

            try
            {
                // libobs numbers its scene items from background (0) to foreground, the reverse of the rank
                // the operator handles. The count kept here stays in step with the native scene through
                // AddSource/RemoveSource, under this lock.
                source.Item.SetOrderPosition(sources.Count - 1 - layerIndex);
                return SourceRuntimeResult.Success(source.Source.Name);
            }
            catch (Exception exception)
            {
                return SourceRuntimeResult.Failure($"Réordonnancement impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SceneCompositionResult GetSceneComposition(Guid sceneId)
    {
        if (!IsAvailable) return SceneCompositionResult.Unavailable(UnavailableMessageForOperation());

        lock (_gate)
        {
            if (!IsAvailable) return SceneCompositionResult.Unavailable(UnavailableMessageForOperation());
            if (!_scenes.TryGetValue(sceneId, out var scene) || !_sources.TryGetValue(sceneId, out var sources))
                return SceneCompositionResult.Failure("Cette scène n'existe pas dans LibObs.");

            try
            {
                // One take under the lock: order and transforms describe the same moment of the engine,
                // never two states mixed together.
                var transforms = new List<SourceTransform>(sources.Count);
                foreach (var sourceId in ReadLayerOrder(scene, sources))
                {
                    if (sources.TryGetValue(sourceId, out var native))
                        transforms.Add(ReadTransform(sourceId, native));
                }

                return SceneCompositionResult.Success(new SceneComposition(
                    (int)(_videoSettings?.BaseWidth ?? 0),
                    (int)(_videoSettings?.BaseHeight ?? 0),
                    transforms));
            }
            catch (Exception exception)
            {
                return SceneCompositionResult.Failure(
                    $"Lecture de la composition impossible dans LibObs : {exception.Message}");
            }
        }
    }

    public SourceTransformResult SetSourceTransform(Guid sceneId, Guid sourceId, SourcePlacement placement)
    {
        if (!IsAvailable) return SourceTransformResult.Unavailable(UnavailableMessageForOperation());

        var invalid = ValidatePlacement(placement);
        if (invalid != null) return SourceTransformResult.Failure(invalid);

        lock (_gate)
        {
            if (!IsAvailable) return SourceTransformResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceTransformResult.Failure("Cette source n'existe pas dans LibObs.");

            if (CropLeavesNothing(source, placement.Crop))
                return SourceTransformResult.Failure(CropLeavesNothingMessage);

            // Zoom belongs to the image, not the frame: it follows the frame being moved, stretched or
            // cropped.
            return Compose(sourceId, source, placement, source.Zoom, "Transformation");
        }
    }

    public SourceTransformResult SetSourceLayout(Guid sceneId, Guid sourceId, SourceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (!IsAvailable) return SourceTransformResult.Unavailable(UnavailableMessageForOperation());

        var invalid = ValidatePlacement(layout.Placement) ?? ValidateZoom(layout.Zoom);
        if (invalid != null) return SourceTransformResult.Failure(invalid);

        lock (_gate)
        {
            if (!IsAvailable) return SourceTransformResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceTransformResult.Failure("Cette source n'existe pas dans LibObs.");
            if (CropLeavesNothing(source, layout.Placement.Crop))
                return SourceTransformResult.Failure(CropLeavesNothingMessage);

            // An audio source has no image to enlarge: its zoom, if a file holds one, means nothing.
            var zoom = layout.Zoom.IsZoomed && source.ProvidesVideo ? layout.Zoom : SourceZoom.None;
            var result = Compose(sourceId, source, layout.Placement, zoom, "Composition");
            if (source.ZoomPending)
                _pendingZoomTimer ??= new Timer(_ => ApplyPendingZooms(), null, PendingZoomPeriod, PendingZoomPeriod);
            return result;
        }
    }

    private static readonly TimeSpan PendingZoomPeriod = TimeSpan.FromMilliseconds(250);

    // Polled: libobs gives no signal when a source's size becomes known. The timer only runs
    // while a zoom is waiting.
    private void ApplyPendingZooms()
    {
        lock (_gate)
        {
            var waiting = false;
            if (IsAvailable)
            {
                foreach (var sources in _sources.Values)
                {
                    foreach (var (sourceId, source) in sources)
                    {
                        if (!source.ZoomPending) continue;
                        if (source.Source.Width == 0 || source.Source.Height == 0)
                        {
                            waiting = true;
                            continue;
                        }

                        var placement = ReadTransform(sourceId, source).Placement;
                        var result = Compose(sourceId, source, placement, source.Zoom, "Zoom");
                        if (!result.IsSuccess)
                        {
                            // Retrying a refusal would only repeat it: the source stays unzoomed.
                            AppLog.Warning($"Restored zoom dropped: {result.Message}");
                            source.ZoomPending = false;
                        }
                    }
                }
            }

            if (waiting) return;
            _pendingZoomTimer?.Dispose();
            _pendingZoomTimer = null;
        }
    }

    private const string CropLeavesNothingMessage = "Ce rognage ne laisserait plus rien de la source.";

    // A source with no image yet (a camera starting up) has no known size: its crop can only be
    // bounded from below.
    private static bool CropLeavesNothing(NativeSource source, SourceCrop crop)
    {
        var sourceWidth = (int)source.Source.Width;
        var sourceHeight = (int)source.Source.Height;
        return (sourceWidth > 0 && crop.Left + crop.Right >= sourceWidth) ||
               (sourceHeight > 0 && crop.Top + crop.Bottom >= sourceHeight);
    }

    public SourceTransformResult SetSourceZoom(Guid sceneId, Guid sourceId, SourceZoom zoom)
    {
        if (!IsAvailable) return SourceTransformResult.Unavailable(UnavailableMessageForOperation());

        var invalid = ValidateZoom(zoom);
        if (invalid != null) return SourceTransformResult.Failure(invalid);

        lock (_gate)
        {
            if (!IsAvailable) return SourceTransformResult.Unavailable(UnavailableMessageForOperation());
            if (!_sources.TryGetValue(sceneId, out var sources) || !sources.TryGetValue(sourceId, out var source))
                return SourceTransformResult.Failure("Cette source n'existe pas dans LibObs.");

            // With no image (an audio source, a camera starting up), there is nothing to enlarge;
            // going back to the full image always remains possible.
            if (zoom.IsZoomed && (!source.ProvidesVideo || source.Source.Width == 0 || source.Source.Height == 0))
                return SourceTransformResult.Failure("Cette source n'a pas d'image à zoomer.");

            var placement = ReadTransform(sourceId, source).Placement;
            return Compose(sourceId, source, placement, zoom.IsZoomed ? zoom : SourceZoom.None, "Zoom");
        }
    }

    // Writes the frame and the zoom in one go, under the lock. Without zoom, the item has no
    // bounds: its size is the cropped source, scaled. With a zoom, the crop takes in the zoomed
    // window and "stretch" bounds of the frame's size bring the image back: the frame does not
    // move a pixel. The item's scale stays the operator's; libobs ignores it while bounds are set.
    private static SourceTransformResult Compose(
        Guid sourceId,
        NativeSource source,
        SourcePlacement placement,
        SourceZoom zoom,
        string operation)
    {
        var crop = placement.Crop;
        var visibleWidth = Math.Max(0, (int)source.Source.Width - crop.Left - crop.Right);
        var visibleHeight = Math.Max(0, (int)source.Source.Height - crop.Top - crop.Bottom);
        var zoomCrop = zoom.CropWithin(visibleWidth, visibleHeight);
        var zoomed = zoomCrop != SourceCrop.None;

        var item = source.Item;
        var previousTransform = item.Transform;
        var previousCrop = item.Crop;
        var previousZoom = source.Zoom;
        var previousZoomCrop = source.ZoomCrop;
        var previousZoomPending = source.ZoomPending;
        try
        {
            // Position, scale, rotation and bounds go together (obs_sceneitem_set_info2); alignment
            // stays what the item already has. Crop is not part of it in libobs: it follows.
            item.ApplyTransform(previousTransform with
            {
                Position = new ObsVector2((float)placement.X, (float)placement.Y),
                Scale = new ObsVector2((float)placement.ScaleX, (float)placement.ScaleY),
                RotationDegrees = (float)placement.Rotation,
                BoundsType = zoomed ? ObsBoundsType.Stretch : ObsBoundsType.None,
                Bounds = zoomed
                    ? new ObsVector2((float)(visibleWidth * placement.ScaleX), (float)(visibleHeight * placement.ScaleY))
                    : new ObsVector2(0, 0)
            });
            item.Crop = new ObsSceneItemCrop(
                crop.Left + zoomCrop.Left,
                crop.Top + zoomCrop.Top,
                crop.Right + zoomCrop.Right,
                crop.Bottom + zoomCrop.Bottom);
            source.Zoom = zoom;
            source.ZoomCrop = zoomCrop;
            // Only SetSourceLayout lets a zoom reach a source with no image; once kept, it stays
            // waiting through frame gestures until the image comes.
            source.ZoomPending = zoom.IsZoomed && (source.Source.Width == 0 || source.Source.Height == 0);
            return SourceTransformResult.Success(ReadTransform(sourceId, source));
        }
        catch (Exception exception)
        {
            // Two writes on the libobs side: one failing after the other would leave the source in a
            // state nobody asked for. The old one is returned as is.
            try
            {
                item.ApplyTransform(previousTransform);
                item.Crop = previousCrop;
                source.Zoom = previousZoom;
                source.ZoomCrop = previousZoomCrop;
                source.ZoomPending = previousZoomPending;
            }
            catch
            {
            }

            return SourceTransformResult.Failure($"{operation} impossible dans LibObs : {exception.Message}");
        }
    }

    // Refused before reaching the engine, like a placement: a non-finite number means nothing
    // to libobs, and a center outside the image would aim at nothing.
    private static string? ValidateZoom(SourceZoom zoom)
    {
        if (!double.IsFinite(zoom.Factor) || zoom.Factor < SourceZoom.MinFactor || zoom.Factor > SourceZoom.MaxFactor)
            return $"Le zoom d'une source doit être compris entre ×{SourceZoom.MinFactor:0} et ×{SourceZoom.MaxFactor:0}.";
        if (!double.IsFinite(zoom.CenterX) || !double.IsFinite(zoom.CenterY) ||
            zoom.CenterX is < 0 or > 1 || zoom.CenterY is < 0 or > 1)
            return "Le centre du zoom doit tomber dans l'image de la source.";

        return null;
    }

    // Refused before reaching the engine: a zero or negative scale would make the source vanish
    // or flip, a non-finite number means nothing to libobs.
    private static string? ValidatePlacement(SourcePlacement placement)
    {
        if (!double.IsFinite(placement.X) || !double.IsFinite(placement.Y))
            return "La position d'une source doit être un nombre fini.";
        if (!double.IsFinite(placement.Rotation))
            return "La rotation d'une source doit être un nombre fini.";
        if (!double.IsFinite(placement.ScaleX) || !double.IsFinite(placement.ScaleY) ||
            placement.ScaleX <= 0 || placement.ScaleY <= 0)
            return "L'échelle d'une source doit être strictement positive.";

        var crop = placement.Crop;
        if (crop.Left < 0 || crop.Top < 0 || crop.Right < 0 || crop.Bottom < 0)
            return "Le rognage d'une source ne peut pas être négatif.";

        return null;
    }

    // The composed rectangle is deduced here, next to the engine: it is its rule (source size,
    // minus the crop, item scale), and it has no place in the interface, which just places that
    // rectangle. The crop returned is the operator's: what the zoom added to libobs's is
    // removed from it.
    private static SourceTransform ReadTransform(Guid sourceId, NativeSource native)
    {
        var position = native.Item.Position;
        var scale = native.Item.Scale;
        var engineCrop = native.Item.Crop;
        var zoomCrop = native.ZoomCrop;
        var crop = new ObsSceneItemCrop(
            Math.Max(0, engineCrop.Left - zoomCrop.Left),
            Math.Max(0, engineCrop.Top - zoomCrop.Top),
            Math.Max(0, engineCrop.Right - zoomCrop.Right),
            Math.Max(0, engineCrop.Bottom - zoomCrop.Bottom));
        var sourceWidth = (int)native.Source.Width;
        var sourceHeight = (int)native.Source.Height;
        var croppedWidth = Math.Max(0, sourceWidth - (int)crop.Left - (int)crop.Right);
        var croppedHeight = Math.Max(0, sourceHeight - (int)crop.Top - (int)crop.Bottom);

        return new SourceTransform(
            sourceId,
            position.X,
            position.Y,
            croppedWidth * (double)scale.X,
            croppedHeight * (double)scale.Y,
            scale.X,
            scale.Y,
            new SourceCrop((int)crop.Left, (int)crop.Top, (int)crop.Right, (int)crop.Bottom),
            sourceWidth,
            sourceHeight,
            native.Item.IsVisible,
            native.Item.RotationDegrees)
        {
            Zoom = native.Zoom
        };
    }

    // libobs lists its items from background to foreground; the reverse is returned, translated
    // to application ids so no native handle leaves the runtime.
    private static IReadOnlyList<Guid> ReadLayerOrder(ObsScene scene, Dictionary<Guid, NativeSource> sources)
    {
        var sourceIdsByItemId = new Dictionary<long, Guid>(sources.Count);
        foreach (var (sourceId, native) in sources)
            sourceIdsByItemId[native.Item.Id] = sourceId;

        var items = scene.GetItems();
        try
        {
            var ordered = new List<Guid>(items.Count);
            for (var index = items.Count - 1; index >= 0; index--)
            {
                if (sourceIdsByItemId.TryGetValue(items[index].Id, out var sourceId))
                    ordered.Add(sourceId);
            }

            return ordered;
        }
        finally
        {
            // GetItems() takes a reference on each item: releasing them is up to us.
            foreach (var item in items) item.Dispose();
        }
    }

    private void OnSettingsSaved(object? sender, EventArgs e)
    {
        var settings = _settingsService?.Load();
        if (settings == null) return;

        lock (_gate)
        {
            if (!IsAvailable) return;
            // Unlike video, the transition can change during a live: it applies from the next scene
            // change.
            _transition = settings.ToSceneTransition();
            if (_recordings.Count > 0 || _streams.Count > 0)
            {
                _pendingVideoSettings = settings;
                return;
            }

            ApplyVideoSettingsCore(settings);
        }
    }

    private void ApplyVideoSettingsCore(ApplicationSettings settings)
    {
        var next = CreatePreviewVideoSettings(settings, _resolutionResolver.Resolve(settings));
        if (AreSameVideoSettings(_videoSettings, next))
        {
            _pendingVideoSettings = null;
            return;
        }

        _pendingVideoSettings = null;
        // Every live session renders against this canvas; resetting it invalidates all of
        // them at once, not just one.
        DisposeAllPreviewSessions();
        try
        {
            Obs.ResetVideo(next);
            _videoSettings = next;
        }
        catch
        {
            // The next preview start reports the LibObs error while keeping the
            // runtime alive for existing scenes and sources.
        }

        PreviewResetRequested?.Invoke(this, EventArgs.Empty);
    }

    internal static ObsVideoSettings CreatePreviewVideoSettings(
        ApplicationSettings settings,
        VideoCanvasResolution baseResolution)
    {
        var (outputWidth, outputHeight) = VideoResolution.OutputFromIndex(settings.SelectedOutputResolutionIndex);
        var fps = settings.SelectedFpsIndex switch
        {
            0 => 60,
            2 => 25,
            _ => 30
        };

        return new ObsVideoSettings
        {
            FpsNumerator = (uint)fps,
            BaseWidth = (uint)baseResolution.Width,
            BaseHeight = (uint)baseResolution.Height,
            OutputWidth = (uint)outputWidth,
            OutputHeight = (uint)outputHeight,
        };
    }

    private static bool AreSameVideoSettings(ObsVideoSettings? left, ObsVideoSettings right) =>
        left != null &&
        left.FpsNumerator == right.FpsNumerator &&
        left.FpsDenominator == right.FpsDenominator &&
        left.BaseWidth == right.BaseWidth &&
        left.BaseHeight == right.BaseHeight &&
        left.OutputWidth == right.OutputWidth &&
        left.OutputHeight == right.OutputHeight;

    public Task<StudioRuntimeResult> StartPreviewAsync(
        SceneDefinition scene,
        IntPtr windowHandle,
        uint width,
        uint height,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scene);
        cancellationToken.ThrowIfCancellationRequested();

        if (!OperatingSystem.IsWindows())
            return Task.FromResult(StudioRuntimeResult.Unavailable("La preview LibObs nécessite Windows."));
        if (windowHandle == IntPtr.Zero)
            return Task.FromResult(StudioRuntimeResult.Failure("Le handle de la surface de preview est invalide."));

        lock (_gate)
        {
            if (!IsAvailable) return Task.FromResult(StudioRuntimeResult.Unavailable(UnavailableMessageForOperation()));
            if (!_scenes.TryGetValue(scene.Id, out var nativeScene))
                return Task.FromResult(StudioRuntimeResult.Failure("Cette scène n'existe pas dans LibObs."));
            try
            {
                if (_previewSessions.TryGetValue(windowHandle, out var existing) && existing.SceneId == scene.Id)
                {
                    existing.Display.Resize(Math.Max(1u, width), Math.Max(1u, height));
                    return Task.FromResult(StudioRuntimeResult.Success());
                }

                // A different scene for this window, or its first preview: replace only
                // this window's session, leaving every other window's session untouched.
                DisposePreviewSession(windowHandle);

                var sceneSource = nativeScene.Source;
                var view = ObsView.Create();
                view.SetSource(0, sceneSource);

                var display = ObsDisplay.Create(new ObsDisplaySettings
                {
                    WindowHandle = windowHandle,
                    Width = Math.Max(1u, width),
                    Height = Math.Max(1u, height),
                    BackgroundColor = 0xFF000000
                });

                var session = new PreviewSession
                {
                    View = view,
                    SceneSource = sceneSource,
                    SceneId = scene.Id,
                    CanvasWidth = _videoSettings?.BaseWidth ?? 1920,
                    CanvasHeight = _videoSettings?.BaseHeight ?? 1080,
                    Display = display,
                };
                display.AddRenderCallback(frame => RenderPreviewFrame(frame, session));
                _previewSessions[windowHandle] = session;

                return Task.FromResult(StudioRuntimeResult.Success());
            }
            catch (Exception exception)
            {
                DisposePreviewSession(windowHandle);
                return Task.FromResult(StudioRuntimeResult.Failure(
                    $"Démarrage de la preview impossible : {exception.Message}"));
            }
        }
    }

    public void SetCompositionOverlay(IntPtr windowHandle, CompositionOverlay overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);

        lock (_gate)
        {
            if (!IsAvailable || !_previewSessions.TryGetValue(windowHandle, out var session)) return;
            session.Overlay = overlay;
        }
    }

    public void ResizePreview(IntPtr windowHandle, uint width, uint height)
    {
        if (width == 0 || height == 0) return;

        lock (_gate)
        {
            if (!IsAvailable || !_previewSessions.TryGetValue(windowHandle, out var session)) return;
            try
            {
                session.Display.Resize(width, height);
            }
            catch
            {
                DisposePreviewSession(windowHandle);
            }
        }
    }

    public Task<StudioRuntimeResult> StopPreviewAsync(IntPtr windowHandle, Guid sceneId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_previewSessions.TryGetValue(windowHandle, out var session) && session.SceneId == sceneId)
                DisposePreviewSession(windowHandle);
        }

        return Task.FromResult(StudioRuntimeResult.Success());
    }

    public async Task<StudioRuntimeResult> StartRecordingAsync(
        RecordingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        RecordingSession session;

        lock (_gate)
        {
            if (!IsAvailable) return StudioRuntimeResult.Unavailable(UnavailableMessageForOperation());
            var sessionId = request.SessionId == Guid.Empty ? Guid.NewGuid() : request.SessionId;
            if (_recordings.ContainsKey(sessionId) ||
                request.FollowsProgram && _recordings.Values.Any(running => running.FollowsProgram))
                return StudioRuntimeResult.Failure("Un enregistrement est déjà en cours.");
            // ffmpeg_output takes its frames straight from the main mix: it has no encoder
            // to connect to a scene's own mix.
            if (!request.FollowsProgram && request.Container == RecordingContainer.WebM)
                return StudioRuntimeResult.Failure(
                    "Le format WebM n'enregistre que la scène active. Choisissez MP4 ou MKV pour enregistrer d'autres scènes.");
            if (!_scenes.TryGetValue(request.SceneId, out var scene))
                return StudioRuntimeResult.Failure("Cette scène n'existe pas dans LibObs.");
            if (!_sources.TryGetValue(request.SceneId, out var sources) ||
                !sources.Values.Any(source => source.ProvidesVideo))
                return StudioRuntimeResult.Failure(
                    "La scène doit contenir au moins une source vidéo ou média.");

            var validationError = ValidateRecordingRequest(request);
            if (validationError.Length > 0) return StudioRuntimeResult.Failure(validationError);
            // Resetting the video or audio would pull the frames from under the outputs
            // already running (other recordings, a live): this one must fit what they use.
            var outputsRunning = _recordings.Count > 0 || _streams.Count > 0;
            var (runningOutputs, stopThem) = _streams.Count > 0
                ? ("du live", "Arrêtez-le")
                : ("des autres enregistrements", "Arrêtez-les");
            if (outputsRunning && !AreSameVideoSettings(_videoSettings, CreateRecordingVideoSettings(request)))
                return StudioRuntimeResult.Failure(
                    $"Les réglages vidéo ont changé depuis le début {runningOutputs}. {stopThem} avant de démarrer l'enregistrement.");
            if (outputsRunning && _audioFormat != (request.AudioSampleRate, request.AudioChannels))
                return StudioRuntimeResult.Failure(
                    $"Les réglages audio ont changé depuis le début {runningOutputs}. {stopThem} avant de démarrer l'enregistrement.");

            ObsView? view = null;
            RecordingResources? resources = null;
            try
            {
                if (!outputsRunning)
                {
                    EnsureVideoSettingsForRecording(request);
                    ResetAudioFormat(request.AudioSampleRate, request.AudioChannels);
                }

                ObsVideo? video = null;
                if (request.FollowsProgram)
                {
                    ShowOnProgram(request.SceneId, scene);
                    EnsureReplayBufferRunning(request.VideoBitrateKbps, request.AudioBitrateKbps);
                }
                else
                {
                    view = ObsView.Create();
                    using (var sceneSource = scene.Source)
                        view.SetSource(0, sceneSource);
                    video = view.Add(Obs.VideoInfo
                        ?? throw new InvalidOperationException("La vidéo LibObs n'est pas active."));
                }

                resources = request.Container == RecordingContainer.WebM
                    ? CreateWebMOutput(request, sessionId)
                    : CreateMuxerOutput(request, sessionId, video);
                session = new RecordingSession
                {
                    Id = sessionId,
                    FollowsProgram = request.FollowsProgram,
                    Container = request.Container,
                    Output = resources.Output,
                    VideoEncoder = resources.VideoEncoder,
                    AudioEncoder = resources.AudioEncoder,
                    View = view,
                    SceneId = request.SceneId
                };
            }
            catch (Exception exception)
            {
                ReleaseRecordingParts(resources?.Output, resources?.VideoEncoder, resources?.AudioEncoder, view);
                if (request.FollowsProgram) ReleaseProgramIfUnused();
                ApplyPendingVideoSettingsIfIdle();
                return StudioRuntimeResult.Failure($"Démarrage de l'enregistrement impossible : {exception.Message}");
            }

            var started = session;
            session.StateHandler = (_, args) => OnRecordingOutputStateChanged(started, args);
            session.Output.StateChanged += session.StateHandler;
            _recordings.Add(session.Id, session);
            try
            {
                session.Output.Start();
            }
            catch (Exception exception)
            {
                ReleaseRecordingSessionCore(session);
                return StudioRuntimeResult.Failure($"Démarrage de l'enregistrement impossible : {exception.Message}");
            }
        }

        try
        {
            var state = await session.Started.Task.WaitAsync(cancellationToken);
            return state.State == ObsOutputState.Started
                ? StudioRuntimeResult.Success()
                : StudioRuntimeResult.Failure(UnexpectedRecordingStopMessage(state));
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                try
                {
                    session.Output.ForceStop();
                }
                catch
                {
                }
                if (IsRegistered(session)) ReleaseRecordingSessionCore(session);
            }
            throw;
        }
    }

    public StudioRuntimeResult SwitchRecordingScene(Guid sceneId)
    {
        lock (_gate)
        {
            if (!IsAvailable) return StudioRuntimeResult.Unavailable(UnavailableMessageForOperation());
            // Nothing follows the program: StartRecordingAsync sets the program channel itself,
            // from whichever scene is active when the user hits record.
            var session = _recordings.Values.FirstOrDefault(running => running.FollowsProgram && !running.Ended);
            if (session == null) return StudioRuntimeResult.Success();
            if (session.SceneId == sceneId) return StudioRuntimeResult.Success();
            if (!_scenes.TryGetValue(sceneId, out var scene))
                return StudioRuntimeResult.Failure("Cette scène n'existe pas dans LibObs.");

            try
            {
                TransitionProgramTo(sceneId, scene);
                // Keeps the "scene in use by the recording" guard on the scene actually
                // being recorded now, so the previous one becomes deletable again.
                session.SceneId = sceneId;
                return StudioRuntimeResult.Success();
            }
            catch (Exception exception)
            {
                return StudioRuntimeResult.Failure($"Changement de scène impossible : {exception.Message}");
            }
        }
    }

    public string GetPauseUnavailableReason(Guid sessionId)
    {
        lock (_gate)
        {
            if (!_recordings.TryGetValue(sessionId, out var session)) return "";
            try
            {
                return session.Output.CanPause ? "" : PauseUnsupportedMessage(session.Container);
            }
            catch (ObjectDisposedException)
            {
                return "";
            }
        }
    }

    public StudioRuntimeResult PauseRecording(Guid sessionId) => SetRecordingPaused(sessionId, true);

    public StudioRuntimeResult ResumeRecording(Guid sessionId) => SetRecordingPaused(sessionId, false);

    private StudioRuntimeResult SetRecordingPaused(Guid sessionId, bool paused)
    {
        lock (_gate)
        {
            if (!_recordings.TryGetValue(sessionId, out var session) || session.StopRequested || session.Ended)
                return StudioRuntimeResult.Failure("Cet enregistrement n'est plus en cours.");

            try
            {
                if (session.Output.TryPause(paused)) return StudioRuntimeResult.Success();

                // libobs refuses while the encoders are still applying the previous pause or
                // resume; the output keeps its current state.
                var reason = session.Output.LastError;
                return StudioRuntimeResult.Failure(!string.IsNullOrWhiteSpace(reason)
                    ? reason
                    : paused
                        ? "La mise en pause a échoué. Réessayez dans un instant."
                        : "La reprise a échoué. Réessayez dans un instant.");
            }
            catch (NotSupportedException)
            {
                return StudioRuntimeResult.Failure(PauseUnsupportedMessage(session.Container));
            }
            catch (Exception exception)
            {
                return StudioRuntimeResult.Failure(paused
                    ? $"Mise en pause impossible : {exception.Message}"
                    : $"Reprise impossible : {exception.Message}");
            }
        }
    }

    // ffmpeg_output, used for WebM, has no pause support; ffmpeg_muxer (MP4, MKV) does.
    private static string PauseUnsupportedMessage(RecordingContainer container) =>
        container == RecordingContainer.WebM
            ? "Le format WebM ne permet pas la pause. Choisissez MP4 ou MKV dans Paramètres."
            : "L'encodeur ou le format choisi ne permet pas la pause.";

    public async Task<StudioRuntimeResult> StopRecordingAsync(CancellationToken cancellationToken)
    {
        List<Guid> sessionIds;
        lock (_gate)
        {
            sessionIds = [.. _recordings.Keys];
        }

        var results = await Task.WhenAll(sessionIds.Select(id => StopRecordingAsync(id, cancellationToken)));
        var failures = results.Where(result => !result.IsSuccess).Select(result => result.Message).ToList();
        return failures.Count == 0
            ? StudioRuntimeResult.Success()
            : StudioRuntimeResult.Failure(string.Join(Environment.NewLine, failures));
    }

    public async Task<StudioRuntimeResult> StopRecordingAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        RecordingSession session;
        lock (_gate)
        {
            if (!_recordings.TryGetValue(sessionId, out var running))
                return StudioRuntimeResult.Success();

            session = running;
            try
            {
                session.StopRequested = true;
                session.Output.Stop();
            }
            catch (Exception exception)
            {
                session.StopRequested = false;
                return StudioRuntimeResult.Failure($"Arrêt de l'enregistrement impossible : {exception.Message}");
            }
        }

        ObsOutputStateChangedEventArgs state;
        try
        {
            state = await session.Stopped.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                if (IsRegistered(session)) ReleaseRecordingSessionCore(session);
            }
            throw;
        }
        lock (_gate)
        {
            if (IsRegistered(session)) ReleaseRecordingSessionCore(session);
        }
        return state.StopCode is null or ObsOutputStopCode.Success
            ? StudioRuntimeResult.Success()
            : StudioRuntimeResult.Failure(RecordingStopMessage(state));
    }

    private bool IsRegistered(RecordingSession session) =>
        _recordings.TryGetValue(session.Id, out var registered) && ReferenceEquals(registered, session);

    private bool IsRegistered(StreamingSession session) =>
        _streams.TryGetValue(session.ProviderId, out var registered) && ReferenceEquals(registered, session);

    // Starts one live per destination, all fed by the same encoders. A destination that
    // fails (refused key, unreachable server) is reported on its own; the others go on.
    public async Task<IReadOnlyList<StreamingDestinationResult>> StartStreamingAsync(
        StreamingRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        List<StreamingSession> sessions;
        var startFailures = new Dictionary<string, StudioRuntimeResult>(StringComparer.Ordinal);

        lock (_gate)
        {
            if (!IsAvailable)
                return ForEveryDestination(request, StudioRuntimeResult.Unavailable(UnavailableMessageForOperation()));
            if (_streams.Count > 0)
                return ForEveryDestination(request, StudioRuntimeResult.Failure("Un live est déjà en cours."));
            if (!_scenes.TryGetValue(request.Scene.Id, out var scene))
                return ForEveryDestination(request,
                    StudioRuntimeResult.Failure("Cette scène n'existe pas dans LibObs."));
            if (!_sources.TryGetValue(request.Scene.Id, out var sources) ||
                !sources.Values.Any(source => source.ProvidesVideo))
                return ForEveryDestination(request, StudioRuntimeResult.Failure(
                    "La scène doit contenir au moins une source vidéo ou média."));

            var validationError = ValidateStreamingRequest(request);
            if (validationError.Length > 0)
                return ForEveryDestination(request, StudioRuntimeResult.Failure(validationError));
            // Recordings already running keep the audio they started with: the live takes it as is,
            // and the video too (any change waits for every output to stop).
            var recording = _recordings.Count > 0;
            if (recording && _audioFormat != (request.AudioSampleRate, request.AudioChannels))
                return ForEveryDestination(request, StudioRuntimeResult.Failure(
                    "Les réglages audio ont changé depuis le début de l'enregistrement. Arrêtez-le avant de lancer le live."));

            try
            {
                if (!recording) ResetAudioFormat(request.AudioSampleRate, request.AudioChannels);
                ShowOnProgram(request.Scene.Id, scene);
                EnsureReplayBufferRunning(request.VideoBitrateKbps, request.AudioBitrateKbps);
                sessions = CreateStreamingSessions(request);
            }
            catch (Exception exception)
            {
                ReleaseProgramIfUnused();
                ApplyPendingVideoSettingsIfIdle();
                return ForEveryDestination(request,
                    StudioRuntimeResult.Failure($"Démarrage du live impossible : {exception.Message}"));
            }

            // All registered before the first start: a session released early must not take
            // the shared encoders with it while the others still need them.
            _streamingSceneId = request.Scene.Id;
            foreach (var session in sessions)
            {
                var registered = session;
                session.StateHandler = (_, args) => OnStreamingOutputStateChanged(registered, args);
                session.Output.StateChanged += session.StateHandler;
                _streams.Add(session.ProviderId, session);
            }

            foreach (var session in sessions)
            {
                try
                {
                    session.Output.Start();
                }
                catch (Exception exception)
                {
                    startFailures[session.ProviderId] = StudioRuntimeResult.Failure(
                        $"Démarrage du live {session.PlatformName} impossible : {exception.Message}");
                    ReleaseStreamingSessionCore(session);
                }
            }
        }

        try
        {
            var results = new List<StreamingDestinationResult>(sessions.Count);
            foreach (var session in sessions)
            {
                if (startFailures.TryGetValue(session.ProviderId, out var failure))
                {
                    results.Add(new(session.ProviderId, failure));
                    continue;
                }

                var state = await session.Started.Task.WaitAsync(cancellationToken);
                results.Add(new(session.ProviderId, state.State == ObsOutputState.Started
                    ? StudioRuntimeResult.Success()
                    : StudioRuntimeResult.Failure(FailedStreamingStartMessage(state, session.PlatformName))));
            }
            return results;
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                foreach (var session in sessions.Where(IsRegistered))
                {
                    try
                    {
                        session.Output.ForceStop();
                    }
                    catch
                    {
                    }
                    ReleaseStreamingSessionCore(session);
                }
            }
            throw;
        }
    }

    private static IReadOnlyList<StreamingDestinationResult> ForEveryDestination(
        StreamingRequest request,
        StudioRuntimeResult result) =>
        [.. request.Destinations.Select(destination => new StreamingDestinationResult(destination.ProviderId, result))];

    public StudioRuntimeResult SwitchStreamingScene(Guid sceneId)
    {
        lock (_gate)
        {
            if (!IsAvailable) return StudioRuntimeResult.Unavailable(UnavailableMessageForOperation());
            // Every live shows the program channel: one switch moves them all.
            if (_streams.Count == 0) return StudioRuntimeResult.Success();
            if (_streamingSceneId == sceneId) return StudioRuntimeResult.Success();
            if (!_scenes.TryGetValue(sceneId, out var scene))
                return StudioRuntimeResult.Failure("Cette scène n'existe pas dans LibObs.");

            try
            {
                TransitionProgramTo(sceneId, scene);
                _streamingSceneId = sceneId;
                return StudioRuntimeResult.Success();
            }
            catch (Exception exception)
            {
                return StudioRuntimeResult.Failure($"Changement de scène du live impossible : {exception.Message}");
            }
        }
    }

    public async Task<StudioRuntimeResult> StopStreamingAsync(CancellationToken cancellationToken)
    {
        List<string> providerIds;
        lock (_gate)
        {
            providerIds = [.. _streams.Keys];
        }

        var results = await Task.WhenAll(providerIds.Select(id => StopStreamingAsync(id, cancellationToken)));
        var failures = results.Where(result => !result.IsSuccess).Select(result => result.Message).ToList();
        return failures.Count == 0
            ? StudioRuntimeResult.Success()
            : StudioRuntimeResult.Failure(string.Join(Environment.NewLine, failures));
    }

    public async Task<StudioRuntimeResult> StopStreamingAsync(string providerId, CancellationToken cancellationToken)
    {
        StreamingSession session;
        lock (_gate)
        {
            if (!_streams.TryGetValue(providerId, out var running))
                return StudioRuntimeResult.Success();
            // Already ended on its own and reported then; only its release is left.
            if (running.Ended)
            {
                ReleaseStreamingSessionCore(running);
                return StudioRuntimeResult.Success();
            }

            session = running;
            try
            {
                session.StopRequested = true;
                session.Output.Stop();
            }
            catch (Exception exception)
            {
                session.StopRequested = false;
                return StudioRuntimeResult.Failure($"Arrêt du live {session.PlatformName} impossible : {exception.Message}");
            }
        }

        ObsOutputStateChangedEventArgs state;
        try
        {
            state = await session.Stopped.Task.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            lock (_gate)
            {
                if (IsRegistered(session))
                {
                    try
                    {
                        session.Output.ForceStop();
                    }
                    catch
                    {
                    }
                    ReleaseStreamingSessionCore(session);
                }
            }
            throw;
        }

        lock (_gate)
        {
            if (IsRegistered(session)) ReleaseStreamingSessionCore(session);
        }
        return state.StopCode is null or ObsOutputStopCode.Success
            ? StudioRuntimeResult.Success()
            : StudioRuntimeResult.Failure(StreamingStopMessage(state, session.PlatformName));
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            if (_settingsService != null)
                _settingsService.SettingsSaved -= OnSettingsSaved;
            _pendingZoomTimer?.Dispose();
            _pendingZoomTimer = null;

            var recordings = _recordings.Values.ToList();
            var streams = _streams.Values.ToList();
            foreach (var output in recordings.Select(session => session.Output)
                         .Concat(streams.Select(session => session.Output)))
            {
                try
                {
                    output.ForceStop();
                }
                catch
                {
                }
            }

            foreach (var session in recordings)
                ReleaseRecordingSessionCore(session);
            foreach (var session in streams)
                ReleaseStreamingSessionCore(session);
            ReleaseReplayBuffer();
            DisposeAllPreviewSessions();

            foreach (var sceneSources in _sources.Values)
            {
                foreach (var nativeSource in sceneSources.Values)
                    DisposeNativeSource(nativeSource);
            }
            _sources.Clear();

            foreach (var scene in _scenes.Values)
                scene.Dispose();
            _scenes.Clear();

            if (_initialized)
            {
                // Previews are closed: their badge textures go before the graphics context holding them.
                try
                {
                    ObsPreviewGraphics.ReleaseTextures();
                }
                catch
                {
                }

                AppLog.Info("libobs shutting down");
                Obs.Shutdown();
                _initialized = false;
                AppLog.Info("libobs shut down");
            }
        }
    }

    // Start of a live or recording: the scene shows at once, with no animation. An output
    // joining one already on the program shares its channel instead of resetting it.
    private void ShowOnProgram(Guid sceneId, ObsScene scene)
    {
        if (_programTransition != null)
        {
            TransitionProgramTo(sceneId, scene);
            return;
        }

        using var sceneSource = scene.Source;
        ReplaceProgramTransition(sceneSource);
        _programSceneId = sceneId;
    }

    // Scene change during a live or recording: the selected transition animates it. If it has
    // changed since, the new one picks up the displayed scene before starting.
    private void TransitionProgramTo(Guid sceneId, ObsScene scene)
    {
        // A live and a program recording both follow the active scene: the second switch must
        // not restart, or cut short, the transition the first one started.
        if (_programTransition != null && _programSceneId == sceneId) return;

        if (_programTransition == null || _programTransitionKind != _transition.Kind)
        {
            using var shown = _programTransition?.ActiveSource;
            ReplaceProgramTransition(shown);
        }

        using var sceneSource = scene.Source;
        // libobs refuses to start towards the scene already shown: it is there, nothing to animate.
        if (!_transition.IsAnimated || !_programTransition!.Start(sceneSource, _transition.DurationMs))
            _programTransition!.Set(sceneSource);
        _programSceneId = sceneId;
    }

    private void ReplaceProgramTransition(ObsSource? shown)
    {
        var next = CreateProgramTransition(_transition.Kind);
        try
        {
            next.Set(shown);
            using var nextSource = next.Source;
            Obs.SetOutputSource(0, nextSource);
            // The buffer records what channel 0 shows, whatever transition carries it.
            _replayBuffer?.View.SetSource(0, nextSource);
        }
        catch
        {
            next.Dispose();
            throw;
        }

        var previous = _programTransition;
        _programTransition = next;
        _programTransitionKind = _transition.Kind;
        previous?.Dispose();
    }

    private ObsTransition CreateProgramTransition(SceneTransitionKind kind)
    {
        const string name = "Castor - transition programme";
        var transition = kind switch
        {
            SceneTransitionKind.Fade => ObsTransition.CreateFade(name),
            SceneTransitionKind.FadeToBlack => ObsTransition.CreateFadeToColor(
                name, new ObsFadeToColorTransitionSettings { Color = 0xFF000000 }),
            SceneTransitionKind.Swipe => ObsTransition.CreateSwipe(name, new ObsSwipeTransitionSettings()),
            SceneTransitionKind.Slide => ObsTransition.CreateSlide(name, new ObsSlideTransitionSettings()),
            _ => ObsTransition.CreateCut(name)
        };

        try
        {
            // Scenes are canvas-sized: so is the transition, or it would reframe them.
            transition.SetSize(_videoSettings?.BaseWidth ?? 1920, _videoSettings?.BaseHeight ?? 1080);
            return transition;
        }
        catch
        {
            transition.Dispose();
            throw;
        }
    }

    // The channel goes with the last output on it: a live and a program recording each leave
    // it to the other.
    private void ReleaseProgramIfUnused()
    {
        if (_streams.Count > 0 || _recordings.Values.Any(running => running.FollowsProgram)) return;
        ReleaseProgramTransition();
    }

    private void ReleaseProgramTransition()
    {
        ReleaseReplayBuffer();
        try
        {
            if (_initialized) Obs.SetOutputSource(0, null);
        }
        catch
        {
        }

        var transition = _programTransition;
        _programTransition = null;
        _programSceneId = null;
        try
        {
            transition?.Dispose();
        }
        catch
        {
        }
    }

    public bool IsReplayBufferActive
    {
        get
        {
            lock (_gate)
            {
                return _replayBuffer?.IsActive == true;
            }
        }
    }

    public async Task<ReplayClipResult> SaveReplayClipAsync(CancellationToken cancellationToken)
    {
        var completion = new TaskCompletionSource<ReplayClipResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (!IsAvailable) return ReplayClipResult.Unavailable(UnavailableMessageForOperation());
            var buffer = _replayBuffer;
            if (buffer == null || buffer.Ended)
                return ReplayClipResult.Failure(
                    "Le replay n'est disponible que pendant un live ou un enregistrement de la scène active.");
            if (!buffer.HasStarted)
                return ReplayClipResult.Failure("Le replay démarre. Réessayez dans un instant.");

            if (buffer.InFlight != null)
            {
                buffer.Queued.Add(completion);
            }
            else
            {
                var failure = StartReplayClipSave(buffer, [completion]);
                if (failure != null) return failure;
            }
        }

        try
        {
            return await completion.Task.WaitAsync(ReplayClipSaveTimeout, cancellationToken);
        }
        catch (TimeoutException)
        {
            AbandonReplayClipSave(completion, giveUpOnFile: true);
            return ReplayClipResult.Failure("Le clip n'a pas été enregistré à temps. Réessayez.");
        }
        catch (OperationCanceledException)
        {
            AbandonReplayClipSave(completion, giveUpOnFile: false);
            throw;
        }
    }

    // Under _gate, with no save in flight. Returns why libobs refused the save, or null once it
    // writes the clip.
    private static ReplayClipResult? StartReplayClipSave(
        ReplayBufferSession buffer,
        IEnumerable<TaskCompletionSource<ReplayClipResult>> waiters)
    {
        try
        {
            Directory.CreateDirectory(buffer.Directory);
            var path = ReplayClipPath.Create(buffer.Directory, DateTime.Now, buffer.IssuedPaths);
            // libobs expands this name when it writes the clip, and overwrites a file of the same
            // name: each save gets its own.
            using var settings = new ObsData();
            settings.SetString("format", Path.GetFileNameWithoutExtension(path));
            buffer.Output.Update(settings);
            if (!buffer.Output.TrySaveReplay())
                return ReplayClipResult.Failure("Le replay est en pause : le clip n'a pas pu être enregistré.");

            buffer.IssuedPaths.Add(path);
            buffer.InFlight = new ReplayClipSave(path, waiters);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ReplayClipResult.Failure($"Le dossier des replays n'est pas accessible : {exception.Message}");
        }
        catch (Exception exception)
        {
            return ReplayClipResult.Failure($"Enregistrement du clip impossible : {exception.Message}");
        }
    }

    // Under _gate, once the save in flight is over: the saves queued behind it go into one clip.
    private static void StartQueuedReplayClipSave(ReplayBufferSession buffer)
    {
        if (buffer.InFlight != null || buffer.Queued.Count == 0) return;
        List<TaskCompletionSource<ReplayClipResult>> waiters = [.. buffer.Queued];
        buffer.Queued.Clear();
        var failure = StartReplayClipSave(buffer, waiters);
        if (failure == null) return;
        foreach (var waiter in waiters)
            waiter.TrySetResult(failure);
    }

    // A caller that stops waiting. A timed-out save in flight is given up so that the next ones
    // can go: libobs never wrote it.
    private void AbandonReplayClipSave(TaskCompletionSource<ReplayClipResult> completion, bool giveUpOnFile)
    {
        lock (_gate)
        {
            var buffer = _replayBuffer;
            if (buffer == null) return;
            if (buffer.Queued.Remove(completion)) return;

            var save = buffer.InFlight;
            if (save == null || !save.Waiters.Remove(completion) || !giveUpOnFile) return;
            buffer.InFlight = null;
            foreach (var waiter in save.Waiters)
                waiter.TrySetResult(ReplayClipResult.Failure("Le clip n'a pas été enregistré à temps. Réessayez."));
            StartQueuedReplayClipSave(buffer);
        }
    }

    // Under _gate, once the program channel shows its scene. A buffer that cannot start leaves
    // the live or the recording running: only the replays are lost, and the reason is reported.
    private void EnsureReplayBufferRunning(int videoBitrateKbps, int audioBitrateKbps)
    {
        if (_replayBuffer != null || _programTransition == null) return;

        ObsView? view = null;
        ObsEncoder? videoEncoder = null;
        ObsEncoder? audioEncoder = null;
        ObsOutput? output = null;
        try
        {
            var settings = _settingsService?.Load() ?? new ApplicationSettings();
            var directory = ReplayClipPath.ResolveDirectory(settings.OutputPath);

            // Channel 0 only: the replays aired on the other channels never end up in a clip.
            view = ObsView.Create();
            using (var programSource = _programTransition.Source)
                view.SetSource(0, programSource);
            var video = view.Add(Obs.VideoInfo
                ?? throw new InvalidOperationException("La vidéo LibObs n'est pas active."));

            // Encoders of its own: pausing a recording pauses its encoders, not these ones.
            using var videoSettings = new ObsData();
            videoSettings.SetString(ObsKnownSettings.Encoder.RateControl, "CBR");
            videoSettings.SetInt(ObsKnownSettings.Encoder.Bitrate, videoBitrateKbps);
            // A clip starts on a keyframe: one per second keeps it close to the buffer duration.
            videoSettings.SetInt(ObsKnownSettings.Encoder.KeyframeIntervalSeconds, 1);
            videoSettings.SetString(ObsKnownSettings.Encoder.Preset, "veryfast");
            videoEncoder = ObsEncoder.CreateVideo(ObsKnownIds.Encoders.X264, "castor-replay-video", videoSettings);
            videoEncoder.SetVideo(video);

            using var audioSettings = new ObsData();
            audioSettings.SetInt(ObsKnownSettings.Encoder.Bitrate, audioBitrateKbps);
            audioEncoder = ObsEncoder.CreateAudio(ObsKnownIds.Encoders.FfmpegAac, "castor-replay-audio", settings: audioSettings);
            audioEncoder.AttachToAudio();

            output = ObsOutput.CreateReplayBuffer("castor-replay-buffer", new ObsReplayBufferSettings
            {
                Directory = directory,
                FilenameFormat = "Castor_Replay",
                Extension = ReplayClipPath.Extension,
                AllowSpaces = false,
                MaxDuration = TimeSpan.FromSeconds(Math.Clamp(settings.ReplayBufferSeconds, 1, MaxReplayBufferSeconds)),
                MaxSizeMegabytes = ReplayBufferMaxSizeMegabytes
            });
            output.SetVideoEncoder(videoEncoder);
            output.SetAudioEncoder(audioEncoder);

            var buffer = new ReplayBufferSession
            {
                Output = output,
                View = view,
                VideoEncoder = videoEncoder,
                AudioEncoder = audioEncoder,
                Directory = directory
            };
            buffer.StateHandler = (_, args) => OnReplayBufferStateChanged(buffer, args);
            buffer.SavedHandler = (_, args) => OnReplayClipSaved(buffer, args);
            output.StateChanged += buffer.StateHandler;
            output.ReplaySaved += buffer.SavedHandler;
            _replayBuffer = buffer;
            output.Start();
        }
        catch (Exception exception)
        {
            if (_replayBuffer != null) ReleaseReplayBuffer(notify: false);
            else ReleaseReplayParts(output, videoEncoder, audioEncoder, view);
            AppLog.Error("Replay buffer start failed", exception);
            RaiseReplayBufferStateLater(new ReplayBufferStateChangedEventArgs(false,
                $"Le replay n'a pas pu démarrer : {exception.Message}"));
        }
    }

    // Under _gate, when the program channel goes: the buffer goes with the last output on it.
    private void ReleaseReplayBuffer(string message = "", bool notify = true)
    {
        var buffer = _replayBuffer;
        if (buffer == null) return;
        _replayBuffer = null;
        buffer.Ended = true;
        if (buffer.StateHandler != null) buffer.Output.StateChanged -= buffer.StateHandler;
        if (buffer.SavedHandler != null) buffer.Output.ReplaySaved -= buffer.SavedHandler;
        try
        {
            // Nothing to flush: the buffer only holds packets in memory.
            buffer.Output.ForceStop();
        }
        catch
        {
        }

        // Destroying the output waits for a clip being written: past this point, a clip file on
        // disk is complete.
        ReleaseReplayParts(buffer.Output, buffer.VideoEncoder, buffer.AudioEncoder, buffer.View);
        var savedPaths = SettlePendingClips(buffer);
        if (buffer.HasStarted) AppLog.Info("Replay buffer stopped");

        if (notify && (buffer.HasStarted || message.Length > 0))
            RaiseReplayBufferStateLater(new ReplayBufferStateChangedEventArgs(false, message));
        foreach (var path in savedPaths)
            RaiseReplayClipSavedLater(new ReplayClipSavedEventArgs(path));
    }

    // Teardown order documented by LibObs: output, encoders, then the view's video mix.
    private static void ReleaseReplayParts(ObsOutput? output, ObsEncoder? videoEncoder, ObsEncoder? audioEncoder, ObsView? view)
    {
        DisposeQuietly(output);
        DisposeQuietly(audioEncoder);
        DisposeQuietly(videoEncoder);
        DisposeQuietly(view);
    }

    // The buffer is gone: the save in flight succeeds if libobs wrote its file, the queued ones
    // fail. Returns the clip file written, whose "clip saved" signal was lost with the output.
    private static List<string> SettlePendingClips(ReplayBufferSession buffer)
    {
        var savedPaths = new List<string>();
        List<TaskCompletionSource<ReplayClipResult>> lost = [.. buffer.Queued];
        buffer.Queued.Clear();
        if (buffer.InFlight is { } save)
        {
            buffer.InFlight = null;
            if (File.Exists(save.Path))
            {
                savedPaths.Add(save.Path);
                foreach (var waiter in save.Waiters)
                    waiter.TrySetResult(ReplayClipResult.Success(save.Path));
            }
            else
            {
                lost.AddRange(save.Waiters);
            }
        }

        if (lost.Count == 0) return savedPaths;
        var stopped = ReplayClipResult.Failure("Le replay s'est arrêté avant l'enregistrement du clip.");
        foreach (var waiter in lost)
            waiter.TrySetResult(stopped);
        return savedPaths;
    }

    private void OnReplayBufferStateChanged(ReplayBufferSession buffer, ObsOutputStateChangedEventArgs args)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_replayBuffer, buffer) || buffer.Ended) return;

            if (args.State == ObsOutputState.Started)
            {
                buffer.HasStarted = true;
            }
            else if (args.State == ObsOutputState.Stopped)
            {
                // Only its release stops the buffer: anything else is an encoder or muxer failure.
                // The outputs on the program go on without replays.
                buffer.Ended = true;
                LogOutputState("Replay buffer", args, unexpectedlyStopped: true);
                var message = string.IsNullOrWhiteSpace(args.Error)
                    ? "Le replay s'est arrêté de lui-même, sans que LibObs en donne la raison."
                    : $"Le replay s'est arrêté : {args.Error}";
                _ = ReleaseStoppedReplayBufferAsync(buffer, message);
                return;
            }
            else
            {
                return;
            }
        }

        LogOutputState("Replay buffer", args, unexpectedlyStopped: false);
        ReplayBufferStateChanged?.Invoke(this, new ReplayBufferStateChangedEventArgs(true));
    }

    private async Task ReleaseStoppedReplayBufferAsync(ReplayBufferSession buffer, string message)
    {
        // Same as recordings: the stop signal may come before the output's stop callback ends.
        await Task.Delay(100);
        lock (_gate)
        {
            if (ReferenceEquals(_replayBuffer, buffer)) ReleaseReplayBuffer(message);
        }
    }

    private void OnReplayClipSaved(ReplayBufferSession buffer, ObsReplaySavedEventArgs args)
    {
        ReplayClipSave save;
        lock (_gate)
        {
            // A released buffer settled its saves itself; a timed-out one was given up.
            if (!ReferenceEquals(_replayBuffer, buffer) || buffer.InFlight == null) return;
            // One save at a time: this signal is the one in flight, whose path is known.
            save = buffer.InFlight;
            buffer.InFlight = null;
            StartQueuedReplayClipSave(buffer);
        }

        AppLog.Info($"Replay clip saved: {save.Path}");
        // libobs reports no path when the next clip is already being written, which one save
        // at a time rules out; another path would mean it did not use the name it was given.
        if (args.Path != null && !ReplayClipPath.IsSame(args.Path, save.Path))
            AppLog.Warning($"Replay clip written to {args.Path} instead of {save.Path}");
        foreach (var waiter in save.Waiters)
            waiter.TrySetResult(ReplayClipResult.Success(save.Path));
        ReplayClipSaved?.Invoke(this, new ReplayClipSavedEventArgs(save.Path));
    }

    // From under _gate: the handlers run on their own, like the libobs signals.
    private void RaiseReplayBufferStateLater(ReplayBufferStateChangedEventArgs args) =>
        _ = Task.Run(() => RaiseQuietly(() => ReplayBufferStateChanged?.Invoke(this, args)));

    private void RaiseReplayClipSavedLater(ReplayClipSavedEventArgs args) =>
        _ = Task.Run(() => RaiseQuietly(() => ReplayClipSaved?.Invoke(this, args)));

    private static void RaiseQuietly(Action raise)
    {
        try
        {
            raise();
        }
        catch (Exception exception)
        {
            AppLog.Error("Replay event handler failed", exception);
        }
    }

    private static TaskCompletionSource<ObsOutputStateChangedEventArgs> NewOutputSignal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static string ValidateRecordingRequest(RecordingRequest request)
    {
        if (request.SceneId == Guid.Empty) return "L'identifiant de la scène est obligatoire.";
        if (string.IsNullOrWhiteSpace(request.OutputPath) || !Path.IsPathFullyQualified(request.OutputPath))
            return "Le chemin du fichier de sortie doit être absolu.";
        if (request.Fps <= 0 || request.VideoBitrateKbps <= 0 || request.AudioBitrateKbps <= 0)
            return "Les débits et le nombre d'images par seconde doivent être supérieurs à zéro.";
        if (request.AudioSampleRate <= 0 || request.AudioChannels is < 1 or > 2)
            return "La configuration audio doit être mono ou stéréo avec une fréquence valide.";
        if (request.BaseWidth <= 0 || request.BaseHeight <= 0 || request.OutputWidth <= 0 || request.OutputHeight <= 0)
            return "Les résolutions vidéo doivent être supérieures à zéro.";
        return "";
    }

    private void EnsureVideoSettingsForRecording(RecordingRequest request)
    {
        var desired = CreateRecordingVideoSettings(request);

        if (AreSameVideoSettings(_videoSettings, desired)) return;

        DisposeAllPreviewSessions();
        Obs.ResetVideo(desired);
        _videoSettings = desired;
        PreviewResetRequested?.Invoke(this, EventArgs.Empty);
    }

    internal static ObsVideoSettings CreateRecordingVideoSettings(RecordingRequest request) =>
        new()
        {
            FpsNumerator = (uint)request.Fps,
            BaseWidth = (uint)request.BaseWidth,
            BaseHeight = (uint)request.BaseHeight,
            OutputWidth = (uint)request.OutputWidth,
            OutputHeight = (uint)request.OutputHeight,
            OutputFormat = ObsVideoFormat.Nv12,
            ColorSpace = ObsVideoColorSpace.Rec709,
            Range = ObsVideoRange.Partial,
            ScaleType = ObsScaleType.Bicubic
        };

    // Only while no output runs: libobs refuses to reset audio under an active one.
    private void ResetAudioFormat(int sampleRate, int channels)
    {
        Obs.ResetAudio(new ObsAudioSettings
        {
            SamplesPerSecond = (uint)sampleRate,
            Speakers = channels == 1 ? ObsSpeakerLayout.Mono : ObsSpeakerLayout.Stereo
        });
        _audioFormat = (sampleRate, channels);
    }

    // video: the scene's own mix for a dedicated session, null for the program (main mix).
    private static RecordingResources CreateMuxerOutput(RecordingRequest request, Guid sessionId, ObsVideo? video)
    {
        ObsEncoder? videoEncoder = null;
        ObsEncoder? audioEncoder = null;
        ObsOutput? output = null;
        try
        {
            using var videoSettings = new ObsData();
            videoSettings.SetString(ObsKnownSettings.Encoder.RateControl, "CBR");
            videoSettings.SetInt(ObsKnownSettings.Encoder.Bitrate, request.VideoBitrateKbps);
            videoSettings.SetInt(ObsKnownSettings.Encoder.KeyframeIntervalSeconds, 2);
            videoSettings.SetString(ObsKnownSettings.Encoder.Preset, "veryfast");
            try
            {
                videoEncoder = ObsEncoder.CreateVideo(ObsKnownIds.Encoders.X264, $"castor-record-video-{sessionId:N}", videoSettings);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"l'encodeur vidéo n'a pas pu être créé, la machine en fait peut-être déjà tourner trop ({exception.Message})",
                    exception);
            }
            if (video == null) videoEncoder.AttachToVideo();
            else videoEncoder.SetVideo(video);

            // Views mix no audio: every session records the global mix.
            using var audioSettings = new ObsData();
            audioSettings.SetInt(ObsKnownSettings.Encoder.Bitrate, request.AudioBitrateKbps);
            audioEncoder = ObsEncoder.CreateAudio(ObsKnownIds.Encoders.FfmpegAac, $"castor-record-audio-{sessionId:N}", settings: audioSettings);
            audioEncoder.AttachToAudio();

            using var outputSettings = new ObsData();
            outputSettings.SetString(ObsKnownSettings.Output.Path, request.OutputPath);
            outputSettings.SetString(ObsKnownSettings.Output.MuxerSettings, "");
            output = ObsOutput.Create(ObsKnownIds.Outputs.FfmpegMuxer, $"castor-record-output-{sessionId:N}", outputSettings);
            output.SetVideoEncoder(videoEncoder);
            output.SetAudioEncoder(audioEncoder);
            return new(output, videoEncoder, audioEncoder);
        }
        catch
        {
            output?.Dispose();
            audioEncoder?.Dispose();
            videoEncoder?.Dispose();
            throw;
        }
    }

    private static RecordingResources CreateWebMOutput(RecordingRequest request, Guid sessionId)
    {
        using var settings = new ObsData();
        settings.SetString("url", request.OutputPath);
        settings.SetString("format_name", "webm");
        settings.SetString("format_mime_type", "video/webm");
        settings.SetString(ObsKnownSettings.Output.MuxerSettings, "");
        settings.SetInt("video_bitrate", request.VideoBitrateKbps);
        settings.SetInt("audio_bitrate", request.AudioBitrateKbps);
        settings.SetInt("gop_size", request.Fps * 2);
        settings.SetString("video_encoder", LibVpxVp9EncoderName);
        settings.SetString("audio_encoder", LibOpusEncoderName);
        settings.SetInt("scale_width", request.OutputWidth);
        settings.SetInt("scale_height", request.OutputHeight);
        ObsOutput? output = null;
        try
        {
            output = ObsOutput.Create(FfmpegOutputId, $"castor-record-output-{sessionId:N}", settings);
            // A raw ffmpeg output only creates its audio tracks for the requested mixes.
            output.Mixers = 1;
            return new(output, null, null);
        }
        catch
        {
            output?.Dispose();
            throw;
        }
    }

    internal static string ValidateStreamingRequest(StreamingRequest request)
    {
        if (request.Scene.Id == Guid.Empty) return "L'identifiant de la scène est obligatoire.";
        if (request.Destinations.Count == 0) return "Choisissez au moins une plateforme pour le live.";
        // Lives are keyed by platform: a second one would have nothing to tell it apart.
        if (request.Destinations.DistinctBy(destination => destination.ProviderId, StringComparer.Ordinal).Count()
            != request.Destinations.Count)
            return "Une plateforme ne peut recevoir qu'un seul live à la fois.";
        foreach (var destination in request.Destinations)
        {
            if (string.IsNullOrWhiteSpace(destination.StreamKey))
                return $"La clé de stream {destination.DisplayName} est obligatoire.";
            // Only Twitch picks its ingest server itself; the others must say where to push.
            if (!destination.UsesPlatformServer && !RtmpStreamUrl.IsValid(destination.Server))
                return $"L'adresse du serveur {destination.DisplayName} est invalide.";
        }
        if (request.Fps <= 0 || request.VideoBitrateKbps <= 0 || request.AudioBitrateKbps <= 0)
            return "Les débits et le nombre d'images par seconde doivent être supérieurs à zéro.";
        if (request.AudioSampleRate <= 0 || request.AudioChannels is < 1 or > 2)
            return "La configuration audio doit être mono ou stéréo avec une fréquence valide.";
        return "";
    }

    // Twitch keeps the OBS service catalog, which picks the closest ingest server ("auto").
    // Every other platform hands Castor its own ingest address, pushed as a custom RTMP server.
    private static ObsService CreateStreamingService(StreamingDestination destination)
    {
        using var serviceSettings = new ObsData();
        if (destination.UsesPlatformServer)
        {
            serviceSettings.SetString(ObsKnownSettings.Service.ServiceName, destination.DisplayName);
            serviceSettings.SetString(ObsKnownSettings.Service.Server, "auto");
            serviceSettings.SetString(ObsKnownSettings.Service.StreamKey, destination.StreamKey);
            return ObsService.Create(
                ObsKnownIds.Services.CommonRtmp,
                $"castor-{destination.ProviderId}-service",
                serviceSettings);
        }

        serviceSettings.SetString(ObsKnownSettings.Service.Server, destination.Server.Trim());
        serviceSettings.SetString(ObsKnownSettings.Service.StreamKey, destination.StreamKey);
        return ObsService.Create(
            ObsKnownIds.Services.CustomRtmp,
            $"castor-{destination.ProviderId}-service",
            serviceSettings);
    }

    // Builds the shared encoders and one RTMP output per destination, none started yet.
    // On failure nothing is left behind.
    private List<StreamingSession> CreateStreamingSessions(StreamingRequest request)
    {
        var services = new List<(StreamingDestination Destination, ObsService Service)>();
        var sessions = new List<StreamingSession>();
        try
        {
            foreach (var destination in request.Destinations)
                services.Add((destination, CreateStreamingService(destination)));

            using var videoSettings = new ObsData();
            videoSettings.SetString(ObsKnownSettings.Encoder.RateControl, "CBR");
            videoSettings.SetInt(ObsKnownSettings.Encoder.Bitrate, request.VideoBitrateKbps);
            videoSettings.SetInt(ObsKnownSettings.Encoder.KeyframeIntervalSeconds, 2);
            videoSettings.SetString(ObsKnownSettings.Encoder.Preset, "veryfast");

            using var audioSettings = new ObsData();
            audioSettings.SetInt(ObsKnownSettings.Encoder.Bitrate, request.AudioBitrateKbps);
            // Each platform caps the settings in turn (Twitch's maximum bitrate, for one), so
            // the single encode suits every platform at once.
            foreach (var (_, service) in services)
                service.ApplyEncoderSettings(videoSettings, audioSettings);

            _streamingVideoEncoder = ObsEncoder.CreateVideo(
                ObsKnownIds.Encoders.X264,
                "castor-stream-video",
                videoSettings);
            _streamingVideoEncoder.AttachToVideo();
            _streamingAudioEncoder = ObsEncoder.CreateAudio(
                ObsKnownIds.Encoders.FfmpegAac,
                "castor-stream-audio",
                settings: audioSettings);
            _streamingAudioEncoder.AttachToAudio();

            foreach (var (destination, service) in services)
            {
                using var outputSettings = new ObsData();
                var output = ObsOutput.Create(
                    ObsKnownIds.Outputs.Rtmp,
                    $"castor-{destination.ProviderId}-output",
                    outputSettings);
                sessions.Add(new StreamingSession
                {
                    Output = output,
                    Service = service,
                    ProviderId = destination.ProviderId,
                    PlatformName = destination.DisplayName
                });
                output.SetService(service);
                output.SetVideoEncoder(_streamingVideoEncoder);
                output.SetAudioEncoder(_streamingAudioEncoder);
            }
            return sessions;
        }
        catch
        {
            foreach (var session in sessions)
                DisposeQuietly(session.Output);
            ReleaseStreamingEncoders();
            foreach (var (_, service) in services)
                DisposeQuietly(service);
            throw;
        }
    }

    private void ReleaseStreamingEncoders()
    {
        DisposeQuietly(_streamingAudioEncoder);
        DisposeQuietly(_streamingVideoEncoder);
        _streamingAudioEncoder = null;
        _streamingVideoEncoder = null;
    }

    // Teardown runs whatever state libobs left the object in: a failed release must not stop
    // the next one.
    private static void DisposeQuietly(IDisposable? disposable)
    {
        try
        {
            disposable?.Dispose();
        }
        catch
        {
        }
    }

    private void OnRecordingOutputStateChanged(RecordingSession session, ObsOutputStateChangedEventArgs args)
    {
        var settleStart = false;
        var settleStop = false;
        RecordingStateChangedEventArgs? notification = null;
        var unexpectedlyStopped = false;

        lock (_gate)
        {
            if (!IsRegistered(session)) return;
            // Each signal reaches us on a thread-pool item of its own, so a "start" can land
            // after the "stop" that ended the output: it must not bring the session back.
            if (session.Ended) return;

            if (args.State == ObsOutputState.Started)
            {
                settleStart = true;
                notification = new RecordingStateChangedEventArgs(session.Id, RecordingState.Recording);
            }
            else if (args.State == ObsOutputState.Paused)
            {
                notification = new RecordingStateChangedEventArgs(session.Id, RecordingState.Paused);
            }
            else if (args.State == ObsOutputState.Unpaused)
            {
                notification = new RecordingStateChangedEventArgs(session.Id, RecordingState.Recording);
            }
            else if (args.State == ObsOutputState.Stopping)
            {
                notification = new RecordingStateChangedEventArgs(session.Id, RecordingState.Stopping);
            }
            else if (args.State == ObsOutputState.Stopped)
            {
                settleStart = true;
                settleStop = true;
                session.Ended = true;
                unexpectedlyStopped = !session.StopRequested;
                notification = new RecordingStateChangedEventArgs(session.Id, RecordingState.Idle,
                    unexpectedlyStopped ? UnexpectedRecordingStopMessage(args) : RecordingStopMessage(args));
            }
        }

        if (notification != null) LogOutputState($"Recording {session.Id:N}", args, unexpectedlyStopped);
        if (settleStart) session.Started.TrySetResult(args);
        if (settleStop) session.Stopped.TrySetResult(args);
        if (notification != null) StateChanged?.Invoke(this, notification);
        if (unexpectedlyStopped) _ = ReleaseUnexpectedlyStoppedSessionAsync(session);
    }

    private async Task ReleaseUnexpectedlyStoppedSessionAsync(RecordingSession session)
    {
        // ffmpeg_output emits its stop signal before its plugin stop callback has
        // necessarily finished writing the trailer.
        await Task.Delay(100);
        lock (_gate)
        {
            if (IsRegistered(session)) ReleaseRecordingSessionCore(session);
        }
    }

    // Teardown order documented by LibObs: output, encoders, then the view's video mix.
    private void ReleaseRecordingSessionCore(RecordingSession session)
    {
        _recordings.Remove(session.Id);
        if (session.StateHandler != null) session.Output.StateChanged -= session.StateHandler;
        if (session.FollowsProgram) ReleaseProgramIfUnused();
        ReleaseRecordingParts(session.Output, session.VideoEncoder, session.AudioEncoder, session.View);
        ApplyPendingVideoSettingsIfIdle();
    }

    private static void ReleaseRecordingParts(ObsOutput? output, ObsEncoder? videoEncoder, ObsEncoder? audioEncoder, ObsView? view)
    {
        DisposeQuietly(output);
        DisposeQuietly(audioEncoder);
        DisposeQuietly(videoEncoder);
        DisposeQuietly(view);
    }

    // Video settings saved while something was on air wait for the last output to go.
    private void ApplyPendingVideoSettingsIfIdle()
    {
        if (!_disposed && _recordings.Count == 0 && _streams.Count == 0 && _pendingVideoSettings != null)
            ApplyVideoSettingsCore(_pendingVideoSettings);
    }

    private void OnStreamingOutputStateChanged(StreamingSession session, ObsOutputStateChangedEventArgs args)
    {
        var settleStart = false;
        var settleStop = false;
        StreamingStateChangedEventArgs? notification = null;
        var unexpectedlyStopped = false;

        lock (_gate)
        {
            if (!IsRegistered(session)) return;
            // Same as recordings: a late "start" must not bring an ended live back.
            if (session.Ended) return;

            if (args.State == ObsOutputState.Started)
            {
                settleStart = true;
                notification = new StreamingStateChangedEventArgs(session.ProviderId, true);
            }
            else if (args.State == ObsOutputState.Stopped)
            {
                settleStart = true;
                settleStop = true;
                session.Ended = true;
                unexpectedlyStopped = !session.StopRequested;
                notification = new StreamingStateChangedEventArgs(session.ProviderId, false,
                    StreamingStopMessage(args, session.PlatformName));
                // The scene stays in use while any live still shows it.
                if (_streams.Values.All(running => running.Ended)) _streamingSceneId = null;
            }
        }

        if (notification != null) LogOutputState($"Live {session.PlatformName}", args, unexpectedlyStopped);
        if (settleStart) session.Started.TrySetResult(args);
        if (settleStop) session.Stopped.TrySetResult(args);
        if (notification != null) StreamingStateChanged?.Invoke(this, notification);
        if (unexpectedlyStopped) _ = ReleaseUnexpectedlyStoppedStreamAsync(session);
    }

    private async Task ReleaseUnexpectedlyStoppedStreamAsync(StreamingSession session)
    {
        await Task.Delay(100);
        lock (_gate)
        {
            if (IsRegistered(session)) ReleaseStreamingSessionCore(session);
        }
    }

    // Teardown order documented by LibObs: output, then encoders. The encoders belong to every
    // live, so they go with the last; the program channel also waits for a program recording.
    private void ReleaseStreamingSessionCore(StreamingSession session)
    {
        _streams.Remove(session.ProviderId);
        if (session.StateHandler != null) session.Output.StateChanged -= session.StateHandler;
        DisposeQuietly(session.Output);
        DisposeQuietly(session.Service);
        if (_streams.Count > 0) return;

        ReleaseStreamingEncoders();
        _streamingSceneId = null;
        ReleaseProgramIfUnused();
        ApplyPendingVideoSettingsIfIdle();
    }

    // Starts and stops land in the log, with libobs' own code and error: a beta tester's
    // "my live cut out" is otherwise left with nothing to go on.
    private static void LogOutputState(string output, ObsOutputStateChangedEventArgs args, bool unexpectedlyStopped)
    {
        if (args.State == ObsOutputState.Started)
        {
            AppLog.Info($"{output} started");
            return;
        }

        if (args.State != ObsOutputState.Stopped) return;
        var details = $"code {args.StopCode?.ToString() ?? "none"}"
            + (string.IsNullOrWhiteSpace(args.Error) ? "" : $", error: {args.Error}");
        if (unexpectedlyStopped) AppLog.Error($"{output} stopped on its own ({details})");
        else AppLog.Info($"{output} stopped ({details})");
    }

    private static string RecordingStopMessage(ObsOutputStateChangedEventArgs state)
    {
        if (!string.IsNullOrWhiteSpace(state.Error)) return state.Error;
        return state.StopCode switch
        {
            null or ObsOutputStopCode.Success => "",
            ObsOutputStopCode.BadPath => "Le chemin du fichier de sortie est invalide.",
            ObsOutputStopCode.NoSpace => "Espace disque insuffisant pour poursuivre l'enregistrement.",
            ObsOutputStopCode.EncodeError => "L'encodeur vidéo ou audio a rencontré une erreur.",
            ObsOutputStopCode.Unsupported => "Le format d'enregistrement n'est pas pris en charge.",
            _ => $"L'enregistrement s'est arrêté avec le code {state.StopCode}."
        };
    }

    // A stop nobody asked for is never silent: libobs may report it as a success with no
    // error at all, and the button would just flip back to RECORD without a word.
    internal static string UnexpectedRecordingStopMessage(ObsOutputStateChangedEventArgs state)
    {
        var message = RecordingStopMessage(state);
        return message.Length > 0
            ? message
            : "L'enregistrement s'est arrêté de lui-même, sans que LibObs en donne la raison. Réessayez.";
    }

    // A live refused at start may come with a success code and no error: still name the
    // platform, or the user would not know which one failed.
    internal static string FailedStreamingStartMessage(ObsOutputStateChangedEventArgs state, string platformName)
    {
        var message = StreamingStopMessage(state, platformName);
        return message.Length > 0 ? message : $"Le live {platformName} s'est arrêté dès son démarrage.";
    }

    internal static string StreamingStopMessage(ObsOutputStateChangedEventArgs state, string platformName)
    {
        if (!string.IsNullOrWhiteSpace(state.Error)) return state.Error;
        return state.StopCode switch
        {
            null or ObsOutputStopCode.Success => "",
            ObsOutputStopCode.ConnectFailed => $"Connexion au serveur {platformName} impossible.",
            ObsOutputStopCode.InvalidStream => $"{platformName} a refusé la clé de stream.",
            ObsOutputStopCode.Disconnected => $"La connexion au serveur {platformName} a été interrompue.",
            ObsOutputStopCode.EncodeError => "L'encodeur vidéo ou audio a rencontré une erreur.",
            ObsOutputStopCode.Unsupported => "La configuration du live n'est pas prise en charge.",
            _ => $"Le live s'est arrêté avec le code {state.StopCode}."
        };
    }

    private sealed record RecordingResources(
        ObsOutput Output,
        ObsEncoder? VideoEncoder,
        ObsEncoder? AudioEncoder);

    private SourceCatalog EnumerateSources(CancellationToken cancellationToken)
    {
        if (!IsAvailable) return new([], [], UnavailableMessageForOperation());

        lock (_gate)
        {
            if (!IsAvailable) return new([], [], UnavailableMessageForOperation());
            cancellationToken.ThrowIfCancellationRequested();
            var videos = new List<CaptureSourceOption>();
            var audio = new List<AudioSourceOption>();
            var failures = new List<string>();

            TryEnumerate("écrans", () =>
            {
                videos.AddRange(ObsSource.GetWindowsDisplayCaptureTargets().Select(target =>
                    new CaptureSourceOption(target.Id, target.DisplayName, VideoCaptureKind.Monitor, target.Id)));
            }, failures);
            TryEnumerate("fenêtres", () =>
            {
                videos.AddRange(ObsSource.GetPropertyListItems(
                    ObsKnownIds.Sources.WindowsWindowCapture,
                    ObsKnownSettings.WindowsWindowCapture.Window).Select(target =>
                    new CaptureSourceOption(target.Value, target.DisplayName, VideoCaptureKind.Window, target.Value)));
            }, failures);
            TryEnumerate("caméras", () =>
            {
                videos.AddRange(ObsSource.GetPropertyListItems(
                    ObsKnownIds.Sources.WindowsVideoCaptureDevice,
                    ObsKnownSettings.WindowsVideoCaptureDevice.VideoDeviceId).Select(target =>
                    new CaptureSourceOption(target.Value, target.DisplayName, VideoCaptureKind.Camera, target.Value)));
            }, failures);
            TryEnumerate("audio système", () =>
            {
                audio.AddRange(ObsSource.GetPropertyListItems(
                    ObsKnownIds.Sources.WindowsAudioOutputCapture,
                    ObsKnownSettings.WindowsAudioCapture.DeviceId).Select(target =>
                    new AudioSourceOption(target.Value, target.DisplayName, AudioCaptureKind.LoopbackGlobal, target.Value)));
            }, failures);
            TryEnumerate("microphones", () =>
            {
                audio.AddRange(ObsSource.GetPropertyListItems(
                    ObsKnownIds.Sources.WindowsAudioInputCapture,
                    ObsKnownSettings.WindowsAudioCapture.DeviceId).Select(target =>
                    new AudioSourceOption(target.Value, target.DisplayName, AudioCaptureKind.Microphone, target.Value)));
            }, failures);

            cancellationToken.ThrowIfCancellationRequested();
            return new(videos, audio, string.Join(" | ", failures));
        }
    }

    // win-capture.dll loads libobs-winrt.dll for Windows Graphics Capture and crashes
    // without it. Runtime 0.4.0 ships it; the DXGI/BitBlt fallback stays as a guard
    // against an incomplete runtime.
    internal static bool HasWinRtCaptureRuntime(string baseDirectory) =>
        File.Exists(Path.Combine(baseDirectory, WinRtRuntimeRelativePath));

    internal static ObsWindowsDisplayCaptureSettings CreateDisplayCaptureSettings(
        string monitorId,
        string baseDirectory) => new()
        {
            MonitorId = monitorId,
            Method = HasWinRtCaptureRuntime(baseDirectory)
                ? ObsWindowsDisplayCaptureMethod.Automatic
                : ObsWindowsDisplayCaptureMethod.DxgiDesktopDuplication
        };

    internal static ObsWindowsWindowCaptureSettings CreateWindowCaptureSettings(
        string window,
        string baseDirectory) => new()
        {
            Window = window,
            Method = HasWinRtCaptureRuntime(baseDirectory)
                ? ObsWindowsWindowCaptureMethod.Automatic
                : ObsWindowsWindowCaptureMethod.BitBlt
        };

    // With restart_on_activate set, ffmpeg_source only starts playback on activation.
    // Only the program output (live, recording) activates a scene: previews go through
    // an ObsView, which shows it without activating it, and the media stays black.
    // So playback starts as soon as the source is created.
    internal static ObsMediaSourceSettings CreateMediaSourceSettings(SourceAddRequest.Media media) => new()
    {
        FilePath = media.FilePath,
        Loop = media.Loop,
        RestartWhenActivated = false,
        CloseWhenInactive = false
    };

    // Same reason as the media file: the stream has to open as soon as the source exists.
    // libobs reconnects on its own when the camera drops, so nothing else is retried here.
    internal static ObsNetworkMediaSourceSettings CreateNetworkMediaSourceSettings(SourceAddRequest.Network network) => new()
    {
        Url = network.Url,
        RestartWhenActivated = false,
        CloseWhenInactive = false
    };

    private static ObsSource CreateNativeSource(SourceAddRequest request) => request switch
    {
        SourceAddRequest.Video video => video.Option.Type switch
        {
            VideoCaptureKind.Monitor => ObsSource.CreateWindowsDisplayCapture(video.RequestedName,
                CreateDisplayCaptureSettings(video.Option.Id, AppContext.BaseDirectory)),
            VideoCaptureKind.Window => ObsSource.CreateWindowsWindowCapture(video.RequestedName,
                CreateWindowCaptureSettings(video.Option.Id, AppContext.BaseDirectory)),
            VideoCaptureKind.Camera => ObsSource.CreateWindowsVideoCaptureDevice(video.RequestedName,
                new ObsWindowsVideoCaptureDeviceSettings { DeviceId = video.Option.Id }),
            _ => throw new NotSupportedException($"Le type vidéo '{video.Option.Type}' n'est pas pris en charge.")
        },
        SourceAddRequest.Audio audio => audio.Option.Type switch
        {
            AudioCaptureKind.LoopbackGlobal or AudioCaptureKind.LoopbackWindow =>
                ObsSource.CreateWindowsAudioOutputCapture(audio.RequestedName,
                    new ObsWindowsAudioCaptureSettings { DeviceId = audio.Option.Id }),
            AudioCaptureKind.Microphone or AudioCaptureKind.CameraMic =>
                ObsSource.CreateWindowsAudioInputCapture(audio.RequestedName,
                    new ObsWindowsAudioCaptureSettings { DeviceId = audio.Option.Id }),
            _ => throw new NotSupportedException($"Le type audio '{audio.Option.Type}' n'est pas pris en charge.")
        },
        SourceAddRequest.Media media => ObsSource.CreateMediaSource(media.RequestedName,
            CreateMediaSourceSettings(media)),
        SourceAddRequest.Network network => ObsSource.CreateNetworkMediaSource(network.RequestedName,
            CreateNetworkMediaSourceSettings(network)),
        SourceAddRequest.Text text => CreateTextSource(text),
        SourceAddRequest.Image image => CreateImageSource(image),
        SourceAddRequest.ColorFill fill => CreateColorSource(fill),
        _ => throw new NotSupportedException("Ce type de source n'est pas pris en charge.")
    };

    private static ObsSource CreateTextSource(SourceAddRequest.Text text)
    {
        using var settings = TextSourceObsSettings.Create(text.Settings);
        return ObsSource.Create(ObsKnownIds.Sources.TextGdiPlus, text.RequestedName, settings);
    }

    // OBS's image source (image-source plugin). Unlike a media file, a missing image is not
    // refused: the source keeps its place and shows nothing until it is pointed at a file again.
    private static ObsSource CreateImageSource(SourceAddRequest.Image image)
    {
        using var settings = CreateImageSettings(image.FilePath, image.UnloadWhenHidden);
        return ObsSource.Create(ObsKnownIds.Sources.Image, image.RequestedName, settings);
    }

    private static ObsData CreateImageSettings(string filePath, bool unloadWhenHidden)
    {
        var settings = new ObsData();
        settings.SetString("file", filePath);
        settings.SetBool("unload", unloadWhenHidden);
        return settings;
    }

    private static ObsSource CreateColorSource(SourceAddRequest.ColorFill fill)
    {
        using var settings = CreateColorSettings(fill.Settings);
        return ObsSource.Create(ObsKnownIds.Sources.Color, fill.RequestedName, settings);
    }

    private static ObsData CreateColorSettings(ColorSourceSettings fill)
    {
        var normalized = fill.Normalized();
        var settings = new ObsData();
        settings.SetInt("color", normalized.ToObsColor());
        settings.SetInt("width", normalized.Width);
        settings.SetInt("height", normalized.Height);
        return settings;
    }

    private static void TryEnumerate(string category, Action enumerate, ICollection<string> failures)
    {
        try
        {
            enumerate();
        }
        catch (Exception exception)
        {
            failures.Add($"Énumération {category} impossible : {exception.Message}");
        }
    }

    private static void RemoveNativeSource(NativeSource nativeSource)
    {
        nativeSource.Item.Remove();
        nativeSource.Item.Dispose();
        nativeSource.Source.Remove();
        nativeSource.Source.Dispose();
    }

    private static void DisposeNativeSource(NativeSource nativeSource)
    {
        try
        {
            nativeSource.Item.Dispose();
        }
        finally
        {
            nativeSource.Source.Dispose();
        }
    }

    // Tears down every live preview session - used wherever Obs.ResetVideo() runs, since
    // that invalidates the shared canvas every session renders against.
    private void DisposeAllPreviewSessions()
    {
        if (_previewSessions.Count == 0) return;

        var sessions = _previewSessions.Values.ToArray();
        _previewSessions.Clear();
        foreach (var session in sessions)
            ReleasePreviewSession(session);
    }

    // Tears down every session currently showing a given scene - used when that scene is
    // removed, since none of them have anything left to render.
    private void DisposePreviewSessionsForScene(Guid sceneId)
    {
        if (_previewSessions.Count == 0) return;

        List<IntPtr>? handles = null;
        foreach (var (handle, session) in _previewSessions)
        {
            if (session.SceneId != sceneId) continue;
            handles ??= [];
            handles.Add(handle);
        }

        if (handles == null) return;
        foreach (var handle in handles)
            DisposePreviewSession(handle);
    }

    private void DisposePreviewSession(IntPtr windowHandle)
    {
        if (!_previewSessions.Remove(windowHandle, out var session)) return;
        ReleasePreviewSession(session);
    }

    private static void ReleasePreviewSession(PreviewSession session)
    {
        try
        {
            session.Display.Dispose();
        }
        catch
        {
        }

        try
        {
            session.View.Dispose();
        }
        catch
        {
        }

        try
        {
            session.SceneSource.Dispose();
        }
        catch
        {
        }
    }

    private static void RenderPreviewFrame(ObsDisplayFrame frame, PreviewSession session) =>
        ObsPreviewGraphics.RenderScene(
            frame,
            session.SceneSource,
            session.CanvasWidth,
            session.CanvasHeight,
            session.Overlay);

    private static void TryRollbackSource(ObsSource? source, ObsSceneItem? item)
    {
        try
        {
            item?.Remove();
        }
        catch
        {
        }
        finally
        {
            item?.Dispose();
        }

        try
        {
            source?.Remove();
        }
        catch
        {
        }
        finally
        {
            source?.Dispose();
        }
    }

    private bool TryValidateRequest(string requestedName, out SceneRuntimeResult failure)
    {
        if (!IsAvailable)
        {
            failure = SceneRuntimeResult.Unavailable(UnavailableMessageForOperation());
            return false;
        }

        if (string.IsNullOrWhiteSpace(requestedName))
        {
            failure = SceneRuntimeResult.Failure("Le nom de la scène est obligatoire.");
            return false;
        }

        failure = SceneRuntimeResult.Success();
        return true;
    }

    private string UnavailableMessageForOperation() =>
        string.IsNullOrWhiteSpace(_unavailableMessage)
            ? "LibObs n'est pas disponible."
            : _unavailableMessage;

    private static void TryShutdownAfterFailedStartup()
    {
        try
        {
            if (Obs.IsInitialized) Obs.Shutdown();
        }
        catch
        {
            // Preserve the initialization failure; there are no managed OBS handles yet.
        }
    }
}
