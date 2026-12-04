using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.Scenes;
using CastorApplication.ViewModels.Studio;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// How long the live, or the recording that follows the program, has been running. It keeps no
/// clock of its own: it reads the one the stream controls show, so both read the same time, and
/// a paused recording holds still in both. Starting and stopping stay in the stream controls.
/// </summary>
public sealed class SessionDurationSourceViewModel : CustomSourceViewModel
{
    public const string Key = "sessionDuration";

    public static CustomSourceType Kind { get; } = new(
        Key, "Durée de session", SourceIcons.SessionDuration,
        "Depuis combien de temps le live ou l'enregistrement tourne",
        (type, context) => new SessionDurationSourceViewModel(type, context));

    // Often enough for the second to change on stream within a tenth of a second.
    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(100);

    private static readonly string[] SettingProperties =
    [
        nameof(FollowsLive), nameof(FollowsRecording), nameof(ShowsHours), nameof(ShowsMinutes),
        nameof(Prefix), nameof(Suffix), nameof(IdleText)
    ];

    private SessionDurationSettings _settings;
    private readonly StudioWorkspaceViewModel? _workspace;

    // The recording that follows the program, watched for its pauses and its end.
    private RecordingSessionViewModel? _recording;

    private SessionDurationSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = SessionDurationSettings.FromJson(context.Settings);
        _workspace = context.Workspace;
        if (_workspace == null) return;

        _workspace.PropertyChanged += OnWorkspacePropertyChanged;
        _workspace.RecordingSessions.CollectionChanged += OnRecordingSessionsChanged;
        FollowRecording();
    }

    public SessionDurationSettings Settings => _settings;

    public bool FollowsLive
    {
        get => _settings.Session == FollowedSession.Live;
        set
        {
            if (value) Change(_settings with { Session = FollowedSession.Live });
        }
    }

    public bool FollowsRecording
    {
        get => _settings.Session == FollowedSession.Recording;
        set
        {
            if (value) Change(_settings with { Session = FollowedSession.Recording });
        }
    }

    public bool ShowsHours
    {
        get => _settings.Format == TimerFormat.HoursMinutesSeconds;
        set
        {
            if (value) Change(_settings with { Format = TimerFormat.HoursMinutesSeconds });
        }
    }

    public bool ShowsMinutes
    {
        get => _settings.Format == TimerFormat.MinutesSeconds;
        set
        {
            if (value) Change(_settings with { Format = TimerFormat.MinutesSeconds });
        }
    }

    public string Prefix
    {
        get => _settings.Prefix;
        set => Change(_settings with { Prefix = value ?? "" });
    }

    public string Suffix
    {
        get => _settings.Suffix;
        set => Change(_settings with { Suffix = value ?? "" });
    }

    public string IdleText
    {
        get => _settings.IdleText;
        set => Change(_settings with { IdleText = value ?? "" });
    }

    /// <summary>Whether the followed session runs: a live on air, a recording going or paused.</summary>
    public bool IsRunning => _settings.Session == FollowedSession.Live
        ? _workspace?.IsStreaming == true
        : _recording?.IsActive == true;

    private bool IsPaused => _settings.Session == FollowedSession.Recording && _recording?.IsPaused == true;

    private TimeSpan Elapsed => _settings.Session == FollowedSession.Live
        ? _workspace?.LiveClock?.Elapsed ?? TimeSpan.Zero
        : _recording?.Elapsed ?? TimeSpan.Zero;

    /// <summary>The followed session and its state, for the dock.</summary>
    public string Status
    {
        get
        {
            var time = TimerText.Format(Elapsed, _settings.Format, tenths: false, roundUp: false);
            if (_settings.Session == FollowedSession.Live)
                return IsRunning ? $"Live en cours · {time}" : "Aucun live en cours";

            return _recording?.State switch
            {
                RecordingState.Recording => $"Enregistrement en cours · {time}",
                RecordingState.Paused => $"Enregistrement en pause · {time}",
                RecordingState.Stopping => "Enregistrement en cours d'arrêt",
                _ => "Aucun enregistrement du programme en cours"
            };
        }
    }

    public override string Format() => IsRunning
        ? _settings.Prefix + TimerText.Format(Elapsed, _settings.Format, tenths: false, roundUp: false) + _settings.Suffix
        : _settings.IdleText;

    // An empty text, with no session and no idle text, hides the source rather than drawing nothing.
    public override bool IsShown => Format().Length > 0;

    // Paused, the time holds still: nothing to compute until it resumes.
    public override TimeSpan? RefreshInterval => IsRunning && !IsPaused ? Refresh : null;

    protected internal override void Advance() => OnPropertyChanged(nameof(Status));

    public override JsonObject SaveSettings() => _settings.ToJson();

    private void Change(SessionDurationSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        _settings = settings;
        foreach (var name in SettingProperties) OnPropertyChanged(name);
        SessionChanged();
        CommitSettings();
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StudioWorkspaceViewModel.IsStreaming)) SessionChanged();
    }

    private void OnRecordingSessionsChanged(object? sender, NotifyCollectionChangedEventArgs e) => FollowRecording();

    private void OnRecordingPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RecordingSessionViewModel.State)) SessionChanged();
    }

    // A recording that follows the program may start or end at any time, beside others that
    // record a scene of their own: only that one is followed.
    private void FollowRecording()
    {
        var recording = _workspace?.RecordingSessions.FirstOrDefault(session => session.FollowsProgram);
        if (ReferenceEquals(recording, _recording)) return;

        if (_recording != null) _recording.PropertyChanged -= OnRecordingPropertyChanged;
        _recording = recording;
        if (_recording != null) _recording.PropertyChanged += OnRecordingPropertyChanged;
        SessionChanged();
    }

    // The session started, paused, resumed or stopped: shown at once, and the ticks follow.
    private void SessionChanged()
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(Status));
        InvalidateDisplay();
    }

    public override void Dispose()
    {
        if (_workspace != null)
        {
            _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
            _workspace.RecordingSessions.CollectionChanged -= OnRecordingSessionsChanged;
        }

        if (_recording != null) _recording.PropertyChanged -= OnRecordingPropertyChanged;
        base.Dispose();
    }
}
