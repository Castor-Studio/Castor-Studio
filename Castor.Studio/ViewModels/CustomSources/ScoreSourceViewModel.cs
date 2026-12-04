using System.Globalization;
using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// Two sides and their score, updated live from the dock: a match, a tournament, a quiz. The
/// names and the template are part of the scene; the scores are live state, so they survive a
/// restart without the scenes ever looking modified.
/// </summary>
public sealed partial class ScoreSourceViewModel : CustomSourceViewModel
{
    public const string Key = "score";
    public const int MaxScore = 99_999;

    public static CustomSourceType Kind { get; } = new(
        Key, "Score", SourceIcons.Scoreboard,
        "Deux équipes et leur score, mis à jour en direct",
        (type, context) => new ScoreSourceViewModel(type, context));

    private static readonly string[] SettingProperties =
    [
        nameof(HomeName), nameof(AwayName), nameof(Template), nameof(TemplateError), nameof(HasTemplateError),
        nameof(Step), nameof(StepLabel), nameof(NegativeStepLabel), nameof(AllowNegative), nameof(MinScore)
    ];

    private static readonly string[] ScoreProperties = [nameof(HomeScore), nameof(AwayScore), nameof(CanReset)];

    private const string Home = "home";
    private const string HomeScorePlaceholder = "homeScore";
    private const string Away = "away";
    private const string AwayScorePlaceholder = "awayScore";
    private static readonly TextTemplate Placeholders = new(Home, HomeScorePlaceholder, Away, AwayScorePlaceholder);

    private ScoreSettings _settings;
    private int _home;
    private int _away;

    // The template on stream: the last one that could be shown. One being typed, or a broken one
    // loaded from a file, is reported in the dock and never reaches the stream.
    private string _shownTemplate;
    private string _templateError;

    private ScoreSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = ScoreSettings.FromJson(context.Settings);
        _templateError = Check(_settings.Template);
        _shownTemplate = _templateError.Length == 0 ? _settings.Template : ScoreSettings.DefaultTemplate;
    }

    public ScoreSettings Settings => _settings;

    public string HomeName
    {
        get => _settings.HomeName;
        set => Change(_settings with { HomeName = value });
    }

    public string AwayName
    {
        get => _settings.AwayName;
        set => Change(_settings with { AwayName = value });
    }

    public string Template
    {
        get => _settings.Template;
        set
        {
            _templateError = Check(value ?? "");
            if (_templateError.Length == 0) _shownTemplate = value!;
            Change(_settings with { Template = value ?? "" });
        }
    }

    public string TemplateError => _templateError;
    public bool HasTemplateError => _templateError.Length > 0;

    public decimal? Step
    {
        get => _settings.Step;
        set
        {
            // An emptied field is a half-typed value, not a step of zero.
            if (value is { } step) Change(_settings with { Step = (int)step });
        }
    }

    public string StepLabel => $"+{_settings.Step}";
    public string NegativeStepLabel => $"−{_settings.Step}";

    public bool AllowNegative
    {
        get => _settings.AllowNegative;
        set => Change(_settings with { AllowNegative = value });
    }

    public decimal MinScore => _settings.AllowNegative ? -MaxScore : 0;

    // Typed straight into the dock.
    public decimal? HomeScore
    {
        get => _home;
        set
        {
            if (value is { } score) SetScores((int)score, _away);
        }
    }

    public decimal? AwayScore
    {
        get => _away;
        set
        {
            if (value is { } score) SetScores(_home, (int)score);
        }
    }

    public bool CanReset => _home != 0 || _away != 0;

    public override string Format() =>
        Placeholders.Render(_shownTemplate, Value, out _) ?? "";

    // What is wrong with a template, in the operator's words; empty when it can be shown.
    private string Check(string template) =>
        Placeholders.Render(template, Value, out var error) == null ? error : "";

    private string? Value(string placeholder) => placeholder switch
    {
        Home => _settings.HomeName,
        Away => _settings.AwayName,
        HomeScorePlaceholder => _home.ToString(CultureInfo.InvariantCulture),
        _ => _away.ToString(CultureInfo.InvariantCulture)
    };

    public override JsonObject SaveSettings() => _settings.ToJson();

    public override JsonObject? SaveState() =>
        CanReset ? new JsonObject { ["home"] = _home, ["away"] = _away } : null;

    public override void RestoreState(JsonObject state)
    {
        var home = state["home"]?.GetValue<int>() ?? throw new FormatException("No home score.");
        var away = state["away"]?.GetValue<int>() ?? throw new FormatException("No away score.");
        (_home, _away) = (Clamp(home), Clamp(away));
    }

    /// <summary>Adds to the home score: a number, or "step" / "-step" for the custom step.</summary>
    [RelayCommand]
    private void AddHome(string? amount) => SetScores(_home + Amount(amount), _away);

    [RelayCommand]
    private void AddAway(string? amount) => SetScores(_home, _away + Amount(amount));

    // Names and scores change sides together: the home team stays the home team on screen.
    [RelayCommand]
    private void Swap()
    {
        var scores = (_away, _home);
        Change(_settings with { HomeName = _settings.AwayName, AwayName = _settings.HomeName });
        SetScores(scores.Item1, scores.Item2);
    }

    [RelayCommand]
    private void Reset() => SetScores(0, 0);

    private int Amount(string? amount) => amount switch
    {
        "step" => _settings.Step,
        "-step" => -_settings.Step,
        _ => int.TryParse(amount, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0
    };

    private void SetScores(int home, int away)
    {
        (home, away) = (Clamp(home), Clamp(away));
        if (home == _home && away == _away)
        {
            // A refused value typed in the dock still has to show the one kept.
            foreach (var name in ScoreProperties) OnPropertyChanged(name);
            return;
        }

        (_home, _away) = (home, away);
        foreach (var name in ScoreProperties) OnPropertyChanged(name);
        CommitState();
    }

    private int Clamp(int score) => Math.Clamp(score, _settings.AllowNegative ? -MaxScore : 0, MaxScore);

    private void Change(ScoreSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        _settings = settings;
        foreach (var name in SettingProperties) OnPropertyChanged(name);
        CommitSettings();

        // No more going below zero brings negative scores back to it.
        SetScores(_home, _away);
    }
}
