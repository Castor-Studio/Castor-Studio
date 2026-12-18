using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

public sealed class QuickMessageSourceTests
{
    [Fact]
    public void Nothing_is_on_screen_at_first()
    {
        var quick = Quick(new ManualClock(), Settings());

        Assert.False(quick.IsShown);
        Assert.Equal("Rien à l'écran", quick.Status);
        Assert.Null(quick.RefreshInterval);
        Assert.All(quick.Messages, message => Assert.Equal("▶", message.ToggleLabel));
    }

    [Fact]
    public void One_click_shows_a_prepared_message_and_a_second_click_hides_it()
    {
        var quick = Quick(new ManualClock(), Settings());

        quick.Messages[0].ToggleCommand.Execute(null);
        Assert.True(quick.IsShown);
        Assert.Equal("On revient dans 5 minutes", quick.Format());
        Assert.True(quick.Messages[0].IsOnScreen);
        Assert.Equal("■", quick.Messages[0].ToggleLabel);
        Assert.Equal("À l'écran : On revient dans 5 minutes", quick.Status);

        quick.Messages[0].ToggleCommand.Execute(null);
        Assert.False(quick.IsShown);
        // Hidden, the text stays: it does not change as the message goes.
        Assert.Equal("On revient dans 5 minutes", quick.Format());
    }

    [Fact]
    public void Only_one_message_is_on_screen_at_a_time()
    {
        var quick = Quick(new ManualClock(), Settings());
        quick.Messages[0].ToggleCommand.Execute(null);

        quick.Messages[1].ToggleCommand.Execute(null);

        Assert.True(quick.IsShown);
        Assert.Equal("Problème technique, on revient vite", quick.Format());
        Assert.False(quick.Messages[0].IsOnScreen);
        Assert.True(quick.Messages[1].IsOnScreen);
    }

    [Fact]
    public void The_hide_button_hides_whatever_is_on_screen()
    {
        var quick = Quick(new ManualClock(), Settings());
        quick.Messages[1].ToggleCommand.Execute(null);

        quick.HideCommand.Execute(null);

        Assert.False(quick.IsShown);
        Assert.False(quick.Messages[1].IsOnScreen);
    }

    [Fact]
    public void A_typed_message_shows_at_once_in_place_of_a_prepared_one()
    {
        var quick = Quick(new ManualClock(), Settings());
        quick.Messages[0].ToggleCommand.Execute(null);

        quick.FreeText = "  Merci pour les 1000 abonnés !  ";
        quick.ShowFreeTextCommand.Execute(null);

        Assert.True(quick.IsShown);
        Assert.Equal("Merci pour les 1000 abonnés !", quick.Format());
        Assert.False(quick.Messages[0].IsOnScreen);
        // Left in the field, to fix a typo and show it again.
        Assert.Equal("  Merci pour les 1000 abonnés !  ", quick.FreeText);
    }

    [Fact]
    public void A_blank_typed_message_is_not_shown()
    {
        var quick = Quick(new ManualClock(), Settings());

        quick.FreeText = "   ";
        quick.ShowFreeTextCommand.Execute(null);

        Assert.False(quick.IsShown);
        Assert.False(quick.CanShowFreeText);
    }

    [Fact]
    public void A_message_with_a_delay_hides_after_it_and_showing_again_restarts_it()
    {
        var time = new ManualClock();
        var quick = Quick(time, Settings());
        quick.Messages[1].AutoHideSeconds = 5;

        quick.Messages[1].ToggleCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(100), quick.RefreshInterval);
        Assert.Equal("À l'écran : Problème technique, on revient vite · masqué dans 5 s", quick.Status);
        Assert.True(After(quick, time, 4.9));
        Assert.False(After(quick, time, 0.1));

        quick.Messages[1].ToggleCommand.Execute(null);
        Assert.True(After(quick, time, 4.9));
    }

    [Fact]
    public void A_message_without_a_delay_stays_until_hidden()
    {
        var time = new ManualClock();
        var quick = Quick(time, Settings());

        quick.Messages[0].ToggleCommand.Execute(null);

        Assert.Null(quick.RefreshInterval);
        Assert.True(After(quick, time, 3600));
    }

    [Fact]
    public void A_typed_message_takes_its_own_delay()
    {
        var time = new ManualClock();
        var quick = Quick(time, Settings() with { FreeTextAutoHideSeconds = 3 });

        quick.FreeText = "Pause";
        quick.ShowFreeTextCommand.Execute(null);

        Assert.True(After(quick, time, 2.9));
        Assert.False(After(quick, time, 0.1));
    }

    [Fact]
    public void Editing_the_message_on_screen_shows_the_edit_and_emptying_it_hides_it()
    {
        var quick = Quick(new ManualClock(), Settings());
        quick.Messages[0].ToggleCommand.Execute(null);

        quick.Messages[0].Text = "On revient dans 10 minutes";
        Assert.Equal("On revient dans 10 minutes", quick.Format());

        quick.Messages[0].Text = "";
        Assert.False(quick.IsShown);
        Assert.Equal("Rien à l'écran", quick.Status);
    }

    [Fact]
    public void Removing_the_message_on_screen_hides_it()
    {
        var quick = Quick(new ManualClock(), Settings());
        quick.Messages[1].ToggleCommand.Execute(null);

        quick.Messages[1].RemoveCommand.Execute(null);

        Assert.False(quick.IsShown);
        Assert.Equal("Problème technique, on revient vite", quick.Format());
        Assert.Single(quick.Messages);
    }

    [Fact]
    public void Messages_are_added_last_and_moved_in_the_dock()
    {
        var quick = Quick(new ManualClock(), Settings());

        quick.NewMessage = " Abonnez-vous ! ";
        quick.AddCommand.Execute(null);
        quick.Messages[2].MoveUpCommand.Execute(null);

        Assert.Equal(
            ["On revient dans 5 minutes", "Abonnez-vous !", "Problème technique, on revient vite"],
            quick.Messages.Select(message => message.Text));
        Assert.Equal("", quick.NewMessage);
        Assert.False(quick.Messages[0].CanMoveUp);
        Assert.False(quick.Messages[2].CanMoveDown);
    }

    [Fact]
    public void What_is_on_screen_is_restored()
    {
        var time = new ManualClock();
        var settings = Settings();
        var quick = Quick(time, settings);
        quick.Messages[1].ToggleCommand.Execute(null);

        var restored = Quick(time, settings);
        restored.RestoreState(quick.SaveState()!);
        Assert.True(restored.IsShown);
        Assert.True(restored.Messages[1].IsOnScreen);

        quick.FreeText = "Pause";
        quick.ShowFreeTextCommand.Execute(null);
        quick.HideCommand.Execute(null);
        var typed = Quick(time, settings);
        typed.RestoreState(quick.SaveState()!);
        Assert.False(typed.IsShown);
        Assert.Equal("Pause", typed.Format());
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var time = new ManualClock();
        var source = QuickSource(null);
        var quick = Quick(time, source);

        quick.NewMessage = "Pause";
        quick.AddCommand.Execute(null);
        quick.Messages[0].AutoHideSeconds = 30;
        quick.HasFreeTextAutoHide = true;
        quick.FreeTextAutoHideSeconds = 7;

        var saved = QuickMessageSettings.FromJson(source.CustomSource!.Settings);
        Assert.Equal(quick.Settings, saved);
        Assert.Equal(30, saved.Messages[0].AutoHideSeconds);
        Assert.Equal(7, saved.FreeTextAutoHideSeconds);

        // Emptied, the delay is gone: the message stays until hidden.
        quick.Messages[0].AutoHideSeconds = null;
        Assert.Null(quick.Settings.Messages[0].AutoHideSeconds);
    }

    [Fact]
    public void Settings_are_brought_back_in_range_and_unreadable_ones_fall_back_on_the_defaults()
    {
        var settings = new QuickMessageSettings
        {
            FreeTextAutoHideSeconds = 0,
            Messages = [new QuickMessage { Text = "A", AutoHideSeconds = 100_000 }, new QuickMessage { Id = Guid.Empty, Text = "B" }]
        }.Normalized();
        Assert.Equal(QuickMessageSettings.MinAutoHide, settings.FreeTextAutoHideSeconds);
        Assert.Equal(QuickMessageSettings.MaxAutoHide, settings.Messages[0].AutoHideSeconds);
        Assert.NotEqual(Guid.Empty, settings.Messages[1].Id);

        Assert.Equal(QuickMessageSettings.Default, QuickMessageSettings.FromJson(null));
        Assert.Equal(QuickMessageSettings.Default, QuickMessageSettings.FromJson(new JsonObject { ["messages"] = "aucun" }));
        var full = Settings() with { FreeTextAutoHideSeconds = 12 };
        Assert.Equal(full, QuickMessageSettings.FromJson(full.ToJson()));
    }

    [Fact]
    public void Show_and_hide_go_through_the_scene_item_visibility_and_never_make_the_scenes_unsaved()
    {
        var (host, runtime, scene, quick, _) = Hosted(Settings());
        using var _host = host;
        var saved = scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString();
        Assert.Equal([false], runtime.Visibility.Select(change => change.Visible));

        quick.Messages[0].ToggleCommand.Execute(null);
        Assert.Equal("On revient dans 5 minutes", runtime.Updates[^1].Settings.Text);
        Assert.True(runtime.Visibility[^1].Visible);

        quick.HideCommand.Execute(null);
        Assert.False(runtime.Visibility[^1].Visible);
        Assert.Equal(saved, scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString());
    }

    [Fact]
    public void Auto_hide_reaches_the_engine_on_the_tick()
    {
        var settings = Settings();
        settings = settings with { Messages = [settings.Messages[0] with { AutoHideSeconds = 2 }, settings.Messages[1]] };
        var (host, runtime, _, quick, time) = Hosted(settings);
        using var _host = host;

        quick.Messages[0].ToggleCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(100), host.TickInterval);

        time.Advance(TimeSpan.FromSeconds(2));
        host.Tick();

        Assert.False(runtime.Visibility[^1].Visible);
        Assert.Null(host.TickInterval);
    }

    [Fact]
    public void The_quick_message_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        Assert.Same(QuickMessageSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(QuickMessageSourceViewModel.Key));

        var source = QuickSource(null);
        Assert.Equal("Messages rapides", source.Type);
        Assert.Equal(SourceIcons.QuickMessage, source.IconPath);
    }

    private static QuickMessageSettings Settings() => new()
    {
        Messages =
        [
            new QuickMessage { Text = "On revient dans 5 minutes" },
            new QuickMessage { Text = "Problème technique, on revient vite" }
        ]
    };

    // Moves the clock on, ticks, and tells whether it still shows.
    private static bool After(QuickMessageSourceViewModel quick, ManualClock time, double seconds)
    {
        time.Advance(TimeSpan.FromSeconds(seconds));
        quick.Advance();
        return quick.IsShown;
    }

    private static (CustomSourceHost, CustomSourceHostTests.TextRuntime, SceneItemViewModel, QuickMessageSourceViewModel, ManualClock) Hosted(
        QuickMessageSettings settings)
    {
        var definition = new SourceDefinition
        {
            Name = "Messages rapides",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = QuickMessageSourceViewModel.Key, Settings = settings.ToJson() }
        };
        var (workspace, scene) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        var time = new ManualClock();
        var host = new CustomSourceHost(
            workspace, runtime, CustomSourceCatalog.Builtin, time: time, scheduleTicks: (_, _) => new NoTicks());
        return (host, runtime, scene, (QuickMessageSourceViewModel)Assert.Single(host.Sources), time);
    }

    private static SourceItemViewModel QuickSource(QuickMessageSettings? settings) => new(new SourceDefinition
    {
        Name = "Messages rapides",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = QuickMessageSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static QuickMessageSourceViewModel Quick(ManualClock time, QuickMessageSettings? settings = null) =>
        Quick(time, QuickSource(settings));

    private static QuickMessageSourceViewModel Quick(ManualClock time, SourceItemViewModel source)
    {
        var kind = QuickMessageSourceViewModel.Kind;
        return (QuickMessageSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, time));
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
