using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// Messages shown one after the other, each for its own time: sponsors, links, the schedule. The
/// messages and how they rotate are part of the scene; which one is on screen and whether the
/// rotation is paused are live state, so they survive a restart without the scenes ever looking
/// modified.
/// </summary>
/// <remarks>
/// Whole messages are swapped: smooth scrolling needs OBS's scroll filter, which LibObs does not
/// expose yet. A message is only ever shown while it is in the list, enabled and not empty; with
/// none such, the text is emptied rather than replaced by a placeholder.
/// </remarks>
public sealed partial class TickerSourceViewModel : CustomSourceViewModel
{
    public const string Key = "ticker";

    public static CustomSourceType Kind { get; } = new(
        Key, "Annonces", SourceIcons.Ticker,
        "Des messages qui se succèdent à l'écran : partenaires, réseaux, programme",
        (type, context) => new TickerSourceViewModel(type, context));

    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(100);
    private const int HistoryLength = 100;

    private static readonly string[] SettingProperties =
    [
        nameof(DurationSeconds), nameof(IsSequential), nameof(IsShuffled), nameof(Prefix), nameof(Separator),
        nameof(CanAdd)
    ];

    private static readonly string[] RotationProperties =
        [nameof(IsPaused), nameof(PauseLabel), nameof(Status), nameof(HasNothingToShow), nameof(CanMove)];

    private TickerSettings _settings;

    // The message on screen, null while none can be shown.
    private Guid? _currentId;
    private bool _paused;

    // When the current message came on screen, on the monotonic clock: a late tick delays the
    // next message, it never shortens the one after.
    private readonly long _origin;
    private TimeSpan _shownAt;

    // Shuffled order: what is left of this round, and what was shown, for "previous".
    private readonly Queue<Guid> _round = new();
    private readonly List<Guid> _history = [];

    [ObservableProperty] private string _newMessage = "";

    private TickerSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = TickerSettings.FromJson(context.Settings);
        _origin = Time.GetTimestamp();
        foreach (var message in _settings.Messages) Messages.Add(new TickerMessageViewModel(this, message));
        _currentId = Showable().FirstOrDefault()?.Id;
        RefreshItems();
    }

    public TickerSettings Settings => _settings;

    /// <summary>The list the dock edits, in order.</summary>
    public ObservableCollection<TickerMessageViewModel> Messages { get; } = [];

    // Null is a half-typed value, not a duration.
    public decimal? DurationSeconds
    {
        get => _settings.DurationSeconds;
        set
        {
            if (value is { } seconds) Change(_settings with { DurationSeconds = (int)seconds });
        }
    }

    public bool IsSequential
    {
        get => _settings.Order == TickerOrder.Sequential;
        set
        {
            if (value) ChangeOrder(TickerOrder.Sequential);
        }
    }

    public bool IsShuffled
    {
        get => _settings.Order == TickerOrder.Shuffled;
        set
        {
            if (value) ChangeOrder(TickerOrder.Shuffled);
        }
    }

    public string Prefix
    {
        get => _settings.Prefix;
        set => Change(_settings with { Prefix = value ?? "" });
    }

    public string Separator
    {
        get => _settings.Separator;
        set => Change(_settings with { Separator = value ?? "" });
    }

    public bool IsPaused => _paused;
    public string PauseLabel => _paused ? "Reprendre" : "Pause";

    public bool CanAdd => Messages.Count < TickerSettings.MaxMessages;

    // Next and previous need somewhere else to go.
    public bool CanMove => Showable().Skip(1).Any();

    public bool HasNothingToShow => _currentId == null;

    public string Status
    {
        get
        {
            var showable = Showable().ToList();
            if (showable.Count == 0)
            {
                return Messages.Count == 0
                    ? "Aucun message : rien n'est affiché."
                    : "Aucun message actif : rien n'est affiché.";
            }

            var position = showable.FindIndex(message => message.Id == _currentId) + 1;
            var status = $"Message {position} sur {showable.Count}";
            return _paused ? status + " · en pause" : status;
        }
    }

    public override string Format()
    {
        if (Current() is not { } message) return "";
        return _settings.Prefix.Length > 0 ? _settings.Prefix + _settings.Separator + message.Text : message.Text;
    }

    public override TimeSpan? RefreshInterval => !_paused && CanMove ? Refresh : null;

    protected internal override void Advance()
    {
        if (_paused || !CanMove || Current() is not { } message) return;

        var now = Now();
        var moved = false;
        var showable = Showable().Count();
        for (var step = 0; now - _shownAt >= _settings.DurationOf(message) && step < showable; step++)
        {
            _shownAt += _settings.DurationOf(message);
            if (NextId() is not { } next || Find(next) is not { } following) break;
            MoveTo(next, remember: true);
            message = following;
            moved = true;
        }

        // Far behind (the computer slept): the message shown now gets its full time.
        if (now - _shownAt >= _settings.DurationOf(message)) _shownAt = now;
        if (moved) Moved();
    }

    public override JsonObject SaveSettings() => _settings.ToJson();

    public override JsonObject? SaveState() => _currentId == null && !_paused
        ? null
        : new JsonObject { ["current"] = _currentId?.ToString(), ["paused"] = _paused };

    public override void RestoreState(JsonObject state)
    {
        _paused = state["paused"]?.GetValue<bool>() ?? false;
        if (state["current"]?.GetValue<string>() is { } current && Guid.TryParse(current, out var id)
            && Find(id) is { IsShowable: true })
        {
            _currentId = id;
        }

        _shownAt = Now();
        RefreshItems();
    }

    [RelayCommand]
    private void TogglePause()
    {
        _paused = !_paused;
        // Resumed, the message on screen gets its full time again.
        if (!_paused) _shownAt = Now();
        Moved();
    }

    [RelayCommand]
    private void Next()
    {
        if (NextId() is { } next) Jump(next, remember: true);
    }

    [RelayCommand]
    private void Previous()
    {
        if (PreviousId() is { } previous) Jump(previous, remember: false);
    }

    [RelayCommand]
    private void Add()
    {
        var text = NewMessage.Trim();
        if (text.Length == 0 || !CanAdd) return;

        Messages.Add(new TickerMessageViewModel(this, new TickerMessage { Text = text }));
        NewMessage = "";
        CommitMessages();
    }

    internal void ShowNow(TickerMessageViewModel item)
    {
        if (item.Message.IsShowable) Jump(item.Id, remember: true);
    }

    internal void Move(TickerMessageViewModel item, int offset)
    {
        var from = Messages.IndexOf(item);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= Messages.Count) return;

        Messages.Move(from, to);
        CommitMessages();
    }

    internal void Remove(TickerMessageViewModel item)
    {
        var index = Messages.IndexOf(item);
        if (index < 0) return;

        var before = _currentId;
        // The message on screen gives way to the next one before it goes.
        if (item.Id == _currentId)
        {
            _currentId = Showable().Where(message => message.Id != item.Id).Any() ? NextInList(item.Id) : null;
            _shownAt = Now();
        }

        Messages.RemoveAt(index);
        CommitMessages();
        if (_currentId != before) CommitState();
    }

    internal void Edit(TickerMessageViewModel item, TickerMessage message)
    {
        item.Message = message;
        CommitMessages();
    }

    private void CommitMessages() => Change(_settings with { Messages = Messages.Select(item => item.Message).ToList() });

    private void ChangeOrder(TickerOrder order)
    {
        _round.Clear();
        Change(_settings with { Order = order });
    }

    private void Change(TickerSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        // A rotation starting now (a second message) gives the first one its full time.
        var wasMoving = CanMove;

        _settings = settings;
        for (var index = 0; index < Messages.Count; index++) Messages[index].Message = settings.Messages[index];
        if (!wasMoving) _shownAt = Now();

        EnsureCurrent();
        foreach (var name in SettingProperties) OnPropertyChanged(name);
        RefreshItems();
        CommitSettings();
    }

    // The message on screen is still one that can be: if it was disabled or emptied, the next
    // one takes its place; with none left, nothing shows.
    private void EnsureCurrent()
    {
        if (Current() != null) return;

        var previous = _currentId;
        _currentId = previous is { } id && Find(id) != null ? NextInList(id) : Showable().FirstOrDefault()?.Id;
        _shownAt = Now();
        if (previous != _currentId) CommitState();
    }

    private void Jump(Guid id, bool remember)
    {
        MoveTo(id, remember);
        _shownAt = Now();
        Moved();
    }

    private void MoveTo(Guid id, bool remember)
    {
        if (remember && _currentId is { } current && current != id)
        {
            _history.Add(current);
            if (_history.Count > HistoryLength) _history.RemoveAt(0);
        }

        _currentId = id;
    }

    // The rotation moved: the dock shows where it is, and it is kept for the next launch.
    private void Moved()
    {
        RefreshItems();
        CommitState();
    }

    private Guid? NextId()
    {
        if (_currentId is not { } current) return Showable().FirstOrDefault()?.Id;
        return _settings.Order == TickerOrder.Shuffled ? NextShuffled(current) : NextInList(current);
    }

    private Guid? PreviousId()
    {
        if (_currentId is not { } current) return null;

        if (_settings.Order == TickerOrder.Shuffled)
        {
            while (_history.Count > 0)
            {
                var last = _history[^1];
                _history.RemoveAt(_history.Count - 1);
                if (last != current && Find(last) is { IsShowable: true }) return last;
            }
        }

        return InList(current, -1);
    }

    private Guid? NextInList(Guid from) => InList(from, 1);

    // The first message that can be shown, going one way from this one, around the list.
    private Guid? InList(Guid from, int direction)
    {
        var list = _settings.Messages;
        var start = list.ToList().FindIndex(message => message.Id == from);
        if (start < 0) return Showable().FirstOrDefault()?.Id;

        for (var step = 1; step <= list.Count; step++)
        {
            var candidate = list[((start + direction * step) % list.Count + list.Count) % list.Count];
            if (candidate.IsShowable) return candidate.Id;
        }

        return null;
    }

    // Every message once per round, the round in a new order, never the one on screen next.
    private Guid? NextShuffled(Guid current)
    {
        var showable = Showable().Select(message => message.Id).ToList();
        if (showable.Count == 0) return null;
        if (showable.Count == 1) return showable[0];

        while (_round.TryDequeue(out var id))
        {
            if (id != current && showable.Contains(id)) return id;
        }

        var round = showable.OrderBy(_ => Random.Shared.Next()).ToList();
        if (round[0] == current) (round[0], round[^1]) = (round[^1], round[0]);
        foreach (var id in round.Skip(1)) _round.Enqueue(id);
        return round[0];
    }

    private TickerMessage? Current() => _currentId is { } id && Find(id) is { IsShowable: true } message ? message : null;

    private TickerMessage? Find(Guid id) => _settings.Messages.FirstOrDefault(message => message.Id == id);

    private IEnumerable<TickerMessage> Showable() => _settings.Messages.Where(message => message.IsShowable);

    private TimeSpan Now() => Time.GetElapsedTime(_origin);

    private void RefreshItems()
    {
        for (var index = 0; index < Messages.Count; index++)
        {
            Messages[index].Refresh(Messages[index].Id == _currentId, index == 0, index == Messages.Count - 1);
        }

        foreach (var name in RotationProperties) OnPropertyChanged(name);
        OnPropertyChanged(nameof(CanAdd));
    }
}

/// <summary>One message as the ticker's dock edits it.</summary>
public sealed partial class TickerMessageViewModel(TickerSourceViewModel owner, TickerMessage message) : ObservableObject
{
    private TickerMessage _message = message;

    [ObservableProperty] private bool _isCurrent;
    [ObservableProperty] private bool _canMoveUp;
    [ObservableProperty] private bool _canMoveDown;

    internal TickerMessage Message
    {
        get => _message;
        set
        {
            if (_message == value) return;
            _message = value;
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(Enabled));
            OnPropertyChanged(nameof(DurationSeconds));
            OnPropertyChanged(nameof(CanShow));
        }
    }

    public Guid Id => _message.Id;

    public string Text
    {
        get => _message.Text;
        set => owner.Edit(this, _message with { Text = value ?? "" });
    }

    public bool Enabled
    {
        get => _message.Enabled;
        set => owner.Edit(this, _message with { Enabled = value });
    }

    // Emptied, the message takes the ticker's own duration again.
    public decimal? DurationSeconds
    {
        get => _message.DurationSeconds;
        set => owner.Edit(this, _message with { DurationSeconds = value is { } seconds ? (int)seconds : null });
    }

    public bool CanShow => _message.IsShowable;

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
