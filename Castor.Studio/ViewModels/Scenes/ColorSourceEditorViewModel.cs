using CastorApplication.Models.Studio;
using CastorApplication.Services.Studio;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.Scenes;

// One swatch of the color pickers: the add-source dialog and the editor offer the same ones.
public sealed record ColorSwatch(string Color, string Name);

// Edits a color source in place. Every change goes to the engine as it is made: there is no
// "apply" step, and a refused change leaves the source on the last color the engine accepted.
public sealed partial class ColorSourceEditorViewModel : ViewModelBase
{
    public static IReadOnlyList<ColorSwatch> Swatches { get; } =
    [
        new("#000000", "Noir"),
        new("#FFFFFF", "Blanc"),
        new("#1F2937", "Ardoise"),
        new("#2563EB", "Bleu"),
        new("#16A34A", "Vert"),
        new("#00B140", "Vert incrustation"),
        new("#DC2626", "Rouge"),
        new("#F59E0B", "Ambre"),
        new("#7C3AED", "Violet")
    ];

    private readonly ISourceRuntime _runtime;
    private readonly Guid _sceneId;
    private readonly int _canvasWidth;
    private readonly int _canvasHeight;
    // Set while several fields change as one: they are sent together, once.
    private bool _batching;

    public SourceItemViewModel Source { get; }

    [ObservableProperty] private string _color;
    [ObservableProperty] private double _opacity;
    [ObservableProperty] private decimal? _width;
    [ObservableProperty] private decimal? _height;
    [ObservableProperty] private string _error = "";

    public decimal MinSize => ColorSourceSettings.MinSize;
    public decimal MaxSize => ColorSourceSettings.MaxSize;
    public string CanvasLabel => $"{_canvasWidth} × {_canvasHeight}";

    // The color as the preview square shows it: the last valid one while a value is typed.
    public string PreviewColor => ColorSourceSettings.TryNormalizeColor(Color, out var color)
        ? color
        : (Source.ColorFillSettings ?? ColorSourceSettings.Default).Color;

    internal ColorSourceEditorViewModel(
        ISourceRuntime runtime,
        Guid sceneId,
        SourceItemViewModel source,
        int canvasWidth,
        int canvasHeight)
    {
        _runtime = runtime;
        _sceneId = sceneId;
        _canvasWidth = canvasWidth;
        _canvasHeight = canvasHeight;
        Source = source;

        var settings = (source.ColorFillSettings ?? ColorSourceSettings.ForCanvas(canvasWidth, canvasHeight)).Normalized();
        _color = settings.Color;
        _opacity = settings.Opacity;
        _width = settings.Width;
        _height = settings.Height;
    }

    [RelayCommand]
    private void SetColor(string color) => Color = color;

    // Back to the canvas size, so the color covers the scene again.
    [RelayCommand]
    private void FillCanvas()
    {
        _batching = true;
        Width = _canvasWidth;
        Height = _canvasHeight;
        _batching = false;
        Apply();
    }

    partial void OnColorChanged(string value)
    {
        OnPropertyChanged(nameof(PreviewColor));
        Apply();
    }

    partial void OnOpacityChanged(double value) => Apply();
    partial void OnWidthChanged(decimal? value) => Apply();
    partial void OnHeightChanged(decimal? value) => Apply();

    private void Apply()
    {
        if (_batching) return;

        // A color being typed is not sent until it reads as one.
        if (!ColorSourceSettings.TryNormalizeColor(Color, out var color))
        {
            Error = "Couleur attendue au format #RRGGBB, par exemple #1F2937.";
            return;
        }

        // An emptied size field is not a size: the source keeps its own until one is typed.
        if (Width is not { } width || Height is not { } height)
        {
            Error = "Indiquez une largeur et une hauteur.";
            return;
        }

        var settings = new ColorSourceSettings
        {
            Color = color,
            Opacity = (int)Math.Round(Opacity),
            Width = (int)width,
            Height = (int)height
        }.Normalized();
        if (settings == Source.ColorFillSettings)
        {
            Error = "";
            return;
        }

        var result = _runtime.UpdateColorSource(_sceneId, Source.Id, settings);
        if (!result.IsSuccess)
        {
            Error = result.Message;
            return;
        }

        // libobs applies the change on its next frame; the preview's regular read of the
        // composition then gives the frame its new size.
        Source.ColorFillSettings = settings;
        Error = "";
    }
}
