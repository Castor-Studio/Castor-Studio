using System.Globalization;
using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.CustomSources;

public enum TimerPhase
{
    // At its start: the full duration, or zero.
    Ready,
    Running,
    Paused,

    // A countdown that reached zero.
    Finished
}

/// <summary>
/// A countdown, a stopwatch, or a countdown to a date, drawn by a text source and run from its
/// dock. It keeps running whichever scene is on program, and across a restart.
/// </summary>
public sealed partial class TimerSourceViewModel : CustomSourceViewModel
{
    public const string Key = "timer";

    public static CustomSourceType Kind { get; } = new(
        Key, "Minuteur", SourceIcons.Stopwatch,
        "Compte à rebours, chronomètre ou décompte jusqu'à une date",
        (type, context) => new TimerSourceViewModel(type, context));

    // The text is computed again at least once per unit shown, so it changes within a tick of
    // the reference clock.
    private static readonly TimeSpan SecondsRefresh = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan TenthsRefresh = TimeSpan.FromMilliseconds(50);

    private static readonly string[] SettingProperties =
    [
        nameof(Mode), nameof(IsCountdown), nameof(IsStopwatch), nameof(IsCountdownToDate),
        nameof(DurationHours), nameof(DurationMinutes), nameof(DurationSeconds),
        nameof(TargetDate), nameof(TargetTime),
        nameof(UseHours), nameof(UseMinutes), nameof(ShowTenths), nameof(Prefix), nameof(Suffix), nameof(EndText), nameof(RunPastZero),
        nameof(HasRunControls), nameof(CanStart), nameof(CanAdjust), nameof(CanReset), nameof(StatusText)
    ];

    private static readonly string[] PhaseProperties =
    [
        nameof(Phase), nameof(IsRunning), nameof(IsPaused), nameof(CanStart), nameof(CanAdjust),
        nameof(CanReset), nameof(StatusText)
    ];

    private readonly TimerClock _clock;
    private TimerSettings _settings;
    private TimerPhase _phase = TimerPhase.Ready;

    private TimerSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _clock = new TimerClock(context.Time);
        _settings = TimerSettings.FromJson(context.Settings);
    }

    public TimerSettings Settings => _settings;

    public TimerPhase Phase => _phase;
    public bool IsRunning => _phase == TimerPhase.Running;
    public bool IsPaused => _phase == TimerPhase.Paused;

    // A countdown to a date follows the wall clock: it has nothing to start or pause.
    public bool HasRunControls => _settings.Mode != TimerMode.CountdownToDate;
    public bool CanStart => HasRunControls && _phase is TimerPhase.Ready or TimerPhase.Finished;
    public bool CanReset => HasRunControls && _phase != TimerPhase.Ready;

    // Time is added to or taken from a run in progress; before it, the duration is what to edit.
    public bool CanAdjust => HasRunControls && _phase is TimerPhase.Running or TimerPhase.Paused
        || _settings.Mode == TimerMode.Countdown && _phase == TimerPhase.Finished;

    public string StatusText => _settings.Mode == TimerMode.CountdownToDate
        ? _settings.Target is { } target
            ? "Jusqu'au " + ToLocal(target).ToString("dddd d MMMM yyyy, HH:mm", CultureInfo.CurrentCulture)
            : "Choisissez une date"
        : _phase switch
        {
            TimerPhase.Running => "En cours",
            TimerPhase.Paused => "En pause",
            TimerPhase.Finished => "Terminé",
            _ => "Prêt"
        };

    public TimerMode Mode
    {
        get => _settings.Mode;
        set
        {
            if (value == _settings.Mode) return;

            var target = value == TimerMode.CountdownToDate ? _settings.Target ?? NextFullHour() : _settings.Target;
            Change(_settings with { Mode = value, Target = target });
        }
    }

    public bool IsCountdown
    {
        get => Mode == TimerMode.Countdown;
        set { if (value) Mode = TimerMode.Countdown; }
    }

    public bool IsStopwatch
    {
        get => Mode == TimerMode.Stopwatch;
        set { if (value) Mode = TimerMode.Stopwatch; }
    }

    public bool IsCountdownToDate
    {
        get => Mode == TimerMode.CountdownToDate;
        set { if (value) Mode = TimerMode.CountdownToDate; }
    }

    public decimal? DurationHours
    {
        get => (int)_settings.Duration.TotalHours;
        set => SetDuration(value, _settings.Duration.Minutes, _settings.Duration.Seconds);
    }

    public decimal? DurationMinutes
    {
        get => _settings.Duration.Minutes;
        set => SetDuration((int)_settings.Duration.TotalHours, value, _settings.Duration.Seconds);
    }

    public decimal? DurationSeconds
    {
        get => _settings.Duration.Seconds;
        set => SetDuration((int)_settings.Duration.TotalHours, _settings.Duration.Minutes, value);
    }

    public DateTime? TargetDate
    {
        get => _settings.Target is { } target ? ToLocal(target).DateTime.Date : null;
        set
        {
            if (value is not { } date) return;
            Change(_settings with { Target = Local(date, TargetTime ?? TimeSpan.Zero) });
        }
    }

    public TimeSpan? TargetTime
    {
        get => _settings.Target is { } target ? ToLocal(target).TimeOfDay : null;
        set
        {
            if (value is not { } time) return;
            Change(_settings with { Target = Local(TargetDate ?? Time.GetLocalNow().Date, time) });
        }
    }

    // One per radio button: the one unchecked by the other's click has nothing to do.
    public bool UseHours
    {
        get => _settings.Format == TimerFormat.HoursMinutesSeconds;
        set { if (value) Change(_settings with { Format = TimerFormat.HoursMinutesSeconds }); }
    }

    public bool UseMinutes
    {
        get => _settings.Format == TimerFormat.MinutesSeconds;
        set { if (value) Change(_settings with { Format = TimerFormat.MinutesSeconds }); }
    }

    public bool ShowTenths
    {
        get => _settings.ShowTenths;
        set => Change(_settings with { ShowTenths = value });
    }

    public string Prefix
    {
        get => _settings.Prefix;
        set => Change(_settings with { Prefix = value });
    }

    public string Suffix
    {
        get => _settings.Suffix;
        set => Change(_settings with { Suffix = value });
    }

    public string EndText
    {
        get => _settings.EndText;
        set => Change(_settings with { EndText = value });
    }

    public bool RunPastZero
    {
        get => _settings.RunPastZero;
        set => Change(_settings with { RunPastZero = value });
    }

    /// <summary>The time a countdown has left, or a stopwatch has run.</summary>
    public TimeSpan Value => _settings.Mode switch
    {
        TimerMode.Stopwatch => _clock.Elapsed < TimeSpan.Zero ? TimeSpan.Zero : _clock.Elapsed,
        TimerMode.CountdownToDate => _settings.Target is { } target ? target - Time.GetUtcNow() : TimeSpan.Zero,
        _ => _settings.Duration - _clock.Elapsed
    };

    public override TimeSpan? RefreshInterval
    {
        get
        {
            var live = _settings.Mode == TimerMode.CountdownToDate
                ? _settings.Target is { } target && (_settings.RunPastZero || target > Time.GetUtcNow())
                : _phase == TimerPhase.Running;
            return live ? _settings.ShowTenths ? TenthsRefresh : SecondsRefresh : null;
        }
    }

    public override string Format()
    {
        var settings = _settings;
        var value = Value;

        if (settings.Mode == TimerMode.Stopwatch) return Wrap(value, roundUp: false);

        // A countdown stops at zero unless asked to go below it.
        if (value <= TimeSpan.Zero && !settings.RunPastZero)
        {
            var ended = settings.Mode == TimerMode.Countdown ? _phase != TimerPhase.Ready : settings.Target != null;
            return ended && settings.EndText.Length > 0 ? settings.EndText : Wrap(TimeSpan.Zero, roundUp: true);
        }

        return Wrap(value, roundUp: true);
    }

    private string Wrap(TimeSpan value, bool roundUp) =>
        _settings.Prefix + TimerText.Format(value, _settings.Format, _settings.ShowTenths, roundUp) + _settings.Suffix;

    public override JsonObject SaveSettings() => _settings.ToJson();

    // A timer at its start has nothing to remember, nor does a countdown to a date: the wall
    // clock is all it reads.
    public override JsonObject? SaveState()
    {
        if (_settings.Mode == TimerMode.CountdownToDate || _phase == TimerPhase.Ready) return null;

        return new JsonObject
        {
            ["phase"] = _phase.ToString(),
            ["elapsed"] = _clock.Elapsed.Ticks,
            // When the elapsed time was read: a run in progress resumes from there plus the time
            // the app was closed, so a countdown comes back at the right remaining time.
            ["savedAt"] = Time.GetUtcNow().ToString("O", CultureInfo.InvariantCulture)
        };
    }

    public override void RestoreState(JsonObject state)
    {
        if (_settings.Mode == TimerMode.CountdownToDate) return;

        if (!Enum.TryParse<TimerPhase>(state["phase"]?.GetValue<string>(), out var phase) || !Enum.IsDefined(phase))
            throw new FormatException("Unknown timer phase.");
        var elapsed = TimeSpan.FromTicks(state["elapsed"]?.GetValue<long>() ?? throw new FormatException("No elapsed time."));

        if (phase == TimerPhase.Running)
        {
            var savedAt = DateTimeOffset.Parse(
                state["savedAt"]?.GetValue<string>() ?? throw new FormatException("No save time."),
                CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            var closed = Time.GetUtcNow() - savedAt;
            if (closed > TimeSpan.Zero) elapsed += closed;
        }

        _clock.Set(elapsed, running: phase == TimerPhase.Running);
        SetPhase(phase);
    }

    protected internal override void Advance() => Settle();

    [RelayCommand]
    private void Start()
    {
        if (!CanStart) return;

        _clock.Set(TimeSpan.Zero, running: true);
        SetPhase(TimerPhase.Running);
        CommitState();
    }

    [RelayCommand]
    private void Pause()
    {
        if (_phase != TimerPhase.Running) return;

        _clock.Stop();
        SetPhase(TimerPhase.Paused);
        CommitState();
    }

    [RelayCommand]
    private void Resume()
    {
        if (_phase != TimerPhase.Paused) return;

        _clock.Start();
        SetPhase(TimerPhase.Running);
        CommitState();
    }

    [RelayCommand]
    private void Reset()
    {
        if (!HasRunControls) return;

        _clock.Set(TimeSpan.Zero, running: false);
        SetPhase(TimerPhase.Ready);
        CommitState();
    }

    /// <summary>Adds time to what is shown (a negative amount takes some away).</summary>
    [RelayCommand]
    private void AddTime(string? seconds)
    {
        if (!CanAdjust || !int.TryParse(seconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount)) return;

        var delta = TimeSpan.FromSeconds(amount);
        if (_settings.Mode == TimerMode.Countdown)
        {
            // More time left is less time run.
            _clock.Shift(-delta);
        }
        else
        {
            // A stopwatch does not go below zero.
            _clock.Shift(_clock.Elapsed + delta < TimeSpan.Zero ? -_clock.Elapsed : delta);
        }

        Settle(commit: false);
        CommitState();
    }

    // A countdown that reached zero stops there; one given time back after it ended waits to be
    // resumed.
    private void Settle(bool commit = true)
    {
        if (_settings.Mode != TimerMode.Countdown) return;

        var remaining = _settings.Duration - _clock.Elapsed;
        if (remaining <= TimeSpan.Zero && !_settings.RunPastZero && _phase is TimerPhase.Running or TimerPhase.Paused)
        {
            _clock.Set(_settings.Duration, running: false);
            SetPhase(TimerPhase.Finished);
            if (commit) CommitState();
        }
        else if (remaining > TimeSpan.Zero && _phase == TimerPhase.Finished)
        {
            SetPhase(TimerPhase.Paused);
            if (commit) CommitState();
        }
    }

    private void SetDuration(decimal? hours, decimal? minutes, decimal? seconds)
    {
        // An emptied field is a half-typed value, not a zero.
        if (hours is not { } h || minutes is not { } m || seconds is not { } s) return;

        var duration = new TimeSpan((int)Math.Clamp(h, 0, 99), (int)Math.Clamp(m, 0, 59), (int)Math.Clamp(s, 0, 59));
        Change(_settings with { Duration = duration });
    }

    private void Change(TimerSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        var previous = _settings;
        var phase = _phase;
        _settings = settings;

        // Another mode, or another duration for a countdown that ended, starts over.
        if (settings.Mode != previous.Mode || settings.Duration != previous.Duration && _phase == TimerPhase.Finished)
        {
            _clock.Set(TimeSpan.Zero, running: false);
            SetPhase(TimerPhase.Ready);
        }

        // Less time than already run, or no more going below zero, ends a countdown.
        Settle(commit: false);

        foreach (var name in SettingProperties) OnPropertyChanged(name);
        CommitSettings();
        if (_phase != phase) CommitState();
    }

    private void SetPhase(TimerPhase phase)
    {
        if (phase == _phase) return;

        _phase = phase;
        foreach (var name in PhaseProperties) OnPropertyChanged(name);
    }

    private DateTimeOffset NextFullHour()
    {
        var now = Time.GetLocalNow();
        return new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, now.Offset).AddHours(1);
    }

    // Dates are picked and shown in the operator's time zone, as the clock reports it.
    private DateTimeOffset Local(DateTime date, TimeSpan time)
    {
        var local = DateTime.SpecifyKind(date.Date + time, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, Time.LocalTimeZone.GetUtcOffset(local));
    }

    private DateTimeOffset ToLocal(DateTimeOffset moment) => TimeZoneInfo.ConvertTime(moment, Time.LocalTimeZone);
}
