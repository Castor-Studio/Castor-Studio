using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

public sealed class RoundsSourceTests
{
    [Fact]
    public void New_rounds_show_the_first_round_and_have_nothing_to_remember()
    {
        var rounds = Rounds();

        Assert.Equal("Manche 1 / 5", rounds.Format());
        Assert.Equal("Manche 1 sur 5", rounds.Status);
        Assert.False(rounds.CanPrevious);
        Assert.True(rounds.CanNext);
        Assert.False(rounds.CanReset);
        Assert.Null(rounds.SaveState());
        Assert.Null(rounds.RefreshInterval);
    }

    [Fact]
    public void Next_and_previous_never_go_past_the_first_or_the_last_round()
    {
        var rounds = Rounds(new RoundsSettings { Total = 3 });

        rounds.PreviousCommand.Execute(null);
        Assert.Equal(1m, rounds.Current);

        for (var press = 0; press < 5; press++) rounds.NextCommand.Execute(null);
        Assert.Equal(3m, rounds.Current);
        Assert.Equal("Manche 3 / 3", rounds.Format());
        Assert.False(rounds.CanNext);
        Assert.Equal("Manche 3 sur 3", rounds.Status);

        rounds.PreviousCommand.Execute(null);
        Assert.Equal(2m, rounds.Current);
    }

    [Fact]
    public void A_round_typed_in_the_dock_is_shown_within_the_total_and_a_reset_goes_back_to_the_first()
    {
        var rounds = Rounds(new RoundsSettings { Total = 4 });

        rounds.Current = 3;
        Assert.Equal("Manche 3 / 4", rounds.Format());
        rounds.Current = 12;
        Assert.Equal(4m, rounds.Current);

        // An emptied field is a round being typed.
        rounds.Current = null;
        Assert.Equal(4m, rounds.Current);

        rounds.ResetCommand.Execute(null);
        Assert.Equal(1m, rounds.Current);
        Assert.False(rounds.CanReset);
    }

    [Fact]
    public void A_smaller_total_brings_the_round_inside_it()
    {
        var rounds = Rounds(new RoundsSettings { Total = 7 });
        rounds.Current = 6;

        rounds.Total = 4;

        Assert.Equal(4m, rounds.Current);
        Assert.Equal("Manche 4 / 4", rounds.Format());
    }

    [Fact]
    public void Past_the_last_round_the_end_text_shows_and_previous_comes_back_to_the_last()
    {
        var rounds = Rounds(new RoundsSettings { Total = 2, EndText = "Fin du match" });
        rounds.NextCommand.Execute(null);
        Assert.Equal("Fin  ▶", rounds.NextLabel);

        rounds.NextCommand.Execute(null);
        Assert.Equal("Terminé : le texte de fin est affiché.", rounds.Status);
        Assert.Equal("Fin du match", rounds.Format());
        Assert.False(rounds.CanNext);
        Assert.Equal("Suivant  ▶", rounds.NextLabel);

        rounds.NextCommand.Execute(null);
        Assert.Equal("Fin du match", rounds.Format());

        rounds.PreviousCommand.Execute(null);
        Assert.Equal("Manche 2 sur 2", rounds.Status);
        Assert.Equal("Manche 2 / 2", rounds.Format());
    }

    [Fact]
    public void Removing_the_end_text_while_it_shows_comes_back_to_the_last_round()
    {
        var rounds = Rounds(new RoundsSettings { Total = 1, EndText = "Terminé" });
        rounds.NextCommand.Execute(null);
        Assert.Equal("Terminé", rounds.Format());

        rounds.EndText = "";

        Assert.Equal("Manche 1 sur 1", rounds.Status);
        Assert.Equal("Manche 1 / 1", rounds.Format());
    }

    [Fact]
    public void An_invalid_template_is_reported_in_the_dock_and_never_shown()
    {
        var rounds = Rounds(new RoundsSettings { Template = "R{current}" });
        rounds.NextCommand.Execute(null);

        rounds.Template = "Round {curent} / {total}";

        Assert.True(rounds.ShowsTemplateError);
        Assert.Contains("{curent}", rounds.TemplateError);
        Assert.Equal("R2", rounds.Format());

        rounds.Template = "Round {current} / {total}";
        Assert.False(rounds.HasTemplateError);
        Assert.Equal("Round 2 / 5", rounds.Format());

        // Stages show their names: the template is not theirs to report.
        rounds.Template = "{";
        rounds.IsStaged = true;
        Assert.True(rounds.HasTemplateError);
        Assert.False(rounds.ShowsTemplateError);
    }

    [Fact]
    public void Stages_show_their_names_one_after_the_other()
    {
        var rounds = Rounds(Staged("Q1", "Q2", "Mi-temps"));

        Assert.Equal("Q1", rounds.Format());
        Assert.True(rounds.Stages[0].IsCurrent);

        rounds.NextCommand.Execute(null);
        rounds.NextCommand.Execute(null);
        rounds.NextCommand.Execute(null);

        Assert.Equal("Mi-temps", rounds.Format());
        Assert.Equal("Étape 3 sur 3", rounds.Status);
        Assert.True(rounds.Stages[2].IsCurrent);
        Assert.False(rounds.CanNext);

        rounds.Stages[1].ShowNowCommand.Execute(null);
        Assert.Equal("Q2", rounds.Format());
    }

    [Fact]
    public void Without_stages_nothing_shows()
    {
        var rounds = Rounds(new RoundsSettings { Mode = RoundsMode.Stages, EndText = "Fin" });

        Assert.Equal("", rounds.Format());
        Assert.Equal("Aucune étape : rien n'est affiché.", rounds.Status);
        Assert.False(rounds.CanNext);
        Assert.False(rounds.CanPrevious);
    }

    [Fact]
    public void Stages_are_added_renamed_and_moved_from_the_dock_keeping_the_current_one()
    {
        var rounds = Rounds(Staged("Q1", "Q2"));
        rounds.NextCommand.Execute(null);

        rounds.NewStage = "  Prolongations ";
        rounds.AddCommand.Execute(null);
        rounds.Stages[1].Name = "2e quart";
        rounds.Stages[1].MoveUpCommand.Execute(null);

        Assert.Equal(["2e quart", "Q1", "Prolongations"], rounds.Settings.Stages.Select(stage => stage.Name));
        Assert.Equal("", rounds.NewStage);
        Assert.Equal("2e quart", rounds.Format());
        Assert.True(rounds.Stages[0].IsCurrent);
        Assert.False(rounds.Stages[0].CanMoveUp);

        // A blank stage is not added.
        rounds.NewStage = "  ";
        rounds.AddCommand.Execute(null);
        Assert.Equal(3, rounds.Stages.Count);
    }

    [Fact]
    public void Removing_the_current_stage_returns_to_the_first_one()
    {
        var rounds = Rounds(Staged("Q1", "Q2", "Q3"));
        rounds.Stages[2].ShowNowCommand.Execute(null);

        rounds.Stages[0].RemoveCommand.Execute(null);
        Assert.Equal("Q3", rounds.Format());

        rounds.Stages[1].RemoveCommand.Execute(null);
        Assert.Equal("Q2", rounds.Format());
        Assert.True(rounds.Stages[0].IsCurrent);

        rounds.Stages[0].RemoveCommand.Execute(null);
        Assert.Equal("", rounds.Format());
    }

    [Fact]
    public void Each_mode_keeps_its_own_position()
    {
        var rounds = Rounds(Staged("Q1", "Q2", "Q3") with { Mode = RoundsMode.Numbered });
        rounds.Current = 4;

        rounds.IsStaged = true;
        rounds.NextCommand.Execute(null);
        Assert.Equal("Q2", rounds.Format());

        rounds.IsNumbered = true;
        Assert.Equal("Manche 4 / 5", rounds.Format());
    }

    [Fact]
    public void Where_the_match_stands_survives_a_restart_and_the_scene_keeps_only_the_settings()
    {
        var source = RoundsSource(Staged("Q1", "Q2", "Q3") with { EndText = "Fin" });
        var rounds = Rounds(source);
        rounds.Current = 3;
        rounds.IsStaged = true;
        rounds.Stages[1].ShowNowCommand.Execute(null);
        var state = rounds.SaveState()!;

        var restored = Rounds(source);
        restored.RestoreState(state);
        Assert.Equal("Q2", restored.Format());
        Assert.True(restored.Stages[1].IsCurrent);
        restored.IsNumbered = true;
        Assert.Equal(3m, restored.Current);

        // A finished match comes back finished; a stage that is gone, at the first one.
        rounds.Stages[2].ShowNowCommand.Execute(null);
        rounds.NextCommand.Execute(null);
        var finished = rounds.SaveState()!;
        var again = Rounds(source);
        again.RestoreState(finished);
        Assert.Equal("Fin", again.Format());

        var other = Rounds(Staged("A", "B"));
        other.RestoreState(state);
        Assert.Equal("A", other.Format());
        Assert.Throws<InvalidOperationException>(() => other.RestoreState(new JsonObject { ["round"] = "deux" }));
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var source = RoundsSource(null);
        var rounds = Rounds(source);

        rounds.Template = "Round {current}";
        rounds.Total = 9;
        rounds.EndText = "GG";
        rounds.IsStaged = true;
        rounds.NewStage = "Poules";
        rounds.AddCommand.Execute(null);

        var saved = RoundsSettings.FromJson(source.CustomSource!.Settings);
        Assert.Equal(RoundsMode.Stages, saved.Mode);
        Assert.Equal("Round {current}", saved.Template);
        Assert.Equal(9, saved.Total);
        Assert.Equal("GG", saved.EndText);
        Assert.Equal("Poules", Assert.Single(saved.Stages).Name);
        Assert.Equal(rounds.Settings, saved);
        Assert.Equal("Poules", Rounds(source).Format());
    }

    [Fact]
    public void Settings_that_cannot_be_read_fall_back_on_the_defaults_and_numbers_stay_in_range()
    {
        Assert.Equal(RoundsSettings.Default, RoundsSettings.FromJson(null));
        Assert.Equal(RoundsSettings.Default, RoundsSettings.FromJson(new JsonObject { ["mode"] = "bracket" }));

        var settings = new RoundsSettings { Total = 5_000, Stages = [new RoundStage { Id = Guid.Empty, Name = null! }] }.Normalized();
        Assert.Equal(RoundsSettings.MaxRounds, settings.Total);
        Assert.NotEqual(Guid.Empty, settings.Stages[0].Id);
        Assert.Equal("", settings.Stages[0].Name);
        Assert.Equal(1, (new RoundsSettings { Total = 0 }).Normalized().Total);

        var staged = Staged("Q1", "Q2") with { EndText = "Fin" };
        Assert.Equal(staged, RoundsSettings.FromJson(staged.ToJson()));
    }

    [Fact]
    public void A_change_from_the_dock_reaches_the_engine_at_once_and_the_round_never_makes_the_scenes_unsaved()
    {
        var definition = new SourceDefinition
        {
            Name = "Manches",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = RoundsSourceViewModel.Key }
        };
        var (workspace, scene) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        using var host = new CustomSourceHost(workspace, runtime, CustomSourceCatalog.Builtin);
        var rounds = (RoundsSourceViewModel)Assert.Single(host.Sources);
        var saved = scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString();

        rounds.NextCommand.Execute(null);

        Assert.Equal("Manche 2 / 5", runtime.Updates[^1].Settings.Text);
        Assert.Null(host.TickInterval);
        Assert.Equal(saved, scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString());
    }

    [Fact]
    public void The_rounds_are_offered_by_the_app_under_their_own_name_and_icon()
    {
        Assert.Same(RoundsSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(RoundsSourceViewModel.Key));

        var source = RoundsSource(null);
        Assert.Equal("Manches", source.Type);
        Assert.Equal(SourceIcons.Rounds, source.IconPath);
    }

    private static RoundsSettings Staged(params string[] names) => new()
    {
        Mode = RoundsMode.Stages,
        Stages = names.Select(name => new RoundStage { Name = name }).ToList()
    };

    private static SourceItemViewModel RoundsSource(RoundsSettings? settings) => new(new SourceDefinition
    {
        Name = "Manches",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = RoundsSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static RoundsSourceViewModel Rounds(RoundsSettings? settings = null) => Rounds(RoundsSource(settings));

    private static RoundsSourceViewModel Rounds(SourceItemViewModel source)
    {
        var kind = RoundsSourceViewModel.Kind;
        return (RoundsSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, TimeProvider.System));
    }
}
