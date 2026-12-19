using System.Globalization;
using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

public sealed class ClockSourceTests
{
    // Friday 4 December 2026, 13:20:05 UTC: 14:20:05 in the test clock's time zone (UTC+1).
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 13, 20, 5, TimeSpan.Zero);

    [Fact]
    public void A_new_clock_shows_the_local_time_to_the_second()
    {
        var clock = Clock(new ManualClock(Now));

        Assert.Equal("14:20:05", clock.Format());
        Assert.Equal(TimeSpan.FromMilliseconds(100), clock.RefreshInterval);
    }

    [Theory]
    [InlineData(true, true, "14:20:05")]
    [InlineData(true, false, "14:20")]
    [InlineData(false, true, "2:20:05 PM")]
    [InlineData(false, false, "2:20 PM")]
    public void The_time_reads_in_24_or_12_hours_with_or_without_seconds(bool use24Hour, bool seconds, string expected)
    {
        var clock = Clock(new ManualClock(Now), new ClockSettings { Use24Hour = use24Hour, ShowSeconds = seconds });

        Assert.Equal(expected, clock.Format());
    }

    [Theory]
    [InlineData(23, "12:00 AM")]
    [InlineData(4, "5:30 AM")]
    [InlineData(11, "12:00 PM")]
    public void Twelve_hours_mark_the_morning_and_the_afternoon(int utcHour, string expected)
    {
        var minutes = utcHour == 4 ? 30 : 0;
        var clock = Clock(
            new ManualClock(new DateTimeOffset(2026, 12, 4, utcHour, minutes, 0, TimeSpan.Zero)),
            new ClockSettings { Use24Hour = false, ShowSeconds = false });

        Assert.Equal(expected, clock.Format());
    }

    [Theory]
    [InlineData(ClockContent.Date, ClockDateStyle.Long, "vendredi 4 décembre 2026")]
    [InlineData(ClockContent.Date, ClockDateStyle.Short, "04/12/2026")]
    [InlineData(ClockContent.DateAndTime, ClockDateStyle.Short, "04/12/2026 14:20:05")]
    public void The_date_shows_alone_or_with_the_time(ClockContent content, ClockDateStyle style, string expected)
    {
        var clock = Clock(new ManualClock(Now), new ClockSettings { Content = content, DateStyle = style });

        Assert.Equal(expected, clock.Format());
    }

    [Fact]
    public void Day_and_month_names_follow_the_app_whatever_language_windows_is_in()
    {
        var culture = CultureInfo.CurrentCulture;
        var uiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");

            var clock = Clock(new ManualClock(Now), new ClockSettings { Content = ClockContent.Date });

            Assert.Equal("vendredi 4 décembre 2026", clock.Format());
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    [Fact]
    public void Prefix_and_suffix_surround_the_time()
    {
        var clock = Clock(new ManualClock(Now), new ClockSettings { Prefix = "Il est ", Suffix = " à Paris", ShowSeconds = false });

        Assert.Equal("Il est 14:20 à Paris", clock.Format());
    }

    [Fact]
    public void Another_time_zone_shows_its_own_time()
    {
        var clock = Clock(new ManualClock(Now), new ClockSettings { TimeZoneId = "Tokyo Standard Time" });

        Assert.Equal("22:20:05", clock.Format());
        Assert.False(clock.HasZoneError);
        Assert.Equal("Tokyo Standard Time", clock.SelectedZone?.Id);
    }

    [Theory]
    // Spring: at 01:00 UTC, Paris jumps from 02:00 to 03:00.
    [InlineData("2026-03-29T00:59:59Z", "01:59:59", "03:00:00")]
    // Autumn: at 01:00 UTC, Paris goes back from 03:00 to 02:00.
    [InlineData("2026-10-25T00:59:59Z", "02:59:59", "02:00:00")]
    public void A_time_zone_with_daylight_saving_time_switches_at_the_transition(string utc, string before, string after)
    {
        var time = new ManualClock(DateTimeOffset.Parse(utc, CultureInfo.InvariantCulture));
        var clock = Clock(time, new ClockSettings { TimeZoneId = "Romance Standard Time" });

        Assert.Equal(before, clock.Format());
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(after, clock.Format());
    }

    [Fact]
    public void A_time_zone_this_computer_does_not_know_is_reported_and_the_local_time_shown()
    {
        var clock = Clock(new ManualClock(Now), new ClockSettings { TimeZoneId = "Mars/Olympus Mons" });

        Assert.True(clock.HasZoneError);
        Assert.Contains("Mars/Olympus Mons", clock.ZoneError);
        Assert.Equal("14:20:05", clock.Format());

        // Picking another one clears it.
        clock.SelectedZone = clock.Zones[0];
        Assert.False(clock.HasZoneError);
    }

    [Fact]
    public void The_local_time_zone_comes_first_and_every_system_zone_follows()
    {
        var clock = Clock(new ManualClock(Now));

        Assert.Equal("", clock.Zones[0].Id);
        Assert.StartsWith("Heure locale", clock.Zones[0].Label);
        Assert.Same(clock.Zones[0], clock.SelectedZone);
        Assert.Equal(TimeZoneInfo.GetSystemTimeZones().Count + 1, clock.Zones.Count);
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var time = new ManualClock(Now);
        var source = ClockSource(null);
        var clock = Clock(time, source);

        clock.ShowsDateAndTime = true;
        clock.ShortDate = true;
        clock.Use12Hour = true;
        clock.ShowSeconds = false;
        clock.SelectedZone = clock.Zones.Single(zone => zone.Id == "Tokyo Standard Time");

        var saved = ClockSettings.FromJson(source.CustomSource!.Settings);
        Assert.Equal(ClockContent.DateAndTime, saved.Content);
        Assert.Equal("Tokyo Standard Time", saved.TimeZoneId);
        Assert.Equal("04/12/2026 10:20 PM", Clock(time, source).Format());
    }

    [Fact]
    public void Settings_that_cannot_be_read_fall_back_on_the_defaults()
    {
        Assert.Equal(ClockSettings.Default, ClockSettings.FromJson(null));
        Assert.Equal(ClockSettings.Default, ClockSettings.FromJson(new JsonObject { ["content"] = "sundial" }));

        var settings = new ClockSettings
        {
            TimeZoneId = "Tokyo Standard Time",
            Content = ClockContent.Date,
            Use24Hour = false,
            ShowSeconds = false,
            DateStyle = ClockDateStyle.Short,
            Prefix = "<",
            Suffix = ">"
        };
        Assert.Equal(settings, ClockSettings.FromJson(settings.ToJson()));
    }

    [Fact]
    public void The_text_is_sent_when_the_second_changes_and_a_format_change_shows_at_once()
    {
        var definition = new SourceDefinition
        {
            Name = "Horloge",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = ClockSourceViewModel.Key }
        };
        var (workspace, _) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        var time = new ManualClock(Now);
        using var host = new CustomSourceHost(
            workspace, runtime, CustomSourceCatalog.Builtin, time: time, scheduleTicks: (_, _) => new NoTicks());
        var clock = (ClockSourceViewModel)Assert.Single(host.Sources);
        Assert.Equal(TimeSpan.FromMilliseconds(100), host.TickInterval);

        // Ten ticks within the same second send nothing new.
        for (var tick = 0; tick < 9; tick++)
        {
            time.Advance(TimeSpan.FromMilliseconds(100));
            host.Tick();
        }
        Assert.Equal(["14:20:05"], runtime.Updates.Select(update => update.Settings.Text));

        time.Advance(TimeSpan.FromMilliseconds(100));
        host.Tick();
        Assert.Equal("14:20:06", runtime.Updates[^1].Settings.Text);

        // No waiting for the next tick.
        clock.ShowSeconds = false;
        Assert.Equal("14:20", runtime.Updates[^1].Settings.Text);
    }

    [Fact]
    public void The_clock_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        Assert.Same(ClockSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(ClockSourceViewModel.Key));

        var source = ClockSource(null);
        Assert.Equal("Horloge", source.Type);
        Assert.Equal(SourceIcons.Clock, source.IconPath);
    }

    private static SourceItemViewModel ClockSource(ClockSettings? settings) => new(new SourceDefinition
    {
        Name = "Horloge",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = ClockSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static ClockSourceViewModel Clock(ManualClock time, ClockSettings? settings = null) => Clock(time, ClockSource(settings));

    private static ClockSourceViewModel Clock(ManualClock time, SourceItemViewModel source)
    {
        var kind = ClockSourceViewModel.Kind;
        return (ClockSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, time));
    }

    private sealed class NoTicks : IDisposable
    {
        public void Dispose()
        {
        }
    }

    /// <summary>A wall clock that moves when the test says so, in a fixed time zone one hour ahead of UTC.</summary>
    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private static readonly TimeZoneInfo Zone =
            TimeZoneInfo.CreateCustomTimeZone("Castor test", TimeSpan.FromHours(1), "Heure de test", "Heure de test");

        private DateTimeOffset _now = now;

        public override TimeZoneInfo LocalTimeZone => Zone;
        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan span) => _now += span;
    }
}
