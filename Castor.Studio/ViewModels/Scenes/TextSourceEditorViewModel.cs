using System.ComponentModel;
using CastorApplication.Models.Studio;
using CastorApplication.Services;
using CastorApplication.Services.Studio;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.Scenes;

/// <summary>
/// Edits one text source in place. Every change is sent to the engine at once, so the preview
/// follows the typing; the source only keeps what the engine accepted.
/// </summary>
public partial class TextSourceEditorViewModel : ViewModelBase
{
    private const string InvalidColorMessage = "Couleur invalide : saisissez-la sous la forme #RRGGBB.";

    private static readonly HashSet<string> SettingProperties =
    [
        nameof(Text), nameof(FontFamily), nameof(FontSize), nameof(Bold), nameof(Italic),
        nameof(Color), nameof(Opacity), nameof(AlignmentIndex), nameof(BackgroundColor),
        nameof(BackgroundOpacity), nameof(Outline), nameof(OutlineSize), nameof(OutlineColor),
        nameof(FixedBox), nameof(BoxWidth), nameof(BoxHeight)
    ];

    private readonly ISourceRuntime _runtime;
    private readonly Guid _sceneId;
    private readonly bool _isFontInstalled;

    [ObservableProperty] private string _text;
    [ObservableProperty] private string _fontFamily;
    [ObservableProperty] private decimal? _fontSize;
    [ObservableProperty] private bool _bold;
    [ObservableProperty] private bool _italic;
    [ObservableProperty] private string _color;
    [ObservableProperty] private double _opacity;
    [ObservableProperty] private int _alignmentIndex;
    [ObservableProperty] private string _backgroundColor;
    [ObservableProperty] private double _backgroundOpacity;
    [ObservableProperty] private bool _outline;
    [ObservableProperty] private decimal? _outlineSize;
    [ObservableProperty] private string _outlineColor;
    [ObservableProperty] private bool _fixedBox;
    [ObservableProperty] private decimal? _boxWidth;
    [ObservableProperty] private decimal? _boxHeight;
    [ObservableProperty] private string _error = "";

    public SourceItemViewModel Source { get; }
    public IReadOnlyList<string> FontFamilies { get; }

    // A custom source computes its own text: only its look is edited here.
    public bool CanEditContent => !Source.IsCustomSource;

    public static IReadOnlyList<string> ColorPalette { get; } =
    [
        "#FFFFFF", "#000000", "#8888A0", "#F87171", "#FB923C", "#FBBF24", "#34D399", "#5B8DEF", "#A78BFA"
    ];

    public IReadOnlyList<string> AlignmentOptions { get; } = ["Gauche", "Centre", "Droite"];

    public int MinFontSize => TextSourceSettings.MinFontSize;
    public int MaxFontSize => TextSourceSettings.MaxFontSize;
    public int MaxOutlineSize => TextSourceSettings.MaxOutlineSize;
    public int MinBoxSize => TextSourceSettings.MinBoxSize;
    public int MaxBoxSize => TextSourceSettings.MaxBoxSize;

    // The saved font is not on this machine: the engine draws a replacement, the editor says so.
    public bool IsFontMissing => !_isFontInstalled && FontFamily == Saved.FontFamily && FontFamilies.Count > 0;

    private TextSourceSettings Saved => Source.TextSettings ?? TextSourceSettings.Default;

    internal TextSourceEditorViewModel(ISourceRuntime runtime, Guid sceneId, SourceItemViewModel source, IFontCatalog? fonts)
    {
        _runtime = runtime;
        _sceneId = sceneId;
        Source = source;

        var settings = Saved.Normalized();
        _isFontInstalled = fonts?.IsInstalled(settings.FontFamily) ?? true;
        var families = fonts?.Families ?? [];
        // A saved font missing from the list is still offered, so the selection shows what the
        // source asks for instead of a blank box.
        FontFamilies = families.Contains(settings.FontFamily, StringComparer.OrdinalIgnoreCase)
            ? families
            : [settings.FontFamily, .. families];

        _text = settings.Text;
        _fontFamily = FontFamilies.FirstOrDefault(family =>
            string.Equals(family, settings.FontFamily, StringComparison.OrdinalIgnoreCase)) ?? settings.FontFamily;
        _fontSize = settings.FontSize;
        _bold = settings.Bold;
        _italic = settings.Italic;
        _color = settings.Color;
        _opacity = settings.Opacity;
        _alignmentIndex = (int)settings.Alignment;
        _backgroundColor = settings.BackgroundColor;
        _backgroundOpacity = settings.BackgroundOpacity;
        _outline = settings.Outline;
        _outlineSize = settings.OutlineSize;
        _outlineColor = settings.OutlineColor;
        _fixedBox = settings.FixedBox;
        _boxWidth = settings.BoxWidth;
        _boxHeight = settings.BoxHeight;
    }

    [RelayCommand]
    private void SetColor(string color) => Color = color;

    [RelayCommand]
    private void SetBackgroundColor(string color) => BackgroundColor = color;

    [RelayCommand]
    private void SetOutlineColor(string color) => OutlineColor = color;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName == nameof(FontFamily)) OnPropertyChanged(nameof(IsFontMissing));
        if (e.PropertyName != null && SettingProperties.Contains(e.PropertyName)) Apply();
    }

    private void Apply()
    {
        // A color being typed is not sent until it reads as one: the source keeps the last valid look.
        if (!HexColor.IsValid(Color) || !HexColor.IsValid(BackgroundColor) || !HexColor.IsValid(OutlineColor))
        {
            Error = InvalidColorMessage;
            return;
        }

        var settings = Build();
        if (settings == Saved with { Text = settings.Text } && (!CanEditContent || settings.Text == Saved.Text))
        {
            Error = "";
            return;
        }

        var result = _runtime.UpdateTextSource(_sceneId, Source.Id, settings);
        if (!result.IsSuccess)
        {
            Error = result.Message;
            return;
        }

        Error = "";
        // A custom source keeps its saved placeholder: the text it shows is computed, not saved.
        Source.TextSettings = CanEditContent ? settings : settings with { Text = Saved.Text };
    }

    // An emptied number field keeps the last accepted value rather than falling to a minimum.
    internal TextSourceSettings Build() => new TextSourceSettings
    {
        // A custom source is restyled around what it shows now.
        Text = CanEditContent ? Text : Source.LiveText ?? Saved.Text,
        FontFamily = FontFamily,
        FontSize = FontSize is { } size ? (int)size : Saved.FontSize,
        Bold = Bold,
        Italic = Italic,
        Color = Color,
        Opacity = (int)Math.Round(Opacity),
        Alignment = (TextSourceAlignment)AlignmentIndex,
        BackgroundColor = BackgroundColor,
        BackgroundOpacity = (int)Math.Round(BackgroundOpacity),
        Outline = Outline,
        OutlineSize = OutlineSize is { } outline ? (int)outline : Saved.OutlineSize,
        OutlineColor = OutlineColor,
        FixedBox = FixedBox,
        BoxWidth = BoxWidth is { } width ? (int)width : Saved.BoxWidth,
        BoxHeight = BoxHeight is { } height ? (int)height : Saved.BoxHeight
    }.Normalized();
}
