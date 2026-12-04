using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// Who is speaking: a name and a role, picked among presets prepared for the event and shown or
/// hidden in one click. The presets, the template and the auto-hide are part of the scene; which
/// preset is selected and whether it is on screen are live state, so they survive a restart
/// without the scenes ever looking modified.
/// </summary>
/// <remarks>
/// Showing and hiding go through the scene item's visibility (<see cref="IsShown"/>), never by
/// emptying the text: a banner the operator placed behind it can be grouped with it, and the text
/// is ready the moment it shows.
/// </remarks>
public sealed partial class LowerThirdSourceViewModel : CustomSourceViewModel
{
    public const string Key = "lowerThird";

    public static CustomSourceType Kind { get; } = new(
        Key, "Intervenants", SourceIcons.LowerThird,
        "Le nom et la fonction de qui parle, affichés ou masqués en un clic",
        (type, context) => new LowerThirdSourceViewModel(type, context));

    private const string NamePlaceholder = "name";
    private const string RolePlaceholder = "role";
    private static readonly TextTemplate Placeholders = new(NamePlaceholder, RolePlaceholder);
    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(100);

    private static readonly string[] SettingProperties =
        [nameof(Template), nameof(TemplateError), nameof(HasTemplateError), nameof(HasAutoHide), nameof(AutoHideSeconds), nameof(CanAdd)];

    private static readonly string[] DisplayProperties =
        [nameof(IsOnScreen), nameof(ShowLabel), nameof(CanShow), nameof(CanMove), nameof(Status)];

    private LowerThirdSettings _settings;

    // The preset selected: on screen while shown, the next to show while hidden.
    private Guid? _currentId;
    private bool _shown;

    // When the lower third last came on screen, on the monotonic clock, for the auto-hide.
    private readonly long _origin;
    private TimeSpan _shownAt;

    // The template on stream: the last one that could be shown.
    private string _shownTemplate;
    private string _templateError = "";

    [ObservableProperty] private string _newName = "";
    [ObservableProperty] private string _newRole = "";

    // What the last import or export did, for the dock.
    [ObservableProperty] private string _csvMessage = "";
    [ObservableProperty] private bool _csvFailed;

    private LowerThirdSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = LowerThirdSettings.FromJson(context.Settings);
        _origin = Time.GetTimestamp();
        foreach (var preset in _settings.Presets) Presets.Add(new LowerThirdPresetViewModel(this, preset));
        _currentId = _settings.Presets.FirstOrDefault()?.Id;
        _shownTemplate = "{" + NamePlaceholder + "}";
        CheckTemplate();
        RefreshItems();
    }

    public LowerThirdSettings Settings => _settings;

    /// <summary>The presets the dock edits, in order.</summary>
    public ObservableCollection<LowerThirdPresetViewModel> Presets { get; } = [];

    public string Template
    {
        get => _settings.Template;
        set => Change(_settings with { Template = value ?? "" });
    }

    public string TemplateError => _templateError;
    public bool HasTemplateError => _templateError.Length > 0;

    public bool HasAutoHide
    {
        get => _settings.AutoHideSeconds != null;
        set
        {
            if (value == HasAutoHide) return;
            Change(_settings with { AutoHideSeconds = value ? 8 : null });
        }
    }

    // Null is a half-typed value, not a delay.
    public decimal? AutoHideSeconds
    {
        get => _settings.AutoHideSeconds;
        set
        {
            if (value is { } seconds && HasAutoHide) Change(_settings with { AutoHideSeconds = (int)seconds });
        }
    }

    public bool IsOnScreen => IsShown;
    public string ShowLabel => IsShown ? "Masquer" : "Afficher";
    public bool CanShow => Current() != null;
    public bool CanMove => Presets.Count > 1;
    public bool CanAdd => Presets.Count < LowerThirdSettings.MaxPresets;

    public string Status
    {
        get
        {
            if (Current() is not { } preset) return "Aucun intervenant : ajoutez-en un ou importez une liste.";

            var name = preset.Name.Length > 0 ? preset.Name : "(sans nom)";
            if (!IsShown) return $"Masqué · prêt : {name}";
            if (_settings.AutoHideSeconds is not { } delay) return $"À l'écran : {name}";

            var left = TimeSpan.FromSeconds(delay) - (Now() - _shownAt);
            return $"À l'écran : {name} · masqué dans {Math.Max(1, (int)Math.Ceiling(left.TotalSeconds))} s";
        }
    }

    public override bool IsShown => _shown && Current() != null;

    public override string Format()
    {
        var template = _templateError.Length == 0 ? _settings.Template : _shownTemplate;
        // An empty role leaves no blank line under the name.
        return Placeholders.Render(template, Placeholder, out _)?.TrimEnd() ?? "";
    }

    private string? Placeholder(string name)
    {
        var preset = Current();
        return name == NamePlaceholder ? preset?.Name ?? "" : preset?.Role ?? "";
    }

    public override TimeSpan? RefreshInterval => IsShown && _settings.AutoHideSeconds != null ? Refresh : null;

    protected internal override void Advance()
    {
        if (!IsShown || _settings.AutoHideSeconds is not { } delay) return;

        if (Now() - _shownAt >= TimeSpan.FromSeconds(delay))
        {
            _shown = false;
            Moved();
            return;
        }

        // The countdown in the dock.
        OnPropertyChanged(nameof(Status));
    }

    public override JsonObject SaveSettings() => _settings.ToJson();

    public override JsonObject? SaveState() => _currentId == null && !_shown
        ? null
        : new JsonObject { ["current"] = _currentId?.ToString(), ["shown"] = _shown };

    public override void RestoreState(JsonObject state)
    {
        _shown = state["shown"]?.GetValue<bool>() ?? false;
        if (state["current"]?.GetValue<string>() is { } current && Guid.TryParse(current, out var id) && Find(id) != null)
        {
            _currentId = id;
        }

        // Shown again after a restart, the auto-hide delay starts over.
        _shownAt = Now();
        RefreshItems();
    }

    [RelayCommand]
    private void ToggleShow()
    {
        if (Current() == null) return;

        _shown = !_shown;
        if (_shown) _shownAt = Now();
        Moved();
    }

    [RelayCommand]
    private void Next() => Step(1);

    [RelayCommand]
    private void Previous() => Step(-1);

    [RelayCommand]
    private void Add()
    {
        var name = NewName.Trim();
        var role = NewRole.Trim();
        if (name.Length == 0 && role.Length == 0 || !CanAdd) return;

        var preset = new LowerThirdPresetViewModel(this, new LowerThirdPreset { Name = name, Role = role });
        Presets.Add(preset);
        NewName = "";
        NewRole = "";
        CommitPresets();

        // The first one added is ready to show.
        if (_currentId == null)
        {
            _currentId = preset.Id;
            Moved();
        }
    }

    /// <summary>The presets as a CSV file's text.</summary>
    public string ExportCsv() => LowerThirdCsv.Write(_settings.Presets);

    internal void ReportExport(string fileName, string? failure)
    {
        CsvFailed = failure != null;
        CsvMessage = failure == null
            ? $"{_settings.Presets.Count} intervenant(s) exporté(s) dans {fileName}."
            : $"Export impossible : {failure}";
    }

    /// <summary>
    /// Replaces the presets with a CSV file's, in its order. The lower third hides, since the
    /// person on screen may no longer be in the list; the first of the new list is selected.
    /// </summary>
    public bool ImportCsv(string text, string fileName)
    {
        if (LowerThirdCsv.Read(text, out var error) is not { } presets)
        {
            CsvFailed = true;
            CsvMessage = $"Import impossible : {error}";
            return false;
        }

        Presets.Clear();
        foreach (var preset in presets) Presets.Add(new LowerThirdPresetViewModel(this, preset));
        CommitPresets();

        _currentId = _settings.Presets.FirstOrDefault()?.Id;
        _shown = false;
        Moved();

        CsvFailed = false;
        CsvMessage = $"{presets.Count} intervenant(s) importé(s) depuis {fileName}.";
        return true;
    }

    internal void ReportImportFailure(string failure)
    {
        CsvFailed = true;
        CsvMessage = $"Import impossible : {failure}";
    }

    internal void ShowNow(LowerThirdPresetViewModel item)
    {
        _currentId = item.Id;
        _shown = true;
        _shownAt = Now();
        Moved();
    }

    internal void Move(LowerThirdPresetViewModel item, int offset)
    {
        var from = Presets.IndexOf(item);
        var to = from + offset;
        if (from < 0 || to < 0 || to >= Presets.Count) return;

        Presets.Move(from, to);
        CommitPresets();
    }

    internal void Remove(LowerThirdPresetViewModel item)
    {
        var index = Presets.IndexOf(item);
        if (index < 0) return;

        // The person on screen is not replaced live by someone else: the lower third hides, and
        // the next one is selected, ready.
        var wasCurrent = item.Id == _currentId;
        Presets.RemoveAt(index);
        CommitPresets();

        if (!wasCurrent) return;
        _currentId = Presets.Count == 0 ? null : Presets[Math.Min(index, Presets.Count - 1)].Id;
        _shown = false;
        Moved();
    }

    internal void Edit(LowerThirdPresetViewModel item, LowerThirdPreset preset)
    {
        item.Preset = preset;
        CommitPresets();
    }

    // Next or previous in the list, around it. On screen, the switch shows at once and the
    // auto-hide delay starts over; hidden, it only changes who shows next.
    private void Step(int direction)
    {
        var list = _settings.Presets;
        if (list.Count == 0) return;

        var index = list.ToList().FindIndex(preset => preset.Id == _currentId);
        var next = index < 0 ? 0 : ((index + direction) % list.Count + list.Count) % list.Count;
        _currentId = list[next].Id;
        if (_shown) _shownAt = Now();
        Moved();
    }

    private void CommitPresets() => Change(_settings with { Presets = Presets.Select(item => item.Preset).ToList() });

    private void Change(LowerThirdSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        _settings = settings;
        for (var index = 0; index < Presets.Count; index++) Presets[index].Preset = settings.Presets[index];

        CheckTemplate();
        foreach (var name in SettingProperties) OnPropertyChanged(name);
        RefreshItems();
        CommitSettings();
    }

    private void CheckTemplate()
    {
        _templateError = Placeholders.Render(_settings.Template, Placeholder, out var error) == null ? error : "";
        if (_templateError.Length == 0) _shownTemplate = _settings.Template;
    }

    // What is selected or on screen moved: the dock shows it, and it is kept for the next launch.
    private void Moved()
    {
        RefreshItems();
        CommitState();
    }

    private LowerThirdPreset? Current() => _currentId is { } id ? Find(id) : null;

    private LowerThirdPreset? Find(Guid id) => _settings.Presets.FirstOrDefault(preset => preset.Id == id);

    private TimeSpan Now() => Time.GetElapsedTime(_origin);

    private void RefreshItems()
    {
        for (var index = 0; index < Presets.Count; index++)
        {
            var item = Presets[index];
            item.Refresh(item.Id == _currentId, item.Id == _currentId && IsShown, index == 0, index == Presets.Count - 1);
        }

        foreach (var name in DisplayProperties) OnPropertyChanged(name);
    }
}

/// <summary>One preset as the lower third's dock edits it.</summary>
public sealed partial class LowerThirdPresetViewModel(LowerThirdSourceViewModel owner, LowerThirdPreset preset) : ObservableObject
{
    private LowerThirdPreset _preset = preset;

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isOnScreen;
    [ObservableProperty] private bool _canMoveUp;
    [ObservableProperty] private bool _canMoveDown;

    internal LowerThirdPreset Preset
    {
        get => _preset;
        set
        {
            if (_preset == value) return;
            _preset = value;
            OnPropertyChanged(nameof(Name));
            OnPropertyChanged(nameof(Role));
        }
    }

    public Guid Id => _preset.Id;

    public string Name
    {
        get => _preset.Name;
        set => owner.Edit(this, _preset with { Name = value ?? "" });
    }

    public string Role
    {
        get => _preset.Role;
        set => owner.Edit(this, _preset with { Role = value ?? "" });
    }

    internal void Refresh(bool isSelected, bool isOnScreen, bool isFirst, bool isLast)
    {
        IsSelected = isSelected;
        IsOnScreen = isOnScreen;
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
