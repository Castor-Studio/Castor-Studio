using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;

namespace CastorApplication.Models.Export;

// Version 1 only grows by optional fields: a file written before them still reads, and a
// field missing from it keeps the engine's default.
public sealed class SceneCollectionExport
{
    public int Version { get; set; } = 1;
    public List<SceneExport> Scenes { get; set; } = new();
}

public sealed class SceneExport
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#5b8def";

    // Canvas the layouts below were composed on; 0 when unknown.
    public int CanvasWidth { get; set; }
    public int CanvasHeight { get; set; }

    // From foreground to background.
    public List<SourceExport> Sources { get; set; } = new();
}

public sealed class SourceExport
{
    public string Name { get; set; } = "";
    public SourceKind Kind { get; set; }
    public string Color { get; set; } = "#5b8def";
    public bool Loop { get; set; }
    public SourceOrigin Origin { get; set; }
    public string OriginLabel { get; set; } = "";
    public string OriginPath { get; set; } = "";

    // What a hardware source captures: with OriginPath, the device id, it is enough to open the
    // device again. Null for file sources and in files written before.
    public VideoCaptureKind? VideoCaptureKind { get; set; }
    public AudioCaptureKind? AudioCaptureKind { get; set; }

    // Images only.
    public bool UnloadWhenHidden { get; set; }

    public SourceLayoutExport? Layout { get; set; }

    // Text sources only.
    public TextSourceExport? Text { get; set; }

    // Color sources only.
    public ColorSourceExport? ColorFill { get; set; }

    // Custom sources only, next to their text style in Text.
    public CustomSourceExport? Custom { get; set; }
}

// The settings are the custom source kind's own: they are carried as they are.
public sealed class CustomSourceExport
{
    public string Type { get; set; } = "";
    public JsonObject? Settings { get; set; }
}

// Defaults match TextSourceSettings: a field missing from a file keeps the default look.
public sealed class TextSourceExport
{
    public string Text { get; set; } = TextSourceSettings.DefaultText;
    public string FontFamily { get; set; } = TextSourceSettings.DefaultFontFamily;
    public int FontSize { get; set; } = TextSourceSettings.Default.FontSize;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public string Color { get; set; } = TextSourceSettings.Default.Color;
    public int Opacity { get; set; } = TextSourceSettings.Default.Opacity;
    public TextSourceAlignment Alignment { get; set; }
    public string BackgroundColor { get; set; } = TextSourceSettings.Default.BackgroundColor;
    public int BackgroundOpacity { get; set; }
    public bool Outline { get; set; }
    public int OutlineSize { get; set; } = TextSourceSettings.Default.OutlineSize;
    public string OutlineColor { get; set; } = TextSourceSettings.Default.OutlineColor;
    public bool FixedBox { get; set; }
    public int BoxWidth { get; set; } = TextSourceSettings.Default.BoxWidth;
    public int BoxHeight { get; set; } = TextSourceSettings.Default.BoxHeight;
}

public sealed class SourceLayoutExport
{
    public double X { get; set; }
    public double Y { get; set; }
    public double ScaleX { get; set; } = 1;
    public double ScaleY { get; set; } = 1;
    public double Rotation { get; set; }
    public int CropLeft { get; set; }
    public int CropTop { get; set; }
    public int CropRight { get; set; }
    public int CropBottom { get; set; }
    public double Zoom { get; set; } = SourceZoom.MinFactor;
    public double ZoomCenterX { get; set; } = 0.5;
    public double ZoomCenterY { get; set; } = 0.5;
}

// Defaults match ColorSourceSettings: a field missing from a file keeps the default.
public sealed class ColorSourceExport
{
    public string Color { get; set; } = ColorSourceSettings.DefaultColor;
    public int Opacity { get; set; } = ColorSourceSettings.Default.Opacity;
    public int Width { get; set; } = ColorSourceSettings.Default.Width;
    public int Height { get; set; } = ColorSourceSettings.Default.Height;
}
