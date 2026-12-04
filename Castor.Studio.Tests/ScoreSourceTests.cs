using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;
using CastorApplication.ViewModels.Studio;

namespace Castor.Studio.Tests;

public sealed class ScoreSourceTests
{
    [Fact]
    public void A_new_score_shows_both_sides_at_zero()
    {
        var score = Score();

        Assert.Equal("Domicile 0 - 0 Extérieur", score.Format());
        Assert.False(score.CanReset);
        Assert.Null(score.SaveState());
    }

    [Fact]
    public void Each_side_goes_up_and_down_by_one_or_by_the_step()
    {
        var score = Score(new ScoreSettings { HomeName = "Lyon", AwayName = "Nantes", Step = 3 });

        score.AddHomeCommand.Execute("1");
        score.AddHomeCommand.Execute("step");
        score.AddAwayCommand.Execute("step");
        score.AddAwayCommand.Execute("-1");

        Assert.Equal("Lyon 4 - 2 Nantes", score.Format());
        Assert.Equal("+3", score.StepLabel);
        Assert.Equal("−3", score.NegativeStepLabel);

        score.AddAwayCommand.Execute("-step");
        Assert.Equal(0, score.AwayScore);
    }

    [Fact]
    public void Scores_stop_at_zero_unless_negatives_are_allowed()
    {
        var score = Score();
        var changes = new List<string?>();
        score.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        score.AddHomeCommand.Execute("-1");
        score.HomeScore = -5;

        Assert.Equal(0, score.HomeScore);
        Assert.Equal(0, score.MinScore);
        // A refused value typed in the dock is put back to the one kept.
        Assert.Contains(nameof(ScoreSourceViewModel.HomeScore), changes);

        score.AllowNegative = true;
        score.AddHomeCommand.Execute("-1");
        score.AwayScore = -5;
        Assert.Equal("Domicile -1 - -5 Extérieur", score.Format());
        Assert.Equal(-ScoreSourceViewModel.MaxScore, score.MinScore);

        // No more going below zero brings both back to it.
        score.AllowNegative = false;
        Assert.Equal("Domicile 0 - 0 Extérieur", score.Format());
    }

    [Fact]
    public void A_score_can_be_typed_straight_in_and_an_emptied_field_changes_nothing()
    {
        var score = Score();

        score.HomeScore = 12;
        score.AwayScore = ScoreSourceViewModel.MaxScore + 10;
        score.AwayScore = null;

        Assert.Equal(12, score.HomeScore);
        Assert.Equal(ScoreSourceViewModel.MaxScore, score.AwayScore);
    }

    [Fact]
    public void Swapping_sides_swaps_names_and_scores_together()
    {
        var source = ScoreSource(new ScoreSettings { HomeName = "Bleus", AwayName = "Rouges" });
        var score = Score(source);
        score.HomeScore = 3;
        score.AwayScore = 1;

        score.SwapCommand.Execute(null);

        Assert.Equal("Rouges 1 - 3 Bleus", score.Format());
        Assert.Equal("Rouges", score.HomeName);
        // The names are part of the scene.
        Assert.Equal("Rouges", ScoreSettings.FromJson(source.CustomSource!.Settings).HomeName);
    }

    [Fact]
    public void Reset_brings_both_scores_back_to_zero()
    {
        var score = Score();
        score.HomeScore = 2;
        score.AwayScore = 5;
        Assert.True(score.CanReset);

        score.ResetCommand.Execute(null);

        Assert.Equal("Domicile 0 - 0 Extérieur", score.Format());
        Assert.False(score.CanReset);
    }

    [Theory]
    [InlineData("{home} {homeScore} - {awayScore} {away}", "A 2 - 1 B")]
    [InlineData("{HOME} : {HomeScore}", "A : 2")]
    [InlineData("{ away }", "B")]
    [InlineData("{{{homeScore}}}", "{2}")]
    [InlineData("Score", "Score")]
    public void A_template_places_names_and_scores_where_it_says(string template, string expected)
    {
        var score = Score(new ScoreSettings { HomeName = "A", AwayName = "B", Template = template });
        score.HomeScore = 2;
        score.AwayScore = 1;

        Assert.Equal(expected, score.Format());
        Assert.False(score.HasTemplateError);
    }

    [Theory]
    [InlineData("{home} {points}", "« {points} » n'existe pas")]
    [InlineData("{home", "n'est pas fermée")]
    [InlineData("home}", "sans avoir été ouverte")]
    [InlineData("   ", "vide")]
    public void An_invalid_template_is_reported_in_the_dock_and_never_shown_on_stream(string template, string error)
    {
        var source = ScoreSource(new ScoreSettings { HomeName = "A", AwayName = "B", Template = "{home}-{away}" });
        var score = Score(source);

        score.Template = template;

        Assert.True(score.HasTemplateError);
        Assert.Contains(error, score.TemplateError);
        // The stream keeps the last template that worked; what was typed is kept for the operator to fix.
        Assert.Equal("A-B", score.Format());
        Assert.Equal(template, score.Template);

        score.Template = "{away}-{home}";
        Assert.False(score.HasTemplateError);
        Assert.Equal("B-A", score.Format());
    }

    [Fact]
    public void A_broken_template_loaded_from_a_file_is_reported_and_the_default_is_shown()
    {
        var score = Score(new ScoreSettings { HomeName = "A", AwayName = "B", Template = "{equipe}" });

        Assert.True(score.HasTemplateError);
        Assert.Equal("A 0 - 0 B", score.Format());
    }

    [Fact]
    public void Scores_come_back_after_a_restart()
    {
        var source = ScoreSource(null);
        var score = Score(source);
        score.HomeScore = 7;
        score.AwayScore = 4;
        var state = score.SaveState()!;

        var restored = Score(source);
        restored.RestoreState(state);

        Assert.Equal("Domicile 7 - 4 Extérieur", restored.Format());
        Assert.Throws<FormatException>(() => restored.RestoreState(new JsonObject { ["home"] = 1 }));
    }

    [Fact]
    public void Settings_that_cannot_be_read_fall_back_on_the_defaults()
    {
        Assert.Equal(ScoreSettings.Default, ScoreSettings.FromJson(null));
        Assert.Equal(ScoreSettings.Default, ScoreSettings.FromJson(new JsonObject { ["step"] = "beaucoup" }));
        Assert.Equal(ScoreSettings.MaxStep, ScoreSettings.FromJson(new JsonObject { ["step"] = 1_000 }).Step);

        var settings = new ScoreSettings { HomeName = "X", AwayName = "Y", Template = "{home}", Step = 5, AllowNegative = true };
        Assert.Equal(settings, ScoreSettings.FromJson(settings.ToJson()));
    }

    [Fact]
    public void A_change_from_the_dock_reaches_the_engine_at_once_and_the_scores_never_make_the_scenes_unsaved()
    {
        var definition = new SourceDefinition
        {
            Name = "Score",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = ScoreSourceViewModel.Key }
        };
        var (workspace, scene) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        using var host = new CustomSourceHost(workspace, runtime, CustomSourceCatalog.Builtin);
        var score = (ScoreSourceViewModel)Assert.Single(host.Sources);
        var saved = scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString();

        score.AddHomeCommand.Execute("1");

        // No tick involved: the text is sent as soon as the score changes.
        Assert.Equal("Domicile 1 - 0 Extérieur", runtime.Updates[^1].Settings.Text);
        Assert.Null(host.TickInterval);
        Assert.Equal(saved, scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString());
    }

    [Fact]
    public void The_score_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        Assert.Same(ScoreSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(ScoreSourceViewModel.Key));

        var source = ScoreSource(null);
        Assert.Equal("Score", source.Type);
        Assert.Equal(SourceIcons.Scoreboard, source.IconPath);
    }

    private static SourceItemViewModel ScoreSource(ScoreSettings? settings) => new(new SourceDefinition
    {
        Name = "Score",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = ScoreSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static ScoreSourceViewModel Score(ScoreSettings? settings = null) => Score(ScoreSource(settings));

    private static ScoreSourceViewModel Score(SourceItemViewModel source)
    {
        var kind = ScoreSourceViewModel.Kind;
        return (ScoreSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, TimeProvider.System));
    }
}
