using System.Globalization;
using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// One number with a label, changed live from the dock: deaths in a game, laps, attendees. The
/// template, the bounds and the goal are part of the scene; the value is live state, so it
/// survives a restart without the scenes ever looking modified.
/// </summary>
public sealed partial class CounterSourceViewModel : CustomSourceViewModel
{
    public const string Key = "counter";

    public static CustomSourceType Kind { get; } = new(
        Key, "Compteur", SourceIcons.Counter,
        "Une valeur à faire monter ou descendre en direct, avec un objectif",
        (type, context) => new CounterSourceViewModel(type, context));

    private const string ValuePlaceholder = "value";
    private const string GoalPlaceholder = "goal";
    private static readonly TextTemplate Placeholders = new(ValuePlaceholder, GoalPlaceholder);

    private static readonly string[] SettingProperties =
    [
        nameof(Template), nameof(TemplateError), nameof(HasTemplateError),
        nameof(StartValue), nameof(ResetLabel), nameof(Step), nameof(StepLabel), nameof(NegativeStepLabel),
        nameof(HasGoal), nameof(Goal), nameof(EndText),
        nameof(HasMinimum), nameof(Minimum), nameof(HasMaximum), nameof(Maximum), nameof(Lowest), nameof(Highest)
    ];

    private static readonly string[] ValueProperties =
        [nameof(Value), nameof(CanReset), nameof(IsGoalReached), nameof(GoalStatus), nameof(TemplateError), nameof(HasTemplateError)];

    private CounterSettings _settings;
    private int _value;

    // The template on stream: the last one that could be shown. One being typed, or one that
    // names {goal} while there is none, is reported in the dock and never reaches the stream.
    private string _shownTemplate;
    private string _templateError = "";

    private CounterSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = CounterSettings.FromJson(context.Settings);
        _value = _settings.StartValue;
        _shownTemplate = "{" + ValuePlaceholder + "}";
        CheckTemplate();
    }

    public CounterSettings Settings => _settings;

    public string Template
    {
        get => _settings.Template;
        set => Change(_settings with { Template = value ?? "" });
    }

    public string TemplateError => _templateError;
    public bool HasTemplateError => _templateError.Length > 0;

    public decimal? StartValue
    {
        get => _settings.StartValue;
        set
        {
            // An emptied field is a half-typed value, not a zero.
            if (value is { } start) Change(_settings with { StartValue = (int)start });
        }
    }

    public string ResetLabel => $"Revenir à {_settings.StartValue.ToString(CultureInfo.InvariantCulture)}";

    public decimal? Step
    {
        get => _settings.Step;
        set
        {
            if (value is { } step) Change(_settings with { Step = (int)step });
        }
    }

    public string StepLabel => $"+{_settings.Step}";
    public string NegativeStepLabel => $"−{_settings.Step}";

    // A goal, a minimum or a maximum turned on starts beyond what has been counted so far, so
    // turning it on never moves the value.
    public bool HasGoal
    {
        get => _settings.Goal != null;
        set
        {
            if (value == HasGoal) return;
            var goal = Math.Max(_value, _settings.StartValue) + 10;
            Change(_settings with { Goal = value ? Math.Min(goal, Highest) : null });
        }
    }

    public decimal? Goal
    {
        get => _settings.Goal;
        set
        {
            if (value is { } goal && HasGoal) Change(_settings with { Goal = (int)goal });
        }
    }

    public string EndText
    {
        get => _settings.EndText;
        set => Change(_settings with { EndText = value ?? "" });
    }

    public bool HasMinimum
    {
        get => _settings.Minimum != null;
        set
        {
            if (value == HasMinimum) return;
            Change(_settings with { Minimum = value ? Math.Min(_value, _settings.StartValue) : null });
        }
    }

    public decimal? Minimum
    {
        get => _settings.Minimum;
        set
        {
            if (value is { } minimum && HasMinimum) Change(_settings with { Minimum = (int)minimum });
        }
    }

    public bool HasMaximum
    {
        get => _settings.Maximum != null;
        set
        {
            if (value == HasMaximum) return;
            Change(_settings with { Maximum = value ? Math.Max(_value, _settings.StartValue) : null });
        }
    }

    public decimal? Maximum
    {
        get => _settings.Maximum;
        set
        {
            if (value is { } maximum && HasMaximum) Change(_settings with { Maximum = (int)maximum });
        }
    }

    // What the value field accepts: the bounds, or the widest range.
    public int Lowest => _settings.Minimum ?? -CounterSettings.MaxValue;
    public int Highest => _settings.Maximum ?? CounterSettings.MaxValue;

    // Typed straight into the dock.
    public decimal? Value
    {
        get => _value;
        set
        {
            if (value is { } typed) SetValue((int)typed);
        }
    }

    public bool CanReset => _value != _settings.StartValue;

    // Counting toward the goal from the start, whichever way that is.
    public bool IsGoalReached => _settings.Goal is { } goal
                                 && (_settings.StartValue <= goal ? _value >= goal : _value <= goal);

    public string GoalStatus => _settings.Goal is not { } goal
        ? ""
        : IsGoalReached
            ? "Objectif atteint"
            : $"Objectif : {_value.ToString(CultureInfo.InvariantCulture)} / {goal.ToString(CultureInfo.InvariantCulture)}";

    public override string Format()
    {
        if (IsGoalReached && _settings.EndText.Length > 0) return _settings.EndText;

        var template = _templateError.Length == 0 ? _settings.Template : _shownTemplate;
        return Placeholders.Render(template, Placeholder, out _)
               ?? _value.ToString(CultureInfo.InvariantCulture);
    }

    private string? Placeholder(string name) => name == GoalPlaceholder
        ? _settings.Goal?.ToString(CultureInfo.InvariantCulture)
        : _value.ToString(CultureInfo.InvariantCulture);

    public override JsonObject SaveSettings() => _settings.ToJson();

    public override JsonObject? SaveState() => CanReset ? new JsonObject { ["value"] = _value } : null;

    public override void RestoreState(JsonObject state)
    {
        _value = Clamp(state["value"]?.GetValue<int>() ?? throw new FormatException("No counter value."));
        CheckTemplate();
    }

    /// <summary>Adds to the value: a number, or "step" / "-step" for the custom step.</summary>
    [RelayCommand]
    private void Add(string? amount) => SetValue(_value + amount switch
    {
        "step" => _settings.Step,
        "-step" => -_settings.Step,
        _ => int.TryParse(amount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : 0
    });

    [RelayCommand]
    private void Reset() => SetValue(_settings.StartValue);

    private void SetValue(int value)
    {
        value = Clamp(value);
        var changed = value != _value;
        _value = value;
        CheckTemplate();

        // A refused value typed in the dock still has to show the one kept.
        foreach (var name in ValueProperties) OnPropertyChanged(name);
        if (changed) CommitState();
    }

    // The bounds, and the goal as a stop: counting toward it, the value goes no further.
    private int Clamp(int value)
    {
        var low = Lowest;
        var high = Highest;
        if (_settings.Goal is { } goal)
        {
            if (_settings.StartValue <= goal) high = Math.Min(high, goal);
            else low = Math.Max(low, goal);
        }

        return Math.Clamp(value, low, high);
    }

    private void Change(CounterSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        _settings = settings;
        CheckTemplate();
        foreach (var name in SettingProperties) OnPropertyChanged(name);
        CommitSettings();

        // New bounds or a new goal bring the value inside them.
        SetValue(_value);
    }

    // Whether the template can be shown with what there is now: {goal} has nothing to show
    // without a goal.
    private void CheckTemplate()
    {
        _templateError = Placeholders.Render(_settings.Template, Placeholder, out var error) == null ? error : "";
        if (_templateError.Length == 0) _shownTemplate = _settings.Template;
    }
}
