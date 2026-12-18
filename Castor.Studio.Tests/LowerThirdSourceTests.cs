using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

public sealed class LowerThirdSourceTests
{
    [Fact]
    public void A_lower_third_starts_hidden_with_its_first_preset_ready()
    {
        var lowerThird = LowerThird(new ManualClock(), Settings());

        Assert.False(lowerThird.IsShown);
        Assert.Equal("Ada Lovelace\nMathématicienne", lowerThird.Format());
        Assert.Equal("Masqué · prêt : Ada Lovelace", lowerThird.Status);
        Assert.Equal("Afficher", lowerThird.ShowLabel);
        Assert.Null(lowerThird.RefreshInterval);
    }

    [Fact]
    public void One_click_shows_a_preset_and_another_click_switches_to_another()
    {
        var lowerThird = LowerThird(new ManualClock(), Settings());

        lowerThird.Presets[1].ShowNowCommand.Execute(null);
        Assert.True(lowerThird.IsShown);
        Assert.Equal("Alan Turing\nLogicien", lowerThird.Format());
        Assert.True(lowerThird.Presets[1].IsOnScreen);

        lowerThird.Presets[2].ShowNowCommand.Execute(null);
        Assert.True(lowerThird.IsShown);
        Assert.Equal("Grace Hopper\nAmirale", lowerThird.Format());
        Assert.False(lowerThird.Presets[1].IsOnScreen);
        Assert.Equal("À l'écran : Grace Hopper", lowerThird.Status);
    }

    [Fact]
    public void Show_and_hide_keep_the_text()
    {
        var lowerThird = LowerThird(new ManualClock(), Settings());

        lowerThird.ToggleShowCommand.Execute(null);
        Assert.True(lowerThird.IsShown);
        Assert.Equal("Masquer", lowerThird.ShowLabel);

        lowerThird.ToggleShowCommand.Execute(null);
        Assert.False(lowerThird.IsShown);
        Assert.Equal("Ada Lovelace\nMathématicienne", lowerThird.Format());
    }

    [Fact]
    public void Without_a_preset_there_is_nothing_to_show()
    {
        var lowerThird = LowerThird(new ManualClock());

        lowerThird.ToggleShowCommand.Execute(null);

        Assert.False(lowerThird.IsShown);
        Assert.False(lowerThird.CanShow);
        Assert.Equal("", lowerThird.Format());
        Assert.StartsWith("Aucun intervenant", lowerThird.Status);
    }

    [Fact]
    public void An_empty_role_leaves_no_blank_line()
    {
        var lowerThird = LowerThird(new ManualClock(), new LowerThirdSettings { Presets = [new LowerThirdPreset { Name = "Ada" }] });

        Assert.Equal("Ada", lowerThird.Format());
    }

    [Fact]
    public void Auto_hide_hides_after_the_delay_and_showing_again_restarts_it()
    {
        var time = new ManualClock();
        var lowerThird = LowerThird(time, Settings() with { AutoHideSeconds = 5 });

        lowerThird.ToggleShowCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(100), lowerThird.RefreshInterval);
        Assert.Equal("À l'écran : Ada Lovelace · masqué dans 5 s", lowerThird.Status);
        Assert.True(After(lowerThird, time, 4.9));
        Assert.Equal("À l'écran : Ada Lovelace · masqué dans 1 s", lowerThird.Status);
        Assert.False(After(lowerThird, time, 0.1));
        Assert.Null(lowerThird.RefreshInterval);

        lowerThird.ToggleShowCommand.Execute(null);
        After(lowerThird, time, 3);
        lowerThird.Presets[1].ShowNowCommand.Execute(null);
        Assert.True(After(lowerThird, time, 4.9));
        Assert.False(After(lowerThird, time, 0.1));
    }

    [Fact]
    public void Next_and_previous_go_around_the_list_and_switch_live_only_when_shown()
    {
        var time = new ManualClock();
        var lowerThird = LowerThird(time, Settings() with { AutoHideSeconds = 5 });

        lowerThird.PreviousCommand.Execute(null);
        Assert.Equal("Grace Hopper\nAmirale", lowerThird.Format());
        Assert.False(lowerThird.IsShown);

        lowerThird.NextCommand.Execute(null);
        lowerThird.ToggleShowCommand.Execute(null);
        After(lowerThird, time, 4);
        lowerThird.NextCommand.Execute(null);
        Assert.True(lowerThird.IsShown);
        Assert.Equal("Alan Turing\nLogicien", lowerThird.Format());

        // The switch started the delay over.
        Assert.True(After(lowerThird, time, 4.9));
    }

    [Fact]
    public void Removing_the_person_on_screen_hides_the_lower_third_and_selects_the_next()
    {
        var lowerThird = LowerThird(new ManualClock(), Settings());
        lowerThird.Presets[1].ShowNowCommand.Execute(null);

        lowerThird.Presets[1].RemoveCommand.Execute(null);

        Assert.False(lowerThird.IsShown);
        Assert.Equal("Grace Hopper\nAmirale", lowerThird.Format());
        Assert.Equal(2, lowerThird.Presets.Count);
    }

    [Fact]
    public void Removing_the_last_preset_leaves_nothing_selected()
    {
        var lowerThird = LowerThird(new ManualClock(), new LowerThirdSettings { Presets = [new LowerThirdPreset { Name = "Ada" }] });
        lowerThird.ToggleShowCommand.Execute(null);

        lowerThird.Presets[0].RemoveCommand.Execute(null);

        Assert.False(lowerThird.IsShown);
        Assert.False(lowerThird.CanShow);
    }

    [Fact]
    public void Editing_the_preset_on_screen_shows_the_edit_at_once()
    {
        var lowerThird = LowerThird(new ManualClock(), Settings());
        lowerThird.ToggleShowCommand.Execute(null);

        lowerThird.Presets[0].Role = "Pionnière";

        Assert.Equal("Ada Lovelace\nPionnière", lowerThird.Format());
    }

    [Fact]
    public void A_preset_added_from_the_dock_goes_last_and_the_first_one_is_ready()
    {
        var lowerThird = LowerThird(new ManualClock());

        lowerThird.NewName = " Ada ";
        lowerThird.NewRole = "Mathématicienne";
        lowerThird.AddCommand.Execute(null);
        lowerThird.NewName = "Alan";
        lowerThird.AddCommand.Execute(null);

        Assert.Equal(["Ada", "Alan"], lowerThird.Presets.Select(preset => preset.Name));
        Assert.Equal("", lowerThird.NewName);
        Assert.True(lowerThird.CanShow);
        Assert.Equal("Ada\nMathématicienne", lowerThird.Format());

        // Nothing typed, nothing added.
        lowerThird.AddCommand.Execute(null);
        Assert.Equal(2, lowerThird.Presets.Count);
    }

    [Fact]
    public void Moving_presets_keeps_the_selection()
    {
        var lowerThird = LowerThird(new ManualClock(), Settings());

        lowerThird.Presets[0].MoveDownCommand.Execute(null);

        Assert.Equal(["Alan Turing", "Ada Lovelace", "Grace Hopper"], lowerThird.Presets.Select(preset => preset.Name));
        Assert.True(lowerThird.Presets[1].IsSelected);
        Assert.False(lowerThird.Presets[0].CanMoveUp);
    }

    [Fact]
    public void A_template_being_typed_leaves_the_last_valid_one_on_stream()
    {
        var lowerThird = LowerThird(new ManualClock(), Settings());

        lowerThird.Template = "{name} — {fonction}";
        Assert.True(lowerThird.HasTemplateError);
        Assert.Contains("{fonction}", lowerThird.TemplateError);
        Assert.Equal("Ada Lovelace\nMathématicienne", lowerThird.Format());

        lowerThird.Template = "{name} — {role}";
        Assert.False(lowerThird.HasTemplateError);
        Assert.Equal("Ada Lovelace — Mathématicienne", lowerThird.Format());
    }

    [Fact]
    public void The_selection_and_whether_it_is_shown_are_restored()
    {
        var time = new ManualClock();
        var settings = Settings();
        var lowerThird = LowerThird(time, settings);
        lowerThird.Presets[2].ShowNowCommand.Execute(null);
        var state = lowerThird.SaveState()!;

        var restored = LowerThird(time, settings);
        restored.RestoreState(state);

        Assert.True(restored.IsShown);
        Assert.Equal("Grace Hopper\nAmirale", restored.Format());

        // A preset gone since: the first one, shown or not as it was.
        var other = LowerThird(time, new LowerThirdSettings { Presets = [new LowerThirdPreset { Name = "Linus" }] });
        other.RestoreState(state);
        Assert.Equal("Linus", other.Format());
    }

    [Fact]
    public void Presets_exported_then_imported_come_back_the_same_in_the_same_order()
    {
        LowerThirdPreset[] presets =
        [
            new() { Name = "Ada Lovelace", Role = "Mathématicienne" },
            new() { Name = "Dupont; Durand", Role = "Les \"Deux\"" },
            new() { Name = "Sans fonction", Role = "" },
            new() { Name = "Sur deux", Role = "lignes\nici" }
        ];

        var csv = LowerThirdCsv.Write(presets);
        var read = LowerThirdCsv.Read(csv, out var error);

        Assert.Equal("", error);
        Assert.StartsWith("Nom;Rôle\r\n", csv);
        Assert.Equal(presets.Select(preset => (preset.Name, preset.Role)), read!.Select(preset => (preset.Name, preset.Role)));
    }

    [Theory]
    [InlineData("Nom,Fonction\nAda,Mathématicienne\nAlan,Logicien\n")]
    [InlineData("Name\tRole\r\nAda\tMathématicienne\r\nAlan\tLogicien")]
    [InlineData("﻿Ada;Mathématicienne\n\n;\nAlan;Logicien")]
    public void A_list_prepared_in_a_spreadsheet_is_read_whatever_its_separator(string csv)
    {
        var read = LowerThirdCsv.Read(csv, out _);

        Assert.Equal([("Ada", "Mathématicienne"), ("Alan", "Logicien")], read!.Select(preset => (preset.Name, preset.Role)));
    }

    [Fact]
    public void An_unclosed_quote_is_reported()
    {
        Assert.Null(LowerThirdCsv.Read("Nom;Rôle\n\"Ada;Math", out var error));
        Assert.Contains("guillemet", error);
    }

    [Fact]
    public void An_import_replaces_the_list_hides_and_selects_the_first()
    {
        var lowerThird = LowerThird(new ManualClock(), Settings());
        lowerThird.ToggleShowCommand.Execute(null);

        Assert.True(lowerThird.ImportCsv("Nom;Rôle\nLinus Torvalds;Développeur\nMargaret Hamilton;Ingénieure\n", "invités.csv"));

        Assert.Equal(["Linus Torvalds", "Margaret Hamilton"], lowerThird.Settings.Presets.Select(preset => preset.Name));
        Assert.False(lowerThird.IsShown);
        Assert.Equal("Linus Torvalds\nDéveloppeur", lowerThird.Format());
        Assert.Equal("2 intervenant(s) importé(s) depuis invités.csv.", lowerThird.CsvMessage);
        Assert.False(lowerThird.CsvFailed);

        // A file that cannot be read changes nothing.
        Assert.False(lowerThird.ImportCsv("\"Ada", "cassé.csv"));
        Assert.True(lowerThird.CsvFailed);
        Assert.Equal(2, lowerThird.Presets.Count);
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var time = new ManualClock();
        var source = LowerThirdSource(null);
        var lowerThird = LowerThird(time, source);

        lowerThird.NewName = "Ada";
        lowerThird.NewRole = "Mathématicienne";
        lowerThird.AddCommand.Execute(null);
        lowerThird.Template = "{name}, {role}";
        lowerThird.HasAutoHide = true;
        lowerThird.AutoHideSeconds = 12;

        var saved = LowerThirdSettings.FromJson(source.CustomSource!.Settings);
        Assert.Equal(lowerThird.Settings, saved);
        Assert.Equal(12, saved.AutoHideSeconds);
        Assert.Equal("Ada, Mathématicienne", LowerThird(time, source).Format());
    }

    [Fact]
    public void Settings_are_brought_back_in_range_and_unreadable_ones_fall_back_on_the_defaults()
    {
        var id = Guid.NewGuid();
        var settings = new LowerThirdSettings
        {
            AutoHideSeconds = 0,
            Presets = [new LowerThirdPreset { Id = id, Name = "A" }, new LowerThirdPreset { Id = id, Name = "B" }]
        }.Normalized();
        Assert.Equal(LowerThirdSettings.MinAutoHide, settings.AutoHideSeconds);
        Assert.Equal(2, settings.Presets.Select(preset => preset.Id).Distinct().Count());

        Assert.Equal(LowerThirdSettings.Default, LowerThirdSettings.FromJson(null));
        Assert.Equal(LowerThirdSettings.Default, LowerThirdSettings.FromJson(new JsonObject { ["autoHideSeconds"] = "bientôt" }));
        var full = Settings() with { Template = "{role} : {name}", AutoHideSeconds = 9 };
        Assert.Equal(full, LowerThirdSettings.FromJson(full.ToJson()));
    }

    [Fact]
    public void Show_and_hide_go_through_the_scene_item_visibility_and_never_make_the_scenes_unsaved()
    {
        var (host, runtime, scene, lowerThird) = Hosted(Settings());
        using var _ = host;
        var sourceId = scene.Sources[0].Id;
        var saved = scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString();

        // Loaded hidden: the scene item is hidden, its text ready.
        Assert.Equal([(scene.Id, sourceId, false)], runtime.Visibility);
        Assert.Equal("Ada Lovelace\nMathématicienne", runtime.Updates[^1].Settings.Text);

        lowerThird.Presets[1].ShowNowCommand.Execute(null);
        Assert.Equal("Alan Turing\nLogicien", runtime.Updates[^1].Settings.Text);
        Assert.True(runtime.Visibility[^1].Visible);

        var updates = runtime.Updates.Count;
        lowerThird.ToggleShowCommand.Execute(null);
        Assert.False(runtime.Visibility[^1].Visible);
        Assert.Equal(updates, runtime.Updates.Count);
        Assert.Equal(saved, scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString());
    }

    [Fact]
    public void Auto_hide_reaches_the_engine_on_the_tick()
    {
        var (host, runtime, _, lowerThird) = Hosted(Settings() with { AutoHideSeconds = 2 }, out var time);
        using var _host = host;

        lowerThird.ToggleShowCommand.Execute(null);
        Assert.Equal(TimeSpan.FromMilliseconds(100), host.TickInterval);

        time.Advance(TimeSpan.FromSeconds(2));
        host.Tick();

        Assert.False(runtime.Visibility[^1].Visible);
        Assert.Null(host.TickInterval);
    }

    [Fact]
    public void A_source_that_always_shows_never_touches_the_visibility()
    {
        var definition = new SourceDefinition
        {
            Name = "Compteur",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = CounterSourceViewModel.Key }
        };
        var (workspace, _) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        using var host = new CustomSourceHost(workspace, runtime, CustomSourceCatalog.Builtin);

        ((CounterSourceViewModel)host.Sources[0]).AddCommand.Execute("1");

        Assert.Empty(runtime.Visibility);
    }

    [Fact]
    public void The_lower_third_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        Assert.Same(LowerThirdSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(LowerThirdSourceViewModel.Key));

        var source = LowerThirdSource(null);
        Assert.Equal("Intervenants", source.Type);
        Assert.Equal(SourceIcons.LowerThird, source.IconPath);
    }

    private static LowerThirdSettings Settings() => new()
    {
        Presets =
        [
            new LowerThirdPreset { Name = "Ada Lovelace", Role = "Mathématicienne" },
            new LowerThirdPreset { Name = "Alan Turing", Role = "Logicien" },
            new LowerThirdPreset { Name = "Grace Hopper", Role = "Amirale" }
        ]
    };

    // Moves the clock on, ticks, and tells whether it still shows.
    private static bool After(LowerThirdSourceViewModel lowerThird, ManualClock time, double seconds)
    {
        time.Advance(TimeSpan.FromSeconds(seconds));
        lowerThird.Advance();
        return lowerThird.IsShown;
    }

    private static (CustomSourceHost, CustomSourceHostTests.TextRuntime, SceneItemViewModel, LowerThirdSourceViewModel) Hosted(LowerThirdSettings settings) =>
        Hosted(settings, out _);

    private static (CustomSourceHost, CustomSourceHostTests.TextRuntime, SceneItemViewModel, LowerThirdSourceViewModel) Hosted(
        LowerThirdSettings settings, out ManualClock time)
    {
        var definition = new SourceDefinition
        {
            Name = "Intervenants",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = LowerThirdSourceViewModel.Key, Settings = settings.ToJson() }
        };
        var (workspace, scene) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        time = new ManualClock();
        var host = new CustomSourceHost(
            workspace, runtime, CustomSourceCatalog.Builtin, time: time, scheduleTicks: (_, _) => new NoTicks());
        return (host, runtime, scene, (LowerThirdSourceViewModel)Assert.Single(host.Sources));
    }

    private static SourceItemViewModel LowerThirdSource(LowerThirdSettings? settings) => new(new SourceDefinition
    {
        Name = "Intervenants",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = LowerThirdSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static LowerThirdSourceViewModel LowerThird(ManualClock time, LowerThirdSettings? settings = null) =>
        LowerThird(time, LowerThirdSource(settings));

    private static LowerThirdSourceViewModel LowerThird(ManualClock time, SourceItemViewModel source)
    {
        var kind = LowerThirdSourceViewModel.Kind;
        return (LowerThirdSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, time));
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
