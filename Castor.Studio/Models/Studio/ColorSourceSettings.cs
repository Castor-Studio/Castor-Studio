using System.Globalization;

namespace CastorApplication.Models.Studio;

// A plain color source: what it paints and how big. The size is the source's own, before any
// scaling in the scene; a new one takes the canvas so it fills the scene.
public sealed record ColorSourceSettings
{
    public const string DefaultColor = "#000000";
    public const int MinSize = 1;
    // libobs caps a color source's size; larger values would be silently clamped by the engine.
    public const int MaxSize = 16384;

    public string Color { get; init; } = DefaultColor;
    // 0 (transparent) to 100 (opaque).
    public int Opacity { get; init; } = 100;
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;

    public static ColorSourceSettings Default { get; } = new();

    public static ColorSourceSettings ForCanvas(int width, int height, string? color = null) =>
        new ColorSourceSettings { Color = color ?? DefaultColor, Width = width, Height = height }.Normalized();

    // Anything read from a file or typed in is brought back into what the engine accepts.
    public ColorSourceSettings Normalized() => this with
    {
        Color = TryNormalizeColor(Color, out var color) ? color : DefaultColor,
        Opacity = Math.Clamp(Opacity, 0, 100),
        Width = Math.Clamp(Width, MinSize, MaxSize),
        Height = Math.Clamp(Height, MinSize, MaxSize)
    };

    // "#RGB" or "#RRGGBB", with or without "#", any case; given back as "#RRGGBB" in upper case.
    public static bool TryNormalizeColor(string? value, out string color)
    {
        color = DefaultColor;
        var hex = (value ?? "").Trim().TrimStart('#');
        if (hex.Length == 3) hex = string.Concat(hex.Select(digit => $"{digit}{digit}"));
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _))
            return false;

        color = "#" + hex.ToUpperInvariant();
        return true;
    }

    // libobs reads colors as 0xAABBGGRR.
    public long ToObsColor()
    {
        var settings = Normalized();
        var rgb = int.Parse(settings.Color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        long red = (rgb >> 16) & 0xFF, green = (rgb >> 8) & 0xFF, blue = rgb & 0xFF;
        var alpha = (long)Math.Round(settings.Opacity * 255 / 100.0);
        return (alpha << 24) | (blue << 16) | (green << 8) | red;
    }
}
