using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

public sealed class TickerSourceTests
{
    [Fact]
    public void A_ticker_starts_on_its_first_message_and_rotates_while_it_has_several()
    {
        var ticker = Ticker(new ManualClock(), Settings("Alpha", "Bravo"));

        Assert.Equal("Alpha", ticker.Format());
        Assert.Equal(TimeSpan.FromMilliseconds(100), ticker.RefreshInterval);
        Assert.Equal("Message 1 sur 2", ticker.Status);
    }

    [Fact]
    public void Messages_rotate_at_their_own_durations_in_order()
    {
        var time = new ManualClock();
        var settings = Settings("Alpha", "Bravo", "Charlie");
        settings = settings with
        {
            DurationSeconds = 8,
            Messages = [settings.Messages[0], settings.Messages[1] with { DurationSeconds = 3 }, settings.Messages[2]]
        };
        var ticker = Ticker(time, settings);

        Assert.Equal("Alpha", After(ticker, time, 7.9));
        Assert.Equal("Bravo", After(ticker, time, 0.1));
        Assert.Equal("Bravo", After(ticker, time, 2.9));
        Assert.Equal("Charlie", After(ticker, time, 0.1));
        Assert.Equal("Alpha", After(ticker, time, 8));
    }

    [Fact]
    public void A_late_tick_never_shortens_the_messages_after_it()
    {
        var time = new ManualClock();
        var ticker = Ticker(time, Settings("Alpha", "Bravo", "Charlie") with { DurationSeconds = 8 });

        // One tick 20 s late: Alpha until 8, Bravo until 16, Charlie since 16.
        Assert.Equal("Charlie", After(ticker, time, 20));
        Assert.Equal("Charlie", After(ticker, time, 3.9));
        Assert.Equal("Alpha", After(ticker, time, 0.1));
    }

    [Fact]
    public void A_pause_keeps_the_message_on_screen_and_a_resume_gives_it_its_full_time()
    {
        var time = new ManualClock();
        var ticker = Ticker(time, Settings("Alpha", "Bravo") with { DurationSeconds = 8 });
        After(ticker, time, 5);

        ticker.TogglePauseCommand.Execute(null);
        Assert.True(ticker.IsPaused);
        Assert.Null(ticker.RefreshInterval);
        Assert.Equal("Reprendre", ticker.PauseLabel);
        Assert.Equal("Message 1 sur 2 · en pause", ticker.Status);
        Assert.Equal("Alpha", After(ticker, time, 100));

        ticker.TogglePauseCommand.Execute(null);
        Assert.Equal("Alpha", After(ticker, time, 7.9));
        Assert.Equal("Bravo", After(ticker, time, 0.1));
    }

    [Fact]
    public void Next_previous_and_show_now_jump_and_restart_the_time()
    {
        var time = new ManualClock();
        var ticker = Ticker(time, Settings("Alpha", "Bravo", "Charlie") with { DurationSeconds = 8 });
        After(ticker, time, 6);

        ticker.NextCommand.Execute(null);
        Assert.Equal("Bravo", ticker.Format());
        Assert.Equal("Bravo", After(ticker, time, 7.9));

        ticker.PreviousCommand.Execute(null);
        ticker.PreviousCommand.Execute(null);
        Assert.Equal("Charlie", ticker.Format());

        ticker.Messages[1].ShowNowCommand.Execute(null);
        Assert.Equal("Bravo", ticker.Format());
        Assert.True(ticker.Messages[1].IsCurrent);
        Assert.False(ticker.Messages[2].IsCurrent);
    }

    [Fact]
    public void A_jump_while_paused_stays_paused()
    {
        var time = new ManualClock();
        var ticker = Ticker(time, Settings("Alpha", "Bravo", "Charlie"));
        ticker.TogglePauseCommand.Execute(null);

        ticker.NextCommand.Execute(null);

        Assert.True(ticker.IsPaused);
        Assert.Equal("Bravo", After(ticker, time, 60));
    }

    [Fact]
    public void Disabled_and_empty_messages_are_skipped()
    {
        var time = new ManualClock();
        var settings = Settings("Alpha", "Bravo", "  ", "Delta") with { DurationSeconds = 1 };
        settings = settings with { Messages = [settings.Messages[0], settings.Messages[1] with { Enabled = false }, settings.Messages[2], settings.Messages[3]] };
        var ticker = Ticker(time, settings);

        Assert.Equal("Delta", After(ticker, time, 1));
        Assert.Equal("Alpha", After(ticker, time, 1));
        Assert.Equal("Message 1 sur 2", ticker.Status);
        Assert.False(ticker.Messages[1].CanShow);
        Assert.False(ticker.Messages[2].CanShow);
    }

    [Fact]
    public void Disabling_emptying_or_removing_the_message_on_screen_shows_the_next_one_at_once()
    {
        var ticker = Ticker(new ManualClock(), Settings("Alpha", "Bravo", "Charlie", "Delta"));

        ticker.Messages[0].Enabled = false;
        Assert.Equal("Bravo", ticker.Format());

        ticker.Messages[1].Text = "";
        Assert.Equal("Charlie", ticker.Format());

        ticker.Messages[2].RemoveCommand.Execute(null);
        Assert.Equal("Delta", ticker.Format());
        Assert.Equal(3, ticker.Messages.Count);
    }

    [Fact]
    public void Editing_the_message_on_screen_shows_the_edit_at_once()
    {
        var ticker = Ticker(new ManualClock(), Settings("Alpha", "Bravo"));

        ticker.Messages[0].Text = "Alpha !";

        Assert.Equal("Alpha !", ticker.Format());
    }

    [Fact]
    public void Without_a_message_to_show_the_text_is_emptied()
    {
        var ticker = Ticker(new ManualClock(), Settings("Alpha"));
        Assert.Null(ticker.RefreshInterval);

        ticker.Messages[0].RemoveCommand.Execute(null);

        Assert.Equal("", ticker.Format());
        Assert.True(ticker.HasNothingToShow);
        Assert.Equal("Aucun message : rien n'est affiché.", ticker.Status);

        ticker.NewMessage = "Bienvenue";
        ticker.AddCommand.Execute(null);
        Assert.Equal("Bienvenue", ticker.Format());
        Assert.Equal("", ticker.NewMessage);
    }

    [Fact]
    public void A_blank_new_message_is_not_added()
    {
        var ticker = Ticker(new ManualClock());

        ticker.NewMessage = "   ";
        ticker.AddCommand.Execute(null);

        Assert.Empty(ticker.Messages);
        Assert.Equal("Aucun message : rien n'est affiché.", ticker.Status);
    }

    [Fact]
    public void A_second_message_gives_the_first_one_its_full_time()
    {
        var time = new ManualClock();
        var ticker = Ticker(time, Settings("Alpha") with { DurationSeconds = 8 });
        time.Advance(TimeSpan.FromMinutes(5));

        ticker.NewMessage = "Bravo";
        ticker.AddCommand.Execute(null);

        Assert.Equal("Alpha", After(ticker, time, 7.9));
        Assert.Equal("Bravo", After(ticker, time, 0.1));
    }

    [Fact]
    public void Moving_messages_keeps_the_one_on_screen_and_changes_what_comes_next()
    {
        var time = new ManualClock();
        var ticker = Ticker(time, Settings("Alpha", "Bravo", "Charlie") with { DurationSeconds = 1 });

        ticker.Messages[2].MoveUpCommand.Execute(null);

        Assert.Equal(["Alpha", "Charlie", "Bravo"], ticker.Messages.Select(message => message.Text));
        Assert.Equal("Alpha", ticker.Format());
        Assert.Equal("Charlie", After(ticker, time, 1));
        Assert.False(ticker.Messages[0].CanMoveUp);
        Assert.False(ticker.Messages[2].CanMoveDown);
    }

    [Fact]
    public void Shuffled_shows_every_message_once_per_round_and_never_twice_in_a_row()
    {
        var names = new[] { "Alpha", "Bravo", "Charlie", "Delta" };
        var ticker = Ticker(new ManualClock(), Settings(names) with { Order = TickerOrder.Shuffled });

        var shown = new List<string> { ticker.Format() };
        for (var jump = 0; jump < 40; jump++)
        {
            ticker.NextCommand.Execute(null);
            shown.Add(ticker.Format());
        }

        for (var index = 1; index < shown.Count; index++) Assert.NotEqual(shown[index - 1], shown[index]);
        // After the first message, each round of four shows all four.
        for (var round = 1; round + names.Length <= shown.Count; round += names.Length)
        {
            Assert.Equal(names.Length, shown.Skip(round).Take(names.Length).Distinct().Count());
        }
    }

    [Fact]
    public void Previous_in_shuffled_order_goes_back_to_what_was_shown()
    {
        var ticker = Ticker(new ManualClock(), Settings("Alpha", "Bravo", "Charlie", "Delta") with { Order = TickerOrder.Shuffled });
        var first = ticker.Format();
        ticker.NextCommand.Execute(null);
        var second = ticker.Format();
        ticker.NextCommand.Execute(null);

        ticker.PreviousCommand.Execute(null);
        Assert.Equal(second, ticker.Format());
        ticker.PreviousCommand.Execute(null);
        Assert.Equal(first, ticker.Format());
    }

    [Fact]
    public void The_prefix_and_its_separator_come_before_every_message()
    {
        var ticker = Ticker(new ManualClock(), Settings("Suivez-nous") with { Prefix = "INFO" });
        Assert.Equal("INFO • Suivez-nous", ticker.Format());

        ticker.Separator = " | ";
        Assert.Equal("INFO | Suivez-nous", ticker.Format());

        ticker.Prefix = "";
        Assert.Equal("Suivez-nous", ticker.Format());
    }

    [Fact]
    public void The_message_on_screen_and_the_pause_are_restored()
    {
        var time = new ManualClock();
        var settings = Settings("Alpha", "Bravo", "Charlie");
        var ticker = Ticker(time, settings);
        ticker.NextCommand.Execute(null);
        ticker.TogglePauseCommand.Execute(null);
        var state = ticker.SaveState()!;

        var restored = Ticker(time, settings);
        restored.RestoreState(state);

        Assert.Equal("Bravo", restored.Format());
        Assert.True(restored.IsPaused);
        Assert.True(restored.Messages[1].IsCurrent);

        // A message gone since starts the rotation over.
        var other = Ticker(time, Settings("Delta"));
        other.RestoreState(state);
        Assert.Equal("Delta", other.Format());
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var time = new ManualClock();
        var source = TickerSource(null);
        var ticker = Ticker(time, source);

        ticker.NewMessage = "Alpha";
        ticker.AddCommand.Execute(null);
        ticker.NewMessage = "Bravo";
        ticker.AddCommand.Execute(null);
        ticker.Messages[1].DurationSeconds = 3;
        ticker.Messages[0].Enabled = false;
        ticker.DurationSeconds = 12;
        ticker.IsShuffled = true;
        ticker.Prefix = "INFO";

        var saved = TickerSettings.FromJson(source.CustomSource!.Settings);
        Assert.Equal(ticker.Settings, saved);
        Assert.Equal(["Alpha", "Bravo"], saved.Messages.Select(message => message.Text));
        Assert.False(saved.Messages[0].Enabled);
        Assert.Equal(3, saved.Messages[1].DurationSeconds);
        Assert.Equal(TickerOrder.Shuffled, saved.Order);
        Assert.Equal("INFO • Bravo", Ticker(time, source).Format());

        // Emptied, a message's duration is the ticker's again.
        ticker.Messages[1].DurationSeconds = null;
        Assert.Null(ticker.Settings.Messages[1].DurationSeconds);
    }

    [Fact]
    public void Settings_are_brought_back_in_range()
    {
        var id = Guid.NewGuid();
        var settings = new TickerSettings
        {
            DurationSeconds = 0,
            Messages =
            [
                new TickerMessage { Id = id, Text = "A", DurationSeconds = 100_000 },
                new TickerMessage { Id = id, Text = "B" },
                new TickerMessage { Id = Guid.Empty, Text = "C" }
            ]
        }.Normalized();

        Assert.Equal(TickerSettings.MinDuration, settings.DurationSeconds);
        Assert.Equal(TickerSettings.MaxDuration, settings.Messages[0].DurationSeconds);
        Assert.Equal(3, settings.Messages.Select(message => message.Id).Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, settings.Messages.Select(message => message.Id));
    }

    [Fact]
    public void Settings_that_cannot_be_read_fall_back_on_the_defaults()
    {
        Assert.Equal(TickerSettings.Default, TickerSettings.FromJson(null));
        Assert.Equal(TickerSettings.Default, TickerSettings.FromJson(new JsonObject { ["order"] = "backwards" }));

        var settings = Settings("Alpha", "Bravo") with
        {
            DurationSeconds = 5,
            Order = TickerOrder.Shuffled,
            Prefix = "INFO",
            Separator = " - "
        };
        Assert.Equal(settings, TickerSettings.FromJson(settings.ToJson()));
    }

    [Fact]
    public void The_rotation_reaches_the_engine_on_the_tick_and_never_makes_the_scenes_unsaved()
    {
        var definition = new SourceDefinition
        {
            Name = "Annonces",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = TickerSourceViewModel.Key, Settings = (Settings("Alpha", "Bravo") with { DurationSeconds = 2 }).ToJson() }
        };
        var (workspace, scene) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        var time = new ManualClock();
        using var host = new CustomSourceHost(
            workspace, runtime, CustomSourceCatalog.Builtin, time: time, scheduleTicks: (_, _) => new NoTicks());
        var ticker = (TickerSourceViewModel)Assert.Single(host.Sources);
        var saved = scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString();
        Assert.Equal(TimeSpan.FromMilliseconds(100), host.TickInterval);

        time.Advance(TimeSpan.FromSeconds(2));
        host.Tick();
        Assert.Equal(["Alpha", "Bravo"], runtime.Updates.Select(update => update.Settings.Text));
        Assert.Equal(saved, scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString());

        // Paused, nothing needs a tick.
        ticker.TogglePauseCommand.Execute(null);
        Assert.Null(host.TickInterval);
    }

    [Fact]
    public void The_ticker_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        Assert.Same(TickerSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(TickerSourceViewModel.Key));

        var source = TickerSource(null);
        Assert.Equal("Annonces", source.Type);
        Assert.Equal(SourceIcons.Ticker, source.IconPath);
    }

    private static TickerSettings Settings(params string[] messages) =>
        new() { Messages = messages.Select(text => new TickerMessage { Text = text }).ToList() };

    // Moves the clock on, ticks, and reads what is shown.
    private static string After(TickerSourceViewModel ticker, ManualClock time, double seconds)
    {
        time.Advance(TimeSpan.FromSeconds(seconds));
        ticker.Advance();
        return ticker.Format();
    }

    private static SourceItemViewModel TickerSource(TickerSettings? settings) => new(new SourceDefinition
    {
        Name = "Annonces",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = TickerSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static TickerSourceViewModel Ticker(ManualClock time, TickerSettings? settings = null) => Ticker(time, TickerSource(settings));

    private static TickerSourceViewModel Ticker(ManualClock time, SourceItemViewModel source)
    {
        var kind = TickerSourceViewModel.Kind;
        return (TickerSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, time));
    }

    private sealed class NoTicks : IDisposable
    {
        public void Dispose()
        {
        }
    }

    /// <summary>A monotonic clock that moves when the test says so.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan span) => _ticks += span.Ticks;
    }
}
