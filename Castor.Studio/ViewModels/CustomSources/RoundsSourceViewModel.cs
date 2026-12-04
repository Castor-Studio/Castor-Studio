using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// Where a match or an event stands: Manche 3 / 5, or a named stage such as Q2 or Mi-temps,
/// moved on from the dock. The mode, the template and the stages are part of the scene; the
/// current round or stage is live state, so it survives a restart without the scenes ever
/// looking modified.
/// </summary>
/// <remarks>
/// Each mode keeps its own position: switching from numbers to stages and back finds the round
/// where it was. Past the last one, the end text shows if there is one; without it, the last
/// round or stage is as far as it goes.
/// </remarks>
public sealed partial class RoundsSourceViewModel : CustomSourceViewModel
{
    public const string Key = "rounds";

    public static CustomSourceType Kind { get; } = new(
        Key, "Manches", SourceIcons.Rounds,
        "La manche, la période ou l'étape en cours : Manche 2 / 5, Mi-temps",
        (type, context) => new RoundsSourceViewModel(type, context));

    private const string CurrentPlaceholder = "current";
    private const string TotalPlaceholder = "total";
    private static readonly TextTemplate Placeholders = new(CurrentPlaceholder, TotalPlaceholder);

    private static readonly string[] DockProperties =
    [
        nameof(IsNumbered), nameof(IsStaged), nameof(Template), nameof(TemplateError), nameof(HasTemplateError),
        nameof(ShowsTemplateError), nameof(Total), nameof(EndText), nameof(CanAdd),
        nameof(Current), nameof(IsFinished), nameof(CanPrevious), nameof(CanNext), nameof(NextLabel), nameof(CanReset),
        nameof(Status)
    ];

    private RoundsSettings _settings;

    // Where the match stands, in each mode: the round from 1, the stage by its id (null
    // without stages), and whether it went past the last one.
    private int _round = 1;
    private Guid? _stageId;
    private bool _finished;

    // The template on stream: the last one that could be shown. One being typed is reported in
    // the dock and never reaches the stream.
    private string _shownTemplate;
    private string _templateError = "";

    [ObservableProperty] private string _newStage = "";

    private RoundsSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = RoundsSettings.FromJson(context.Settings);
        _stageId = FirstStageId();
        _shownTemplate = RoundsSettings.Default.Template;
        foreach (var stage in _settings.Stages) Stages.Add(new RoundStageViewModel(this, stage));
        CheckTemplate();
        RefreshItems();
    }

    public RoundsSettings Settings => _settings;

    /// <summary>The stages the dock edits, in order.</summary>
    public ObservableCollection<RoundStageViewModel> Stages { get; } = [];

    public bool IsNumbered
    {
        get => _settings.Mode == RoundsMode.Numbered;
        set
        {
            if (value) Change(_settings with { Mode = RoundsMode.Numbered });
        }
    }

    public bool IsStaged
    {
        get => _settings.Mode == RoundsMode.Stages;
        set
        {
            if (value) Change(_settings with { Mode = RoundsMode.Stages });
        }
    }

    public string Template
    {
        get => _settings.Template;
        set => Change(_settings with { Template = value ?? "" });
    }

    public string TemplateError => _templateError;
    public bool HasTemplateError => _templateError.Length > 0;

    // Stages show their names: the template is only theirs to worry about with numbers.
    public bool ShowsTemplateError => IsNumbered && HasTemplateError;

    // Null is a half-typed value, not a total.
    public decimal? Total
    {
        get => _settings.Total;
        set
        {
            if (value is { } total) Change(_settings with { Total = (int)total });
        }
    }

    public string EndText
    {
        get => _settings.EndText;
        set => Change(_settings with { EndText = value ?? "" });
    }

    public bool CanAdd => Stages.Count < RoundsSettings.MaxStages;

    /// <summary>The current round, typed straight into the dock to jump to it.</summary>
    public decimal? Current
    {
        get => _round;
        set
        {
            if (value is { } round) Jump(() => _round = Math.Clamp((int)round, 1, _settings.Total));
        }
    }

    public bool IsFinished => _finished;

    // Where the mode stands, from 0, and how many rounds or stages it goes through.
    private int Position => IsNumbered ? _round - 1 : Math.Max(StageIndex(), 0);
    private int Count => IsNumbered ? _settings.Total : _settings.Stages.Count;
    private bool IsAtLast => Position >= Count - 1;
    private bool HasEndText => _settings.EndText.Length > 0;

    public bool CanPrevious => _finished || Position > 0;
    public bool CanNext => Count > 0 && !_finished && (!IsAtLast || HasEndText);
    public bool CanReset => _finished || Position > 0;

    // From the last one, "next" brings the end text on.
    public string NextLabel => !_finished && Count > 0 && IsAtLast && HasEndText ? "Fin  ▶" : "Suivant  ▶";

    public string Status
    {
        get
        {
            if (_finished) return "Terminé : le texte de fin est affiché.";
            if (IsNumbered) return $"Manche {Number(_round)} sur {Number(_settings.Total)}";
            if (Count == 0) return "Aucune étape : rien n'est affiché.";
            return $"Étape {Number(Position + 1)} sur {Number(Count)}";
        }
    }

    public override string Format()
    {
        if (_finished && HasEndText) return _settings.EndText;
        if (!IsNumbered) return CurrentStage()?.Name ?? "";

        var template = _templateError.Length == 0 ? _settings.Template : _shownTemplate;
        return Placeholders.Render(template, Placeholder, out _) ?? Number(_round);
    }

    private string Placeholder(string name) => Number(name == TotalPlaceholder ? _settings.Total : _round);

    public override JsonObject SaveSettings() => _settings.ToJson();

    public override JsonObject? SaveState()
    {
        if (_round == 1 && _stageId == FirstStageId() && !_finished) return null;
        return new JsonObject { ["round"] = _round, ["stage"] = _stageId?.ToString(), ["finished"] = _finished };
    }

    public override void RestoreState(JsonObject state)
    {
        _round = Math.Clamp(state["round"]?.GetValue<int>() ?? 1, 1, _settings.Total);
        if (state["stage"]?.GetValue<string>() is { } stage && Guid.TryParse(stage, out var id) && FindStage(id) != null)
            _stageId = id;
        _finished = (state["finished"]?.GetValue<bool>() ?? false) && HasEndText;
        RefreshItems();
    }

    [RelayCommand]
    private void Next()
    {
        if (!CanNext) return;
        Jump(() =>
        {
            if (IsAtLast) _finished = true;
            else MoveTo(Position + 1);
        });
    }

    [RelayCommand]
    private void Previous()
    {
        if (!CanPrevious) return;

        // Back from the end text: to the last one, where it was.
        var wasFinished = _finished;
        Jump(() =>
        {
            if (!wasFinished) MoveTo(Position - 1);
        });
    }

    [RelayCommand]
    private void Reset() => Jump(() => MoveTo(0));

    [RelayCommand]
    private void Add()
    {
        var name = NewStage.Trim();
        if (name.Length == 0 || !CanAdd) return;

        Stages.Add(new RoundStageViewModel(this, new RoundStage { Name = name }));
        NewStage = "";
        CommitStages();
    }

    internal void ShowNow(RoundStageViewModel item) => Jump(() => _stageId = item.Id);

    internal void Move(RoundStageViewModel item, int offset)
    {
        var from = Stages.IndexOf(item);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= Stages.Count) return;

        Stages.Move(from, to);
        CommitStages();
    }

    internal void Remove(RoundStageViewModel item)
    {
        if (!Stages.Remove(item)) return;
        CommitStages();
    }

    internal void Rename(RoundStageViewModel item, string name)
    {
        item.Stage = item.Stage with { Name = name };
        CommitStages();
    }

    private void CommitStages() => Change(_settings with { Stages = Stages.Select(item => item.Stage).ToList() });

    // Any jump leaves the end text: the match is back on.
    private void Jump(Action move)
    {
        var before = (_round, _stageId, _finished);
        _finished = false;
        move();

        RefreshItems();
        if ((_round, _stageId, _finished) != before) CommitState();
    }

    private void MoveTo(int position)
    {
        if (IsNumbered) _round = Math.Clamp(position + 1, 1, _settings.Total);
        else if (_settings.Stages.Count > 0) _stageId = _settings.Stages[Math.Clamp(position, 0, _settings.Stages.Count - 1)].Id;
    }

    private void Change(RoundsSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        var before = (_round, _stageId, _finished);
        _settings = settings;
        for (var index = 0; index < Stages.Count; index++) Stages[index].Stage = settings.Stages[index];

        // A smaller total brings the round inside it; a stage removed gives way to the first one;
        // without an end text, there is no end to show.
        _round = Math.Min(_round, settings.Total);
        if (_stageId is not { } id || FindStage(id) == null) _stageId = FirstStageId();
        if (!HasEndText) _finished = false;

        CheckTemplate();
        RefreshItems();
        CommitSettings();
        if ((_round, _stageId, _finished) != before) CommitState();
    }

    private void CheckTemplate()
    {
        _templateError = Placeholders.Render(_settings.Template, Placeholder, out var error) == null ? error : "";
        if (_templateError.Length == 0) _shownTemplate = _settings.Template;
    }

    private RoundStage? CurrentStage() => _stageId is { } id ? FindStage(id) : null;

    private RoundStage? FindStage(Guid id) => _settings.Stages.FirstOrDefault(stage => stage.Id == id);

    private int StageIndex() => _settings.Stages.ToList().FindIndex(stage => stage.Id == _stageId);

    private Guid? FirstStageId() => _settings.Stages.Count > 0 ? _settings.Stages[0].Id : null;

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private void RefreshItems()
    {
        for (var index = 0; index < Stages.Count; index++)
        {
            var item = Stages[index];
            item.Refresh(!_finished && item.Id == _stageId, index == 0, index == Stages.Count - 1);
        }

        foreach (var name in DockProperties) OnPropertyChanged(name);
    }
}

/// <summary>One stage as the rounds' dock edits it.</summary>
public sealed partial class RoundStageViewModel(RoundsSourceViewModel owner, RoundStage stage) : ObservableObject
{
    private RoundStage _stage = stage;

    [ObservableProperty] private bool _isCurrent;
    [ObservableProperty] private bool _canMoveUp;
    [ObservableProperty] private bool _canMoveDown;

    internal RoundStage Stage
    {
        get => _stage;
        set
        {
            if (_stage == value) return;
            _stage = value;
            OnPropertyChanged(nameof(Name));
        }
    }

    public Guid Id => _stage.Id;

    public string Name
    {
        get => _stage.Name;
        set => owner.Rename(this, value ?? "");
    }

    internal void Refresh(bool isCurrent, bool isFirst, bool isLast)
    {
        IsCurrent = isCurrent;
        CanMoveUp = !isFirst;
        CanMoveDown = !isLast;
    }

    [RelayCommand]
    private void ShowNow() => owner.ShowNow(this);

    [RelayCommand]
    private void MoveUp() => owner.Move(this, -1);

    [RelayCommand]
    private void MoveDown() => owner.Move(this, 1);

    [RelayCommand]
    private void Remove() => owner.Remove(this);
}
