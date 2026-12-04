using System.Globalization;

namespace CastorApplication.Models.Studio;

public enum TextSourceAlignment
{
    Left = 0,
    Center = 1,
    Right = 2
}

/// <summary>
/// What a text source shows and how it is drawn. Colors are written "#RRGGBB" and opacities go
/// from 0 to 100, as the operator reads them; turning them into engine values is the runtime's job.
/// </summary>
public sealed record TextSourceSettings
{
    public const string DefaultText = "Nouveau texte";
    public const string DefaultFontFamily = "Arial";
    public const int MinFontSize = 8;
    public const int MaxFontSize = 1024;
    public const int MaxOutlineSize = 20;
    public const int MinBoxSize = 16;
    public const int MaxBoxSize = 8192;

    public string Text { get; init; } = DefaultText;
    public string FontFamily { get; init; } = DefaultFontFamily;
    public int FontSize { get; init; } = 96;
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public string Color { get; init; } = "#FFFFFF";
    public int Opacity { get; init; } = 100;
    public TextSourceAlignment Alignment { get; init; } = TextSourceAlignment.Left;
    public string BackgroundColor { get; init; } = "#000000";
    public int BackgroundOpacity { get; init; }
    public bool Outline { get; init; }
    public int OutlineSize { get; init; } = 4;
    public string OutlineColor { get; init; } = "#000000";

    // A fixed box gives the source a set size and wraps the text inside it. Without one the
    // source takes the size of its text.
    public bool FixedBox { get; init; }
    public int BoxWidth { get; init; } = 800;
    public int BoxHeight { get; init; } = 200;

    public static TextSourceSettings Default { get; } = new();

    /// <summary>
    /// The same settings with every value brought back into what the engine accepts, so an edited
    /// or older file can neither ask for a negative size nor carry an unreadable color.
    /// </summary>
    public TextSourceSettings Normalized() => this with
    {
        Text = Text ?? "",
        FontFamily = string.IsNullOrWhiteSpace(FontFamily) ? DefaultFontFamily : FontFamily.Trim(),
        FontSize = Math.Clamp(FontSize, MinFontSize, MaxFontSize),
        Color = HexColor.Normalize(Color, Default.Color),
        Opacity = Math.Clamp(Opacity, 0, 100),
        Alignment = Enum.IsDefined(Alignment) ? Alignment : TextSourceAlignment.Left,
        BackgroundColor = HexColor.Normalize(BackgroundColor, Default.BackgroundColor),
        BackgroundOpacity = Math.Clamp(BackgroundOpacity, 0, 100),
        OutlineSize = Math.Clamp(OutlineSize, 1, MaxOutlineSize),
        OutlineColor = HexColor.Normalize(OutlineColor, Default.OutlineColor),
        BoxWidth = Math.Clamp(BoxWidth, MinBoxSize, MaxBoxSize),
        BoxHeight = Math.Clamp(BoxHeight, MinBoxSize, MaxBoxSize)
    };
}

/// <summary>"#RRGGBB" colors, the only form the interface reads and writes.</summary>
public static class HexColor
{
    public static bool TryParse(string? value, out byte red, out byte green, out byte blue)
    {
        red = green = blue = 0;
        var hex = value?.Trim().TrimStart('#') ?? "";
        if (hex.Length != 6 ||
            !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return false;

        red = (byte)(rgb >> 16);
        green = (byte)(rgb >> 8);
        blue = (byte)rgb;
        return true;
    }

    public static bool IsValid(string? value) => TryParse(value, out _, out _, out _);

    public static string Normalize(string? value, string fallback) =>
        TryParse(value, out var red, out var green, out var blue)
            ? $"#{red:X2}{green:X2}{blue:X2}"
            : fallback;
}
