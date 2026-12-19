using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

public sealed class TimerSourceTests
{
    [Theory]
    [InlineData(65_000, TimerFormat.MinutesSeconds, false, false, "01:05")]
    [InlineData(3_725_000, TimerFormat.HoursMinutesSeconds, false, false, "01:02:05")]
    [InlineData(5_400_000, TimerFormat.MinutesSeconds, false, false, "90:00")]
    [InlineData(176_400_000, TimerFormat.HoursMinutesSeconds, false, false, "49:00:00")]
    // A countdown reads the next whole unit until it reaches it, a stopwatch the last one passed.
    [InlineData(59_200, TimerFormat.MinutesSeconds, false, true, "01:00")]
    [InlineData(59_200, TimerFormat.MinutesSeconds, false, false, "00:59")]
    [InlineData(300, TimerFormat.MinutesSeconds, false, true, "00:01")]
    [InlineData(1_250, TimerFormat.MinutesSeconds, true, true, "00:01.3")]
    [InlineData(1_250, TimerFormat.MinutesSeconds, true, false, "00:01.2")]
    [InlineData(0, TimerFormat.HoursMinutesSeconds, true, true, "00:00:00.0")]
    // Below zero, the time past the end counts up.
    [InlineData(-1_500, TimerFormat.MinutesSeconds, false, true, "-00:01")]
    [InlineData(-400, TimerFormat.MinutesSeconds, false, true, "00:00")]
    public void Time_is_written_in_the_chosen_format(int milliseconds, TimerFormat format, bool tenths, bool roundUp, string expected)
    {
        Assert.Equal(expected, TimerText.Format(TimeSpan.FromMilliseconds(milliseconds), format, tenths, roundUp));
    }

    [Fact]
    public void A_ten_minute_countdown_ends_within_one_display_update_of_a_reference_clock()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, new TimerSettings { Duration = TimeSpan.FromMinutes(10) });
        Assert.Equal("10:00", timer.Format());

        timer.StartCommand.Execute(null);
        var reference = TimeSpan.Zero;
        // Late, irregular ticks: what shows is read from the clock, so they never add up to a drift.
        var steps = new[] { 100, 370, 30, 1_000, 2_500, 90 };
        var index = 0;
        while (timer.Phase == TimerPhase.Running)
        {
            var step = TimeSpan.FromMilliseconds(steps[index++ % steps.Length]);
            clock.Advance(step);
            reference += step;
            timer.Advance();

            var left = TimeSpan.FromMinutes(10) - reference;
            var expected = left <= TimeSpan.Zero ? "00:00" : TimerText.Format(left, TimerFormat.MinutesSeconds, false, roundUp: true);
            Assert.Equal(expected, timer.Format());
        }

        Assert.Equal(TimerPhase.Finished, timer.Phase);
        Assert.InRange(reference, TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(10) + TimeSpan.FromMilliseconds(2_500));
        Assert.Null(timer.RefreshInterval);
    }

    [Fact]
    public void A_countdown_reads_one_second_until_its_very_last_instant()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, new TimerSettings { Duration = TimeSpan.FromSeconds(3) });
        timer.StartCommand.Execute(null);

        clock.Advance(TimeSpan.FromMilliseconds(2_999));
        timer.Advance();
        Assert.Equal("00:01", timer.Format());

        clock.Advance(TimeSpan.FromMilliseconds(1));
        timer.Advance();
        Assert.Equal("00:00", timer.Format());
        Assert.Equal(TimerPhase.Finished, timer.Phase);
    }

    [Fact]
    public void Pause_freezes_the_time_and_resume_carries_on_from_it()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, new TimerSettings { Duration = TimeSpan.FromMinutes(5) });

        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(10));
        timer.PauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("04:50", timer.Format());
        Assert.Equal(TimerPhase.Paused, timer.Phase);
        Assert.Null(timer.RefreshInterval);

        timer.ResumeCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("04:45", timer.Format());
        Assert.True(timer.IsRunning);
        Assert.Equal(TimeSpan.FromMilliseconds(100), timer.RefreshInterval);

        timer.ResetCommand.Execute(null);
        Assert.Equal(TimerPhase.Ready, timer.Phase);
        Assert.Equal("05:00", timer.Format());
        Assert.Null(timer.SaveState());
    }

    [Fact]
    public void Commands_only_act_where_they_make_sense()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, new TimerSettings { Duration = TimeSpan.FromMinutes(1) });
        Assert.True(timer.CanStart);
        Assert.False(timer.CanReset);
        Assert.False(timer.CanAdjust);

        // Pausing or resuming a timer that is not running changes nothing.
        timer.PauseCommand.Execute(null);
        timer.ResumeCommand.Execute(null);
        timer.AddTimeCommand.Execute("60");
        Assert.Equal(TimerPhase.Ready, timer.Phase);
        Assert.Equal("01:00", timer.Format());

        timer.StartCommand.Execute(null);
        Assert.False(timer.CanStart);
        Assert.True(timer.CanReset);
        Assert.True(timer.CanAdjust);
        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal("00:50", timer.Format());
    }

    [Fact]
    public void Time_added_to_a_countdown_is_time_left_and_taking_too_much_ends_it()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, new TimerSettings { Duration = TimeSpan.FromMinutes(1) });
        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(20));

        timer.AddTimeCommand.Execute("60");
        Assert.Equal("01:40", timer.Format());

        timer.AddTimeCommand.Execute("-60");
        timer.AddTimeCommand.Execute("-60");
        Assert.Equal(TimerPhase.Finished, timer.Phase);
        Assert.Equal("00:00", timer.Format());

        // Time given back to an ended countdown waits to be resumed.
        timer.AddTimeCommand.Execute("10");
        Assert.Equal(TimerPhase.Paused, timer.Phase);
        Assert.Equal("00:10", timer.Format());
    }

    [Fact]
    public void A_stopwatch_counts_up_and_never_below_zero()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, new TimerSettings { Mode = TimerMode.Stopwatch, Format = TimerFormat.HoursMinutesSeconds });
        Assert.Equal("00:00:00", timer.Format());

        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromMilliseconds(3_999));
        Assert.Equal("00:00:03", timer.Format());

        timer.AddTimeCommand.Execute("60");
        Assert.Equal("00:01:03", timer.Format());
        timer.AddTimeCommand.Execute("-600");
        Assert.Equal("00:00:00", timer.Format());

        // A stopwatch has no end.
        clock.Advance(TimeSpan.FromHours(3));
        timer.Advance();
        Assert.Equal(TimerPhase.Running, timer.Phase);
        Assert.Equal("03:00:00", timer.Format());
    }

    [Fact]
    public void An_ended_countdown_shows_its_end_text_and_goes_below_zero_only_when_asked()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, new TimerSettings
        {
            Duration = TimeSpan.FromSeconds(5),
            Prefix = "Reprise dans ",
            EndText = "C'est reparti !"
        });
        // Before it starts, a countdown shows its duration, not its end.
        Assert.Equal("Reprise dans 00:05", timer.Format());

        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(7));
        // Already past the end, before a tick settles it: never below zero.
        Assert.Equal("C'est reparti !", timer.Format());
        timer.Advance();
        Assert.Equal(TimerPhase.Finished, timer.Phase);
        Assert.Equal("C'est reparti !", timer.Format());

        timer.RunPastZero = true;
        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(7));
        timer.Advance();
        Assert.Equal(TimerPhase.Running, timer.Phase);
        Assert.Equal("Reprise dans -00:02", timer.Format());

        // No more going below zero ends it at once.
        timer.RunPastZero = false;
        Assert.Equal(TimerPhase.Finished, timer.Phase);
    }

    [Fact]
    public void A_countdown_to_a_date_follows_the_wall_clock_and_stops_ticking_once_there()
    {
        var clock = new ManualClock();
        var target = clock.GetUtcNow().AddSeconds(90);
        var timer = Timer(clock, new TimerSettings { Mode = TimerMode.CountdownToDate, Target = target, EndText = "En direct" });

        Assert.False(timer.HasRunControls);
        Assert.False(timer.CanStart);
        Assert.Equal("01:30", timer.Format());
        Assert.NotNull(timer.RefreshInterval);
        Assert.StartsWith("Jusqu'au ", timer.StatusText);

        clock.Advance(TimeSpan.FromSeconds(90));

        Assert.Equal("En direct", timer.Format());
        Assert.Null(timer.RefreshInterval);
        // Nothing to keep across a restart: the date is a setting.
        Assert.Null(timer.SaveState());
    }

    [Fact]
    public void Picking_a_date_and_a_time_sets_the_target_in_the_operators_time_zone()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, TimerSettings.Default);

        timer.IsCountdownToDate = true;

        // A target is there at once: the next full hour.
        Assert.Equal(new DateTimeOffset(2026, 12, 4, 15, 0, 0, TimeSpan.FromHours(1)), timer.Settings.Target);

        timer.TargetDate = new DateTime(2026, 12, 31);
        timer.TargetTime = new TimeSpan(23, 30, 0);

        Assert.Equal(new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.FromHours(1)), timer.Settings.Target);
        Assert.Equal(new DateTime(2026, 12, 31), timer.TargetDate);
        Assert.Equal(new TimeSpan(23, 30, 0), timer.TargetTime);
    }

    [Fact]
    public void A_running_countdown_comes_back_after_a_restart_at_the_right_remaining_time()
    {
        var clock = new ManualClock();
        var source = TimerSource(new TimerSettings { Duration = TimeSpan.FromMinutes(5) });
        var timer = Timer(clock, source);
        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromMinutes(1));
        var state = timer.SaveState()!;

        // The app stays closed 30 seconds; the monotonic clock starts over with the new process.
        var restarted = new ManualClock(clock.GetUtcNow().AddSeconds(30));
        var resumed = Timer(restarted, source);
        resumed.RestoreState(state);

        Assert.Equal(TimerPhase.Running, resumed.Phase);
        Assert.Equal("03:30", resumed.Format());
        restarted.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("03:00", resumed.Format());
    }

    [Fact]
    public void A_stopped_timer_comes_back_after_a_restart_with_its_last_value()
    {
        var clock = new ManualClock();
        var source = TimerSource(new TimerSettings { Mode = TimerMode.Stopwatch });
        var timer = Timer(clock, source);
        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(42));
        timer.PauseCommand.Execute(null);
        var state = timer.SaveState()!;

        var resumed = Timer(new ManualClock(clock.GetUtcNow().AddHours(5)), source);
        resumed.RestoreState(state);

        Assert.Equal(TimerPhase.Paused, resumed.Phase);
        Assert.Equal("00:42", resumed.Format());
    }

    [Fact]
    public void A_countdown_that_ended_while_the_app_was_closed_shows_its_end()
    {
        var clock = new ManualClock();
        var source = TimerSource(new TimerSettings { Duration = TimeSpan.FromMinutes(1), EndText = "Fin" });
        var timer = Timer(clock, source);
        timer.StartCommand.Execute(null);
        var state = timer.SaveState()!;

        var resumed = Timer(new ManualClock(clock.GetUtcNow().AddMinutes(10)), source);
        resumed.RestoreState(state);

        Assert.Equal("Fin", resumed.Format());
        resumed.Advance();
        Assert.Equal(TimerPhase.Finished, resumed.Phase);
    }

    [Fact]
    public void An_unreadable_state_is_refused_for_the_host_to_start_from_scratch()
    {
        var timer = Timer(new ManualClock(), TimerSettings.Default);

        Assert.Throws<FormatException>(() => timer.RestoreState(new JsonObject { ["phase"] = "Bogus", ["elapsed"] = 0 }));
        Assert.Throws<FormatException>(() => timer.RestoreState(new JsonObject { ["phase"] = "Paused" }));
        Assert.Equal(TimerPhase.Ready, timer.Phase);
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var clock = new ManualClock();
        var source = TimerSource(null);
        var timer = Timer(clock, source);

        timer.DurationMinutes = 2;
        timer.DurationSeconds = 30;
        timer.UseHours = true;
        timer.ShowTenths = true;
        timer.Suffix = " restantes";

        Assert.Equal(TimerSourceViewModel.Key, source.CustomSource!.Type);
        var saved = TimerSettings.FromJson(source.CustomSource.Settings);
        Assert.Equal(TimeSpan.FromSeconds(150), saved.Duration);
        Assert.Equal(TimerFormat.HoursMinutesSeconds, saved.Format);
        Assert.True(saved.ShowTenths);
        Assert.Equal(" restantes", saved.Suffix);
        Assert.Equal("00:02:30.0 restantes", Timer(clock, source).Format());

        // An emptied field is a half-typed value: the duration stays.
        timer.DurationMinutes = null;
        Assert.Equal(TimeSpan.FromSeconds(150), timer.Settings.Duration);
    }

    [Fact]
    public void Settings_that_cannot_be_read_fall_back_on_the_defaults()
    {
        Assert.Equal(TimerSettings.Default, TimerSettings.FromJson(null));
        Assert.Equal(TimerSettings.Default, TimerSettings.FromJson(new JsonObject { ["mode"] = "sundial" }));
        Assert.Equal(TimerSettings.MaxDuration, TimerSettings.FromJson(new JsonObject { ["duration"] = "4.20:00:00" }).Duration);

        var settings = new TimerSettings
        {
            Mode = TimerMode.CountdownToDate,
            Target = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
            Prefix = "J-",
            EndText = "Bonne année",
            RunPastZero = true
        };
        Assert.Equal(settings, TimerSettings.FromJson(settings.ToJson()));
    }

    [Fact]
    public void Another_mode_or_a_new_duration_after_the_end_starts_over()
    {
        var clock = new ManualClock();
        var timer = Timer(clock, new TimerSettings { Duration = TimeSpan.FromSeconds(10) });
        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(20));
        timer.Advance();
        Assert.Equal(TimerPhase.Finished, timer.Phase);

        timer.DurationMinutes = 1;
        Assert.Equal(TimerPhase.Ready, timer.Phase);
        Assert.Equal("01:10", timer.Format());

        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(5));
        timer.IsStopwatch = true;
        Assert.Equal(TimerPhase.Ready, timer.Phase);
        Assert.Equal("00:00", timer.Format());

        // Less time than already run ends a countdown in progress.
        timer.IsCountdown = true;
        timer.StartCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(30));
        timer.DurationMinutes = 0;
        Assert.Equal(TimeSpan.FromSeconds(10), timer.Settings.Duration);
        Assert.Equal(TimerPhase.Finished, timer.Phase);
    }

    [Fact]
    public void The_timer_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        var kind = CustomSourceCatalog.Builtin.Find(TimerSourceViewModel.Key);
        Assert.Same(TimerSourceViewModel.Kind, kind);

        var source = TimerSource(null);
        Assert.Equal("Minuteur", source.Type);
        Assert.Equal(SourceIcons.Stopwatch, source.IconPath);
    }

    private static SourceItemViewModel TimerSource(TimerSettings? settings) => new(new SourceDefinition
    {
        Name = "Minuteur",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = TimerSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static TimerSourceViewModel Timer(ManualClock clock, TimerSettings settings) =>
        Timer(clock, TimerSource(settings));

    private static TimerSourceViewModel Timer(ManualClock clock, SourceItemViewModel source)
    {
        var kind = TimerSourceViewModel.Kind;
        return (TimerSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, clock));
    }

    /// <summary>
    /// Wall and monotonic clocks that move together when the test says so, in a fixed time zone
    /// one hour ahead of UTC. A new instance is a new process: its monotonic clock starts over.
    /// </summary>
    private sealed class ManualClock(DateTimeOffset? now = null) : TimeProvider
    {
        private static readonly TimeZoneInfo Zone =
            TimeZoneInfo.CreateCustomTimeZone("Castor test", TimeSpan.FromHours(1), "Castor test", "Castor test");

        private DateTimeOffset _now = now ?? new DateTimeOffset(2026, 12, 4, 13, 20, 0, TimeSpan.Zero);
        private long _ticks;

        public override TimeZoneInfo LocalTimeZone => Zone;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan span)
        {
            _ticks += span.Ticks;
            _now += span;
        }
    }
}
