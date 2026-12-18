using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// A short message put on screen in one click: a break, a technical problem, a call to action.
/// Prepared messages are part of the scene; which one is on screen, or the text typed for the
/// occasion, is live state, so it survives a restart without the scenes ever looking modified.
/// </summary>
/// <remarks>
/// One message at a time: showing another replaces it. Showing and hiding go through the scene
/// item's visibility (<see cref="IsShown"/>), never by emptying the text.
/// </remarks>
public sealed partial class QuickMessageSourceViewModel : CustomSourceViewModel
{
    public const string Key = "quickMessage";

    public static CustomSourceType Kind { get; } = new(
        Key, "Messages rapides", SourceIcons.QuickMessage,
        "Un message affiché ou masqué en un clic : pause, souci technique, appel à l'action",
        (type, context) => new QuickMessageSourceViewModel(type, context));

    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(100);

    private static readonly string[] SettingProperties = [nameof(HasFreeTextAutoHide), nameof(FreeTextAutoHideSeconds), nameof(CanAdd)];
    private static readonly string[] DisplayProperties = [nameof(IsOnScreen), nameof(Status), nameof(CanShowFreeText)];

    private QuickMessageSettings _settings;

    // What the source holds: a prepared message, followed through its edits, or a typed text.
    // Kept while hidden, so the text never changes as the message goes.
    private Guid? _messageId;
    private string _typedText = "";
    private bool _shown;

    // When the message came on screen, on the monotonic clock, for the auto-hide.
    private readonly long _origin;
    private TimeSpan _shownAt;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanShowFreeText))]
    private string _freeText = "";

    [ObservableProperty] private string _newMessage = "";

    private QuickMessageSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = QuickMessageSettings.FromJson(context.Settings);
        _origin = Time.GetTimestamp();
        foreach (var message in _settings.Messages) Messages.Add(new QuickMessageViewModel(this, message));
        RefreshItems();
    }

    public QuickMessageSettings Settings => _settings;

    /// <summary>The prepared messages the dock edits, in order.</summary>
    public ObservableCollection<QuickMessageViewModel> Messages { get; } = [];

    public bool HasFreeTextAutoHide
    {
        get => _settings.FreeTextAutoHideSeconds != null;
        set
        {
            if (value == HasFreeTextAutoHide) return;
            Change(_settings with { FreeTextAutoHideSeconds = value ? 10 : null });
        }
    }

    // Null is a half-typed value, not a delay.
    public decimal? FreeTextAutoHideSeconds
    {
        get => _settings.FreeTextAutoHideSeconds;
        set
        {
            if (value is { } seconds && HasFreeTextAutoHide) Change(_settings with { FreeTextAutoHideSeconds = (int)seconds });
        }
    }

    public bool CanAdd => Messages.Count < QuickMessageSettings.MaxMessages;
    public bool CanShowFreeText => !string.IsNullOrWhiteSpace(FreeText);
    public bool IsOnScreen => IsShown;

    public string Status
    {
        get
        {
            if (!IsShown) return "Rien à l'écran";

            var text = Format().ReplaceLineEndings(" ");
            if (Delay() is not { } delay) return $"À l'écran : {text}";

            var left = delay - (Now() - _shownAt);
            return $"À l'écran : {text} · masqué dans {Math.Max(1, (int)Math.Ceiling(left.TotalSeconds))} s";
        }
    }

    public override bool IsShown => _shown && !string.IsNullOrWhiteSpace(Format());

    public override string Format() => Current() is { } message ? message.Text : _typedText;

    public override TimeSpan? RefreshInterval => IsShown && Delay() != null ? Refresh : null;

    protected internal override void Advance()
    {
        if (!IsShown || Delay() is not { } delay) return;

        if (Now() - _shownAt >= delay)
        {
            _shown = false;
            Moved();
            return;
        }

        // The countdown in the dock.
        OnPropertyChanged(nameof(Status));
    }

    public override JsonObject SaveSettings() => _settings.ToJson();

    public override JsonObject? SaveState() => _messageId == null && _typedText.Length == 0 && !_shown
        ? null
        : new JsonObject { ["message"] = _messageId?.ToString(), ["text"] = _typedText, ["shown"] = _shown };

    public override void RestoreState(JsonObject state)
    {
        _shown = state["shown"]?.GetValue<bool>() ?? false;
        _typedText = state["text"]?.GetValue<string>() ?? "";
        if (state["message"]?.GetValue<string>() is { } message && Guid.TryParse(message, out var id) && Find(id) != null)
        {
            _messageId = id;
        }

        // Shown again after a restart, the auto-hide delay starts over.
        _shownAt = Now();
        RefreshItems();
    }

    [RelayCommand]
    private void ShowFreeText()
    {
        var text = FreeText.Trim();
        if (text.Length == 0) return;

        // Left in the field: a typo is fixed and shown again in one click.
        _messageId = null;
        _typedText = text;
        Show();
    }

    [RelayCommand]
    private void Hide()
    {
        if (!_shown) return;

        _shown = false;
        Moved();
    }

    [RelayCommand]
    private void Add()
    {
        var text = NewMessage.Trim();
        if (text.Length == 0 || !CanAdd) return;

        Messages.Add(new QuickMessageViewModel(this, new QuickMessage { Text = text }));
        NewMessage = "";
        CommitMessages();
    }

    /// <summary>Shows this message, or hides it if it is the one on screen.</summary>
    internal void Toggle(QuickMessageViewModel item)
    {
        if (IsShown && _messageId == item.Id)
        {
            Hide();
            return;
        }

        if (string.IsNullOrWhiteSpace(item.Message.Text)) return;
        _messageId = item.Id;
        Show();
    }

    internal void Move(QuickMessageViewModel item, int offset)
    {
        var from = Messages.IndexOf(item);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= Messages.Count) return;

        Messages.Move(from, to);
        CommitMessages();
    }

    internal void Remove(QuickMessageViewModel item)
    {
        var index = Messages.IndexOf(item);
        if (index < 0) return;

        // The message on screen goes away with it; its text stays in the source, hidden.
        var wasCurrent = item.Id == _messageId;
        if (wasCurrent)
        {
            _typedText = item.Message.Text;
            _messageId = null;
            _shown = false;
        }

        Messages.RemoveAt(index);
        CommitMessages();
        if (wasCurrent) Moved();
    }

    internal void Edit(QuickMessageViewModel item, QuickMessage message)
    {
        item.Message = message;
        CommitMessages();
    }

    private void Show()
    {
        _shown = true;
        _shownAt = Now();
        Moved();
    }

    // The delay of what is on screen: the prepared message's own, or the typed text's.
    private TimeSpan? Delay()
    {
        var seconds = _messageId != null ? Current()?.AutoHideSeconds : _settings.FreeTextAutoHideSeconds;
        return seconds is { } value ? TimeSpan.FromSeconds(value) : null;
    }

    private void CommitMessages() => Change(_settings with { Messages = Messages.Select(item => item.Message).ToList() });

    private void Change(QuickMessageSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        _settings = settings;
        for (var index = 0; index < Messages.Count; index++) Messages[index].Message = settings.Messages[index];

        foreach (var name in SettingProperties) OnPropertyChanged(name);
        RefreshItems();
        CommitSettings();
    }

    // What is on screen changed: the dock shows it, and it is kept for the next launch.
    private void Moved()
    {
        RefreshItems();
        CommitState();
    }

    private QuickMessage? Current() => _messageId is { } id ? Find(id) : null;

    private QuickMessage? Find(Guid id) => _settings.Messages.FirstOrDefault(message => message.Id == id);

    private TimeSpan Now() => Time.GetElapsedTime(_origin);

    private void RefreshItems()
    {
        for (var index = 0; index < Messages.Count; index++)
        {
            var item = Messages[index];
            item.Refresh(IsShown && item.Id == _messageId, index == 0, index == Messages.Count - 1);
        }

        foreach (var name in DisplayProperties) OnPropertyChanged(name);
    }
}

/// <summary>One prepared message as the dock edits it.</summary>
public sealed partial class QuickMessageViewModel(QuickMessageSourceViewModel owner, QuickMessage message) : ObservableObject
{
    private QuickMessage _message = message;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleLabel), nameof(ToggleTip))]
    private bool _isOnScreen;

    [ObservableProperty] private bool _canMoveUp;
    [ObservableProperty] private bool _canMoveDown;

    internal QuickMessage Message
    {
        get => _message;
        set
        {
            if (_message == value) return;
            _message = value;
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(AutoHideSeconds));
            OnPropertyChanged(nameof(CanShow));
        }
    }

    public Guid Id => _message.Id;

    public string Text
    {
        get => _message.Text;
        set => owner.Edit(this, _message with { Text = value ?? "" });
    }

    // Emptied, the message stays on screen until hidden.
    public decimal? AutoHideSeconds
    {
        get => _message.AutoHideSeconds;
        set => owner.Edit(this, _message with { AutoHideSeconds = value is { } seconds ? (int)seconds : null });
    }

    public bool CanShow => IsOnScreen || !string.IsNullOrWhiteSpace(_message.Text);
    public string ToggleLabel => IsOnScreen ? "■" : "▶";
    public string ToggleTip => IsOnScreen ? "Masquer" : "Afficher";

    internal void Refresh(bool isOnScreen, bool isFirst, bool isLast)
    {
        IsOnScreen = isOnScreen;
        CanMoveUp = !isFirst;
        CanMoveDown = !isLast;
        OnPropertyChanged(nameof(CanShow));
    }

    [RelayCommand]
    private void Toggle() => owner.Toggle(this);

    [RelayCommand]
    private void MoveUp() => owner.Move(this, -1);

    [RelayCommand]
    private void MoveDown() => owner.Move(this, 1);

    [RelayCommand]
    private void Remove() => owner.Remove(this);
}
