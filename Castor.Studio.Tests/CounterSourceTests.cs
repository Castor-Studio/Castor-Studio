using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

public sealed class CounterSourceTests
{
    [Fact]
    public void A_new_counter_shows_its_start_value_and_has_nothing_to_remember()
    {
        var counter = Counter();

        Assert.Equal("0", counter.Format());
        Assert.False(counter.CanReset);
        Assert.Null(counter.SaveState());
        Assert.Null(counter.RefreshInterval);
    }

    [Fact]
    public void The_buttons_add_one_or_the_step_either_way()
    {
        var counter = Counter(new CounterSettings { Step = 5 });

        counter.AddCommand.Execute("1");
        Assert.Equal(1m, counter.Value);
        counter.AddCommand.Execute("step");
        Assert.Equal(6m, counter.Value);
        counter.AddCommand.Execute("-step");
        counter.AddCommand.Execute("-1");
        counter.AddCommand.Execute("-1");
        Assert.Equal(-1m, counter.Value);
        Assert.Equal("+5", counter.StepLabel);
        Assert.Equal("−5", counter.NegativeStepLabel);
    }

    [Fact]
    public void A_value_typed_in_the_dock_is_shown_and_a_reset_brings_back_the_start_value()
    {
        var counter = Counter(new CounterSettings { StartValue = 3 });

        counter.Value = 42;
        Assert.Equal("42", counter.Format());
        Assert.True(counter.CanReset);

        counter.ResetCommand.Execute(null);
        Assert.Equal(3m, counter.Value);
        Assert.Equal("Revenir à 3", counter.ResetLabel);

        // An emptied field is a value being typed, not a zero.
        counter.Value = null;
        Assert.Equal(3m, counter.Value);
    }

    [Fact]
    public void The_value_never_leaves_the_bounds()
    {
        var counter = Counter(new CounterSettings { Minimum = 0, Maximum = 10 });

        counter.AddCommand.Execute("-1");
        Assert.Equal(0m, counter.Value);

        counter.Value = 50;
        Assert.Equal(10m, counter.Value);
        Assert.Equal(0, counter.Lowest);
        Assert.Equal(10, counter.Highest);
    }

    [Fact]
    public void A_new_bound_brings_the_value_inside_it()
    {
        var counter = Counter();
        counter.Value = 20;

        counter.HasMaximum = true;
        counter.Maximum = 12;

        Assert.Equal(12m, counter.Value);
    }

    [Fact]
    public void Turning_on_a_goal_or_a_bound_never_moves_the_value()
    {
        var counter = Counter();
        counter.Value = 12;

        counter.HasGoal = true;
        Assert.Equal(22m, counter.Goal);
        counter.HasMinimum = true;
        counter.HasMaximum = true;

        Assert.Equal(12m, counter.Value);
        Assert.Equal(0m, counter.Minimum);
        Assert.Equal(12m, counter.Maximum);
        // The goal is kept within the new bounds.
        Assert.Equal(12m, counter.Goal);
    }

    [Fact]
    public void Counting_up_the_value_stops_at_the_goal()
    {
        var counter = Counter(new CounterSettings { Goal = 10, Step = 4 });

        counter.AddCommand.Execute("step");
        counter.AddCommand.Execute("step");
        Assert.False(counter.IsGoalReached);
        Assert.Equal("Objectif : 8 / 10", counter.GoalStatus);

        counter.AddCommand.Execute("step");
        Assert.Equal(10m, counter.Value);
        Assert.True(counter.IsGoalReached);
        Assert.Equal("Objectif atteint", counter.GoalStatus);

        // Going back down is still possible.
        counter.AddCommand.Execute("-1");
        Assert.Equal(9m, counter.Value);
    }

    [Fact]
    public void Counting_down_from_above_the_goal_stops_there_too()
    {
        var counter = Counter(new CounterSettings { StartValue = 10, Goal = 0, Step = 4 });

        for (var press = 0; press < 3; press++) counter.AddCommand.Execute("-step");

        Assert.Equal(0m, counter.Value);
        Assert.True(counter.IsGoalReached);
    }

    [Fact]
    public void The_end_text_replaces_the_template_once_the_goal_is_reached()
    {
        var counter = Counter(new CounterSettings { Template = "Morts : {value}", Goal = 3, EndText = "Bravo !" });

        counter.Value = 2;
        Assert.Equal("Morts : 2", counter.Format());

        counter.AddCommand.Execute("1");
        Assert.Equal("Bravo !", counter.Format());
    }

    [Fact]
    public void Without_an_end_text_the_template_stays_at_the_goal()
    {
        var counter = Counter(new CounterSettings { Template = "{value} / {goal}", Goal = 3 });

        counter.Value = 3;

        Assert.Equal("3 / 3", counter.Format());
    }

    [Fact]
    public void A_template_naming_the_goal_while_there_is_none_is_reported_and_never_shown()
    {
        var counter = Counter(new CounterSettings { Template = "{value} / {goal}" });

        Assert.True(counter.HasTemplateError);
        Assert.Contains("{goal}", counter.TemplateError);
        Assert.Equal("0", counter.Format());

        // Setting a goal makes it showable.
        counter.HasGoal = true;
        Assert.False(counter.HasTemplateError);
        Assert.Equal("0 / 10", counter.Format());
    }

    [Fact]
    public void A_template_being_typed_leaves_the_last_valid_one_on_stream()
    {
        var counter = Counter(new CounterSettings { Template = "Morts : {value}" });

        counter.Template = "Morts : {valeur}";
        Assert.True(counter.HasTemplateError);
        Assert.Contains("{valeur}", counter.TemplateError);
        Assert.Equal("Morts : 0", counter.Format());

        counter.AddCommand.Execute("1");
        Assert.Equal("Morts : 1", counter.Format());

        counter.Template = "Morts : {VALUE} !";
        Assert.False(counter.HasTemplateError);
        Assert.Equal("Morts : 1 !", counter.Format());
    }

    [Fact]
    public void The_value_is_restored_within_the_bounds_of_now()
    {
        var counter = Counter();
        counter.Value = 7;
        var state = counter.SaveState()!;

        var restored = Counter();
        restored.RestoreState(state);
        Assert.Equal("7", restored.Format());

        var bounded = Counter(new CounterSettings { Maximum = 5 });
        bounded.RestoreState(state);
        Assert.Equal(5m, bounded.Value);

        Assert.Throws<FormatException>(() => restored.RestoreState(new JsonObject { ["count"] = 1 }));
    }

    [Fact]
    public void Settings_are_written_on_the_source_and_read_back()
    {
        var source = CounterSource(null);
        var counter = Counter(source);

        counter.Template = "Tours : {value} / {goal}";
        counter.StartValue = 1;
        counter.Step = 10;
        counter.HasGoal = true;
        counter.Goal = 30;
        counter.EndText = "Fini";

        var saved = CounterSettings.FromJson(source.CustomSource!.Settings);
        Assert.Equal(new CounterSettings { Template = "Tours : {value} / {goal}", StartValue = 1, Step = 10, Goal = 30, EndText = "Fini" }, saved);
        Assert.Equal("Tours : 1 / 30", Counter(source).Format());
    }

    [Fact]
    public void Settings_are_brought_back_in_range()
    {
        var settings = new CounterSettings { Minimum = 10, Maximum = -5, Step = 0, StartValue = 50, Goal = -100 }.Normalized();

        Assert.Equal(-5, settings.Minimum);
        Assert.Equal(10, settings.Maximum);
        Assert.Equal(1, settings.Step);
        Assert.Equal(10, settings.StartValue);
        Assert.Equal(-5, settings.Goal);

        var huge = new CounterSettings { Maximum = int.MaxValue, Step = 5000 }.Normalized();
        Assert.Equal(CounterSettings.MaxValue, huge.Maximum);
        Assert.Equal(CounterSettings.MaxStep, huge.Step);
    }

    [Fact]
    public void Settings_that_cannot_be_read_fall_back_on_the_defaults()
    {
        Assert.Equal(CounterSettings.Default, CounterSettings.FromJson(null));
        Assert.Equal(CounterSettings.Default, CounterSettings.FromJson(new JsonObject { ["step"] = "lots" }));

        var settings = new CounterSettings
        {
            Template = "{value}/{goal}",
            StartValue = -3,
            Step = 2,
            Goal = 8,
            EndText = "!",
            Minimum = -10,
            Maximum = 10
        };
        Assert.Equal(settings, CounterSettings.FromJson(settings.ToJson()));
    }

    [Fact]
    public void A_change_from_the_dock_reaches_the_engine_at_once_and_the_value_never_makes_the_scenes_unsaved()
    {
        var definition = new SourceDefinition
        {
            Name = "Compteur",
            Kind = SourceKind.Custom,
            Origin = SourceOrigin.Custom,
            Text = TextSourceSettings.Default,
            Custom = new CustomSourceDefinition { Type = CounterSourceViewModel.Key }
        };
        var (workspace, scene) = CustomSourceHostTests.Workspace(definition);
        var runtime = new CustomSourceHostTests.TextRuntime();
        using var host = new CustomSourceHost(workspace, runtime, CustomSourceCatalog.Builtin);
        var counter = (CounterSourceViewModel)Assert.Single(host.Sources);
        var saved = scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString();

        counter.AddCommand.Execute("1");

        Assert.Equal("1", runtime.Updates[^1].Settings.Text);
        Assert.Null(host.TickInterval);
        Assert.Equal(saved, scene.Sources[0].ToDefinition().Custom!.Settings?.ToJsonString());
    }

    [Fact]
    public void The_counter_is_offered_by_the_app_under_its_own_name_and_icon()
    {
        Assert.Same(CounterSourceViewModel.Kind, CustomSourceCatalog.Builtin.Find(CounterSourceViewModel.Key));

        var source = CounterSource(null);
        Assert.Equal("Compteur", source.Type);
        Assert.Equal(SourceIcons.Counter, source.IconPath);
    }

    private static SourceItemViewModel CounterSource(CounterSettings? settings) => new(new SourceDefinition
    {
        Name = "Compteur",
        Kind = SourceKind.Custom,
        Origin = SourceOrigin.Custom,
        Text = TextSourceSettings.Default,
        Custom = new CustomSourceDefinition { Type = CounterSourceViewModel.Key, Settings = settings?.ToJson() }
    });

    private static CounterSourceViewModel Counter(CounterSettings? settings = null) => Counter(CounterSource(settings));

    private static CounterSourceViewModel Counter(SourceItemViewModel source)
    {
        var kind = CounterSourceViewModel.Kind;
        return (CounterSourceViewModel)kind.Create(kind, new CustomSourceContext(source, source.CustomSource?.Settings, TimeProvider.System));
    }
}
