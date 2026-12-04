using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>Where a lap timer stands.</summary>
internal enum LapTimerPhase
{
    Ready,
    Running,
    Paused
}

/// <summary>
/// A stopwatch with laps: speedruns, races, timed challenges. The template, the lines and the
/// references are part of the scene; the run and its laps are live state, so a running lap timer
/// comes back at the right time after a restart without the scenes ever looking modified.
/// </summary>
/// <remarks>
/// It reads the Timer's clock (TimerClock): the time is computed from when the run started on
/// the monotonic clock, never added up tick after tick. A lap records that time at the click, so
/// it is the time shown at that instant, and a pause is left out of the lap it falls in.
/// </remarks>
public sealed partial class LapTimerSourceViewModel : CustomSourceViewModel
{
    public const string Key = "lapTimer";

    public static CustomSourceType Kind { get; } = new(
        Key, "Chrono au tour", SourceIcons.LapTimer,
        "Un chronomètre avec ses tours, le meilleur tour et l'écart à une référence",
        (type, context) => new LapTimerSourceViewModel(type, context));

    public const int MaxLaps = 999;

    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(100);

    // What a placeholder shows while there is no lap to read it from.
    private const string Nothing = "—";

    private const string TimePlaceholder = "time";
    private const string LapPlaceholder = "lap";
    private const string LastPlaceholder = "last";
    private const string BestPlaceholder = "best";
    private const string DeltaPlaceholder = "delta";

    private static readonly TextTemplate Placeholders =
        new(TimePlaceholder, LapPlaceholder, LastPlaceholder, BestPlaceholder, DeltaPlaceholder);

    private static readonly string[] SettingProperties =
    [
        nameof(Template), nameof(TemplateError), nameof(HasTemplateError), nameof(ShowsHours), nameof(ShowsMinutes),
        nameof(ShowTenths), nameof(Lines), nameof(HasReferences)
    ];

    private static readonly string[] RunProperties =
    [
        nameof(IsRunning), nameof(StartLabel), nameof(CanLap), nameof(CanReset), nameof(IsConfirmingReset),
        nameof(ResetQuestion), nameof(HasLaps), nameof(CanUseAsReference), nameof(Status)
    ];

    private LapTimerSettings _settings;
    private readonly TimerClock _clock;
    private LapTimerPhase _phase = LapTimerPhase.Ready;

    // The time of the run at each lap, in order: the laps are the gaps between them.
    private readonly List<TimeSpan> _splits = [];

    // The template on stream: the last one that could be shown.
    private string _shownTemplate;
    private string _templateError = "";

    // The references as typed: kept while they cannot be read, so typing is never undone.
    private string _referencesText;
    private string _referenceError = "";

    private bool _confirmingReset;
    private string _exportMessage = "";
    private bool _exportFailed;

    private LapTimerSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = LapTimerSettings.FromJson(context.Settings);
        _clock = new TimerClock(Time);
        _shownTemplate = LapTimerSettings.Default.Template;
        _referencesText = ReferencesFrom(_settings.References);
        CheckTemplate();
    }

    public LapTimerSettings Settings => _settings;

    /// <summary>Every lap, the last one first, as the dock lists them.</summary>
    public ObservableCollection<LapViewModel> Laps { get; } = [];

    public string Template
    {
        get => _settings.Template;
        set => Change(_settings with { Template = value ?? "" });
    }

    public string TemplateError => _templateError;
    public bool HasTemplateError => _templateError.Length > 0;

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

    public bool ShowTenths
    {
        get => _settings.ShowTenths;
        set => Change(_settings with { ShowTenths = value });
    }

    // Null is a half-typed value, not zero lines.
    public decimal? Lines
    {
        get => _settings.Lines;
        set
        {
            if (value is { } lines) Change(_settings with { Lines = (int)lines });
        }
    }

    /// <summary>One reference per line, lap 1 first: 1:23.45, 83.4.</summary>
    public string ReferencesText
    {
        get => _referencesText;
        set
        {
            _referencesText = value ?? "";
            if (ReadReferences(_referencesText, out var error) is { } references)
            {
                _referenceError = "";
                Change(_settings with { References = references });
            }
            else
            {
                _referenceError = error;
            }

            OnPropertyChanged(nameof(ReferenceError));
            OnPropertyChanged(nameof(HasReferenceError));
        }
    }

    public string ReferenceError => _referenceError;
    public bool HasReferenceError => _referenceError.Length > 0;
    public bool HasReferences => _settings.References.Count > 0;

    public bool IsRunning => _phase == LapTimerPhase.Running;

    public string StartLabel => _phase switch
    {
        LapTimerPhase.Running => "Pause",
        LapTimerPhase.Paused => "Reprendre",
        _ => "Démarrer"
    };

    public bool CanLap => IsRunning && _splits.Count < MaxLaps;
    public bool CanReset => _phase != LapTimerPhase.Ready || _splits.Count > 0;
    public bool HasLaps => _splits.Count > 0;
    public bool CanUseAsReference => HasLaps;

    public bool IsConfirmingReset => _confirmingReset;
    public string ResetQuestion => _splits.Count == 1 ? "Effacer le tour enregistré ?" : $"Effacer les {_splits.Count} tours enregistrés ?";

    public string Status
    {
        get
        {
            var status = _phase switch
            {
                LapTimerPhase.Running => $"Tour {Number(_splits.Count + 1)} en cours",
                LapTimerPhase.Paused => $"En pause · tour {Number(_splits.Count + 1)}",
                _ => "Prêt"
            };
            return Best() is { } best ? $"{status} · meilleur tour {TimeText(best.Time)}" : status;
        }
    }

    public string ExportMessage => _exportMessage;
    public bool ExportFailed => _exportFailed;

    public override string Format()
    {
        var template = _templateError.Length == 0 ? _settings.Template : _shownTemplate;
        var text = Placeholders.Render(template, Placeholder, out _) ?? TimeText(_clock.Elapsed);
        if (_settings.Lines == 0 || _splits.Count == 0) return text;

        // The last laps under it, in the order they were run.
        var lines = new StringBuilder(text);
        foreach (var lap in AllLaps().TakeLast(_settings.Lines))
        {
            lines.Append('\n').Append("Tour ").Append(Number(lap.Number)).Append(" · ").Append(TimeText(lap.Time));
            if (lap.Delta is { } delta) lines.Append(" · ").Append(LapTimes.Difference(delta));
        }

        return lines.ToString();
    }

    private string Placeholder(string name)
    {
        var last = AllLaps().LastOrDefault();
        return name switch
        {
            LapPlaceholder => Number(_splits.Count + 1),
            LastPlaceholder => last != null ? TimeText(last.Time) : Nothing,
            BestPlaceholder => Best() is { } best ? TimeText(best.Time) : Nothing,
            DeltaPlaceholder => last?.Delta is { } delta ? LapTimes.Difference(delta) : "",
            _ => TimeText(_clock.Elapsed)
        };
    }

    public override TimeSpan? RefreshInterval => IsRunning ? Refresh : null;

    public override JsonObject SaveSettings() => _settings.ToJson();

    public override JsonObject? SaveState()
    {
        if (_phase == LapTimerPhase.Ready && _splits.Count == 0) return null;

        return new JsonObject
        {
            ["phase"] = _phase.ToString(),
            ["elapsed"] = _clock.Elapsed.Ticks,
            // When the time was read: a run in progress resumes from there plus the time the app
            // was closed.
            ["savedAt"] = Time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture),
            ["splits"] = new JsonArray(_splits.Select(split => (JsonNode)split.Ticks).ToArray())
        };
    }

    public override void RestoreState(JsonObject state)
    {
        if (!Enum.TryParse<LapTimerPhase>(state["phase"]?.GetValue<string>(), out var phase) || !Enum.IsDefined(phase))
            throw new FormatException("Unknown lap timer phase.");
        var elapsed = TimeSpan.FromTicks(state["elapsed"]?.GetValue<long>() ?? throw new FormatException("No elapsed time."));
        var splits = (state["splits"]?.AsArray() ?? new JsonArray())
            .Select(split => TimeSpan.FromTicks(split?.GetValue<long>() ?? throw new FormatException("Empty split.")))
            .Take(MaxLaps)
            .ToList();

        if (phase == LapTimerPhase.Running)
        {
            var savedAt = DateTimeOffset.Parse(
                state["savedAt"]?.GetValue<string>() ?? throw new FormatException("No save time."),
                CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            var closed = Time.GetUtcNow() - savedAt;
            if (closed > TimeSpan.Zero) elapsed += closed;
        }

        _clock.Set(elapsed, running: phase == LapTimerPhase.Running);
        _phase = phase;
        _splits.Clear();
        _splits.AddRange(splits);
        Refreshed();
    }

    [RelayCommand]
    private void StartPause()
    {
        switch (_phase)
        {
            case LapTimerPhase.Ready:
                _clock.Set(TimeSpan.Zero, running: true);
                _phase = LapTimerPhase.Running;
                break;
            case LapTimerPhase.Running:
                _clock.Stop();
                _phase = LapTimerPhase.Paused;
                break;
            default:
                _clock.Start();
                _phase = LapTimerPhase.Running;
                break;
        }

        Changed();
    }

    [RelayCommand]
    private void Lap()
    {
        if (!CanLap) return;

        _splits.Add(_clock.Elapsed);
        Changed();
    }

    /// <summary>Back to zero at once when there is no lap to lose, otherwise once confirmed.</summary>
    [RelayCommand]
    private void Reset()
    {
        if (!CanReset) return;
        if (_splits.Count == 0)
        {
            ConfirmReset();
            return;
        }

        _confirmingReset = true;
        OnPropertyChanged(nameof(IsConfirmingReset));
        OnPropertyChanged(nameof(ResetQuestion));
    }

    [RelayCommand]
    private void ConfirmReset()
    {
        _clock.Set(TimeSpan.Zero, running: false);
        _phase = LapTimerPhase.Ready;
        _splits.Clear();
        Changed();
    }

    [RelayCommand]
    private void CancelReset()
    {
        _confirmingReset = false;
        OnPropertyChanged(nameof(IsConfirmingReset));
    }

    /// <summary>The laps of this run become the references the next runs are compared with.</summary>
    [RelayCommand]
    private void UseAsReference()
    {
        if (!HasLaps) return;

        var references = AllLaps().Select(lap => lap.Time).ToList();
        _referencesText = ReferencesFrom(references);
        _referenceError = "";
        Change(_settings with { References = references });
        OnPropertyChanged(nameof(ReferencesText));
        OnPropertyChanged(nameof(ReferenceError));
        OnPropertyChanged(nameof(HasReferenceError));
    }

    /// <summary>The laps as a spreadsheet: one lap per row, with a French Excel's semicolons.</summary>
    public string ExportCsv()
    {
        var text = new StringBuilder("Tour;Temps du tour;Temps cumulé;Référence;Écart\r\n");
        foreach (var lap in AllLaps())
        {
            text.Append(Number(lap.Number)).Append(';')
                .Append(LapTimes.Precise(lap.Time)).Append(';')
                .Append(LapTimes.Precise(lap.Split)).Append(';')
                .Append(lap.Reference is { } reference ? LapTimes.Precise(reference) : "").Append(';')
                .Append(lap.Delta is { } delta ? LapTimes.Difference(delta) : "")
                .Append("\r\n");
        }

        return text.ToString();
    }

    internal void ReportExport(string fileName, string? failure)
    {
        _exportFailed = failure != null;
        _exportMessage = failure == null ? $"Tours exportés dans {fileName}." : $"Export impossible : {failure}";
        OnPropertyChanged(nameof(ExportMessage));
        OnPropertyChanged(nameof(ExportFailed));
    }

    private void Change(LapTimerSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        _settings = settings;
        CheckTemplate();
        foreach (var name in SettingProperties) OnPropertyChanged(name);
        // Times are written in the new format, differences against the new references.
        Refreshed();
        CommitSettings();
    }

    // The run moved: the dock shows it, and it is kept for the next launch.
    private void Changed()
    {
        _confirmingReset = false;
        Refreshed();
        CommitState();
    }

    private void Refreshed()
    {
        Laps.Clear();
        var best = Best();
        foreach (var lap in AllLaps().Reverse())
        {
            Laps.Add(new LapViewModel(
                lap.Number, TimeText(lap.Time), TimeText(lap.Split),
                lap.Delta is { } delta ? LapTimes.Difference(delta) : "",
                lap.Number == best?.Number, lap.Delta < TimeSpan.Zero, lap.Delta > TimeSpan.Zero));
        }

        foreach (var name in RunProperties) OnPropertyChanged(name);
    }

    private void CheckTemplate()
    {
        _templateError = Placeholders.Render(_settings.Template, Placeholder, out var error) == null ? error : "";
        if (_templateError.Length == 0) _shownTemplate = _settings.Template;
    }

    private sealed record LapTime(int Number, TimeSpan Time, TimeSpan Split, TimeSpan? Reference)
    {
        public TimeSpan? Delta => Reference is { } reference ? Time - reference : null;
    }

    private IEnumerable<LapTime> AllLaps()
    {
        var previous = TimeSpan.Zero;
        for (var index = 0; index < _splits.Count; index++)
        {
            var split = _splits[index];
            TimeSpan? reference = index < _settings.References.Count ? _settings.References[index] : null;
            yield return new LapTime(index + 1, split - previous, split, reference);
            previous = split;
        }
    }

    // The fastest lap; the first of them on a tie.
    private LapTime? Best() => AllLaps().OrderBy(lap => lap.Time).ThenBy(lap => lap.Number).FirstOrDefault();

    private string TimeText(TimeSpan value) => TimerText.Format(value, _settings.Format, _settings.ShowTenths, roundUp: false);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string ReferencesFrom(IEnumerable<TimeSpan> references) =>
        string.Join("\n", references.Select(LapTimes.Precise));

    // Blank lines are skipped; any other line has to be a time.
    private static List<TimeSpan>? ReadReferences(string text, out string error)
    {
        error = "";
        var references = new List<TimeSpan>();
        var lines = text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        for (var index = 0; index < lines.Count; index++)
        {
            if (!LapTimes.TryParse(lines[index], out var reference))
            {
                error = $"Ligne {index + 1} : « {lines[index]} » n'est pas un temps. Écrivez par exemple 1:23.45 ou 83.4.";
                return null;
            }

            references.Add(reference);
        }

        if (references.Count > LapTimerSettings.MaxReferences)
        {
            error = $"{LapTimerSettings.MaxReferences} références au plus.";
            return null;
        }

        return references;
    }
}

/// <summary>One lap as the dock lists it.</summary>
public sealed record LapViewModel(
    int Number, string Time, string Split, string Delta, bool IsBest, bool IsAhead, bool IsBehind)
{
    public string Label => $"Tour {Number.ToString(CultureInfo.InvariantCulture)}";
}
