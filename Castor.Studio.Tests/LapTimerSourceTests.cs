using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

public sealed class LapTimerSourceTests
{
    [Fact]
    public void A_new_lap_timer_is_ready_at_zero_with_nothing_to_remember()
    {
        var timer = LapTimer(new ManualClock());

        Assert.Equal("00:00.0", timer.Format());
        Assert.Equal("Prêt", timer.Status);
        Assert.Equal("Démarrer", timer.StartLabel);
        Assert.False(timer.CanLap);
        Assert.False(timer.CanReset);
        Assert.Null(timer.SaveState());
        Assert.Null(timer.RefreshInterval);
    }

    [Fact]
    public void A_lap_records_the_time_shown_at_the_click_and_the_best_lap_is_marked()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock);

        timer.StartPauseCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(100), timer.RefreshInterval);
        clock.Advance(TimeSpan.FromMilliseconds(12340));
        var shown = timer.Format();
        timer.LapCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(10));
        timer.LapCommand.Execute(null);

        Assert.Equal("00:12.3", shown);
        Assert.Equal(["Tour 2", "Tour 1"], timer.Laps.Select(lap => lap.Label));
        Assert.Equal(shown, timer.Laps[1].Time);
        Assert.Equal("00:10.0", timer.Laps[0].Time);
        Assert.Equal("00:22.3", timer.Laps[0].Split);
        Assert.True(timer.Laps[0].IsBest);
        Assert.False(timer.Laps[1].IsBest);
        Assert.Equal("Tour 3 en cours · meilleur tour 00:10.0", timer.Status);
    }

    [Fact]
    public void A_pause_is_left_out_of_the_lap_it_falls_in()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock);
        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(5));

        timer.StartPauseCommand.Execute(null);
        Assert.Equal("Reprendre", timer.StartLabel);
        Assert.False(timer.CanLap);
        Assert.Null(timer.RefreshInterval);
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal("00:05.0", timer.Format());

        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(3));
        timer.LapCommand.Execute(null);

        Assert.Equal("00:08.0", Assert.Single(timer.Laps).Time);
    }

    [Fact]
    public void The_template_reads_the_lap_the_last_and_best_laps_and_the_difference()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock, new LapTimerSettings
        {
            Template = "{time} — Tour {lap} · {last} · {best} {delta}",
            References = [TimeSpan.FromSeconds(10)]
        });
        timer.StartPauseCommand.Execute(null);

        Assert.Equal("00:00.0 — Tour 1 · — · — ", timer.Format());

        clock.Advance(TimeSpan.FromMilliseconds(10420));
        timer.LapCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(9));
        timer.LapCommand.Execute(null);

        // Lap 2 has no reference: no difference to show.
        Assert.Equal("00:19.4 — Tour 3 · 00:09.0 · 00:09.0 ", timer.Format());
    }

    [Fact]
    public void Each_lap_is_compared_with_its_own_reference()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock, new LapTimerSettings { References = [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10)] });
        timer.StartPauseCommand.Execute(null);

        clock.Advance(TimeSpan.FromMilliseconds(10420));
        timer.LapCommand.Execute(null);
        clock.Advance(TimeSpan.FromMilliseconds(8900));
        timer.LapCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(12));
        timer.LapCommand.Execute(null);

        var (third, second, first) = (timer.Laps[0], timer.Laps[1], timer.Laps[2]);
        Assert.Equal("+0.42", first.Delta);
        Assert.True(first.IsBehind);
        Assert.Equal("-1.10", second.Delta);
        Assert.True(second.IsAhead);
        Assert.Equal("", third.Delta);
        Assert.False(third.IsAhead || third.IsBehind);
    }

    [Fact]
    public void The_last_laps_show_on_lines_of_their_own_in_the_order_they_were_run()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock, new LapTimerSettings { Lines = 2, References = [TimeSpan.Zero, TimeSpan.FromSeconds(3)] });
        timer.StartPauseCommand.Execute(null);
        foreach (var seconds in new[] { 1, 2, 4 })
        {
            clock.Advance(TimeSpan.FromSeconds(seconds));
            timer.LapCommand.Execute(null);
        }

        Assert.Equal("00:07.0\nTour 2 · 00:02.0 · -1.00\nTour 3 · 00:04.0", timer.Format());
    }

    [Fact]
    public void Reset_clears_the_laps_only_once_confirmed()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock);
        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(4));
        timer.LapCommand.Execute(null);
        timer.LapCommand.Execute(null);

        timer.ResetCommand.Execute(null);
        Assert.True(timer.IsConfirmingReset);
        Assert.Equal("Effacer les 2 tours enregistrés ?", timer.ResetQuestion);
        Assert.Equal(2, timer.Laps.Count);

        timer.CancelResetCommand.Execute(null);
        Assert.False(timer.IsConfirmingReset);
        Assert.Equal(2, timer.Laps.Count);

        timer.ResetCommand.Execute(null);
        timer.ConfirmResetCommand.Execute(null);
        Assert.False(timer.IsConfirmingReset);
        Assert.Empty(timer.Laps);
        Assert.Equal("00:00.0", timer.Format());
        Assert.Equal("Prêt", timer.Status);
        Assert.Null(timer.SaveState());
    }

    [Fact]
    public void Without_a_lap_to_lose_reset_needs_no_confirmation()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock);
        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(4));

        timer.ResetCommand.Execute(null);

        Assert.False(timer.IsConfirmingReset);
        Assert.Equal("00:00.0", timer.Format());
        Assert.Equal("Démarrer", timer.StartLabel);
    }

    [Fact]
    public void A_running_lap_timer_resumes_at_the_right_time_after_a_restart()
    {
        var clock = new ManualClock();
        var source = LapTimerSource(null);
        var timer = LapTimer(clock, source);
        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(20));
        timer.LapCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(5));
        var state = timer.SaveState()!;

        // Closed for a minute.
        clock.Advance(TimeSpan.FromMinutes(1));
        var restored = LapTimer(clock, source);
        restored.RestoreState(state);

        Assert.Equal("01:25.0", restored.Format());
        Assert.True(restored.IsRunning);
        Assert.Equal("00:20.0", Assert.Single(restored.Laps).Time);
        clock.Advance(TimeSpan.FromSeconds(1));
        restored.LapCommand.Execute(null);
        Assert.Equal("01:06.0", restored.Laps[0].Time);
    }

    [Fact]
    public void A_paused_lap_timer_comes_back_where_it_stopped()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock);
        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromSeconds(9));
        timer.StartPauseCommand.Execute(null);
        var state = timer.SaveState()!;

        clock.Advance(TimeSpan.FromHours(2));
        var restored = LapTimer(clock);
        restored.RestoreState(state);

        Assert.Equal("00:09.0", restored.Format());
        Assert.Equal("Reprendre", restored.StartLabel);
        Assert.Throws<FormatException>(() => restored.RestoreState(new JsonObject { ["phase"] = "Flying" }));
        Assert.Throws<FormatException>(() => restored.RestoreState(new JsonObject { ["phase"] = "Paused" }));
    }

    [Fact]
    public void References_are_typed_one_per_line_and_a_line_that_is_no_time_is_reported()
    {
        var timer = LapTimer(new ManualClock());

        timer.ReferencesText = "1:23.45\n\n83,4\n";
        Assert.False(timer.HasReferenceError);
        Assert.Equal([TimeSpan.FromMilliseconds(83450), TimeSpan.FromMilliseconds(83400)], timer.Settings.References);

        timer.ReferencesText = "1:23.45\nvite";
        Assert.True(timer.HasReferenceError);
        Assert.Contains("Ligne 2", timer.ReferenceError);
        Assert.Equal("1:23.45\nvite", timer.ReferencesText);
        Assert.Equal(2, timer.Settings.References.Count);

        timer.ReferencesText = "";
        Assert.False(timer.HasReferenceError);
        Assert.Empty(timer.Settings.References);
    }

    [Fact]
    public void The_laps_of_a_run_become_the_references()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock);
        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromMilliseconds(61500));
        timer.LapCommand.Execute(null);
        clock.Advance(TimeSpan.FromMilliseconds(42100));
        timer.LapCommand.Execute(null);

        timer.UseAsReferenceCommand.Execute(null);

        Assert.Equal("1:01.50\n42.10", timer.ReferencesText);
        Assert.Equal("+0.00", timer.Laps[0].Delta);
    }

    [Fact]
    public void An_invalid_template_is_reported_in_the_dock_and_never_shown()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock, new LapTimerSettings { Template = "{time} Tour {lap}" });

        timer.Template = "{time} Tour {tour}";

        Assert.True(timer.HasTemplateError);
        Assert.Contains("{tour}", timer.TemplateError);
        Assert.Equal("00:00.0 Tour 1", timer.Format());
    }

    [Fact]
    public void The_format_applies_to_the_time_and_the_laps()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock);
        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromMinutes(61) + TimeSpan.FromMilliseconds(2500));
        timer.LapCommand.Execute(null);

        timer.ShowsHours = true;
        timer.ShowTenths = false;

        Assert.Equal("01:01:02", timer.Format());
        Assert.Equal("01:01:02", timer.Laps[0].Time);
    }

    [Fact]
    public void The_laps_are_exported_one_per_row()
    {
        var clock = new ManualClock();
        var timer = LapTimer(clock, new LapTimerSettings { References = [TimeSpan.FromSeconds(60)] });
        timer.StartPauseCommand.Execute(null);
        clock.Advance(TimeSpan.FromMilliseconds(61250));
        timer.LapCommand.Execute(null);
        clock.Advance(TimeSpan.FromMilliseconds(58500));
        timer.LapCommand.Execute(null);

        Assert.Equal(
            "Tour;Temps du tour;Temps cumulé;Référence;Écart\r\n" +
            "1;1:01.25;1:01.25;1:00.00;+1.25\r\n" +
            "2;58.50;1:59.75;;\r\n",
            timer.ExportCsv());

        timer.ReportExport("tours.csv", null);
        Assert.Equal("Tours exportés dans tours.csv.", timer.ExportMessage);
        timer.ReportExport("tours.csv", "Accès refusé.");
        Assert.True(timer.ExportFailed);
    }

    [Theory]
    [InlineData("83.4", 83_400)]
    [InlineData("1:23.45", 83_450)]
    [InlineData("1:02:03", 3_723_000)]
    [InlineData("0,5", 500)]
    [InlineData("90:00", 5_400_000)]
    public void Times_are_read_as_people_write_them(string text, long milliseconds)
    {
        Assert.True(LapTimes.TryParse(text, out var value));
        Assert.Equal(TimeSpan.FromMilliseconds(milliseconds), value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("vite")]
    [InlineData("1:75")]
    [InlineData("1:60:00")]
    [InlineData("-3")]
    [InlineData("0")]
    [InlineData("1:2:3:4")]
    public void What_is_no_time_is_not_read(string text) => Assert.False(LapTimes.TryParse(text, out _));

    [Fact]
    public void Times_are_written_to_the_hundredth()
    {
        Assert.Equal("42.10", LapTimes.Precise(TimeSpan.FromMilliseconds(42100)));
        Assert.Equal("1:23.45", LapTimes.Precise(TimeSpan.FromMilliseconds(83450)));
        Assert.Equal("1:02:03.40", LapTimes.Precise(TimeSpan.FromMilliseconds(3723400)));
        Assert.Equal("-1.10", LapTimes.Difference(TimeSpan.FromMilliseconds(-1100)));
        Assert.Equal("+0.42", LapTimes.Difference(TimeSpan.FromMilliseconds(420)));
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var source = LapTimerSource(null);
        var timer = LapTimer(new ManualClock(), source);

        timer.Template = "{time} ({lap})";
        timer.ShowsHours = true;
        timer.ShowTenths = false;
        timer.Lines = 3;
        timer.ReferencesText = "1:00\n59.5";

        var saved = LapTimerSettings.FromJson(source.CustomSource!.Settings);
        Assert.Equal(timer.Settings, saved);
        Assert.Equal([TimeSpan.FromSeconds(60), TimeSpan.FromMilliseconds(59500)], saved.References);
        Assert.Equal("1:00.00\n59.50", LapTimer(new ManualClock(), source).ReferencesText);
    }

    [Fact]
    public void Settings_that_cannot_be_read_fall_back_on_the_defaults()
    {
        Assert.Equal(LapTimerSettings.Default, LapTimerSettings.FromJson(null));
        Assert.Equal(LapTimerSettings.Default, LapTimerSettings.FromJson(new JsonObject { ["format"] = "days" }));
        Assert.Equal(LapTimerSettings.MaxLines, new LapTimerSettings { Lines = 50 }.Normalized().Lines);

        var settings = new LapTimerSettings { Lines = 2, References = [TimeSpan.FromMilliseconds(83450)] };
        Assert.Equal(settings, LapTimerSettings.FromJson(settings.ToJson()));
    }

    [Fact]
    public void A_lap_reaches_the_engine_at_once_and_the_run_never_makes_the_scenes_unsaved()
    {
        var clock = new ManualClock();
        var definition = new SourceDefinition
        {
            Name = "Chrono",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = LapTimerSourceViewModel.Key, Settings = new LapTimerSettings { Lines = 1 }.ToJson() }
        };
        var (workspace, scene) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        using var host = new CustomSourceHost(
            workspace, runtime, CustomSourceCatalog.Builtin, time: clock, scheduleTicks: (_, _) => new NoTicks());
        var timer = (LapTimerSourceViewModel)Assert.Single(host.Sources);
        var saved = scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString();

        timer.StartPauseCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(100), host.TickInterval);
        clock.Advance(TimeSpan.FromSeconds(3));
        timer.LapCommand.Execute(null);

        Assert.Equal("00:03.0\nTour 1 · 00:03.0", runtime.Updates[^1].Settings.Text);
        Assert.Equal(saved, scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString());

        timer.StartPauseCommand.Execute(null);
        Assert.Null(host.TickInterval);
    }

    [Fact]
    public void The_lap_timer_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        Assert.Same(LapTimerSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(LapTimerSourceViewModel.Key));

        var source = LapTimerSource(null);
        Assert.Equal("Chrono au tour", source.Type);
        Assert.Equal(SourceIcons.LapTimer, source.IconPath);
    }

    private static SourceItemViewModel LapTimerSource(LapTimerSettings? settings) => new(new SourceDefinition
    {
        Name = "Chrono",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = LapTimerSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static LapTimerSourceViewModel LapTimer(ManualClock clock, LapTimerSettings? settings = null) =>
        LapTimer(clock, LapTimerSource(settings));

    private static LapTimerSourceViewModel LapTimer(ManualClock clock, SourceItemViewModel source)
    {
        var kind = LapTimerSourceViewModel.Kind;
        return (LapTimerSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, clock));
    }

    private sealed class NoTicks : IDisposable
    {
        public void Dispose()
        {
        }
    }

    /// <summary>A wall and monotonic clock that move when the test says so.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 4, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now.UtcTicks;

        public void Advance(TimeSpan span) => _now += span;
    }
}
