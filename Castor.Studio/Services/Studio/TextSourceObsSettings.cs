using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using LibObs;

namespace CastorApplication.Services.Studio;

/// <summary>
/// Translates <see cref="TextSourceSettings"/> into the settings of OBS's GDI+ text source
/// (<c>text_gdiplus</c>, obs-text plugin). The font is a nested object, which ObsData can only
/// receive from JSON: the whole set is therefore built as JSON, in one place.
/// </summary>
internal static class TextSourceObsSettings
{
    // Font flags libobs reads from the "font" object (OBS_FONT_BOLD, OBS_FONT_ITALIC).
    private const int FontBold = 1;
    private const int FontItalic = 2;

    public static ObsData Create(TextSourceSettings settings) =>
        ObsData.FromJson(ToJson(settings))
        ?? throw new InvalidOperationException("Réglages du texte illisibles par LibObs.");

    public static string ToJson(TextSourceSettings settings)
    {
        var text = settings.Normalized();
        var flags = (text.Bold ? FontBold : 0) | (text.Italic ? FontItalic : 0);
        return new JsonObject
        {
            ["text"] = text.Text,
            ["read_from_file"] = false,
            ["font"] = new JsonObject
            {
                ["face"] = text.FontFamily,
                ["size"] = text.FontSize,
                ["flags"] = flags,
                ["style"] = StyleName(text)
            },
            ["color"] = ToObsColor(text.Color),
            ["opacity"] = text.Opacity,
            ["gradient"] = false,
            ["align"] = text.Alignment switch
            {
                TextSourceAlignment.Center => "center",
                TextSourceAlignment.Right => "right",
                _ => "left"
            },
            ["valign"] = "top",
            ["vertical"] = false,
            ["antialiasing"] = true,
            ["bk_color"] = ToObsColor(text.BackgroundColor),
            ["bk_opacity"] = text.BackgroundOpacity,
            ["outline"] = text.Outline,
            ["outline_size"] = text.OutlineSize,
            ["outline_color"] = ToObsColor(text.OutlineColor),
            ["outline_opacity"] = 100,
            ["extents"] = text.FixedBox,
            ["extents_cx"] = text.BoxWidth,
            ["extents_cy"] = text.BoxHeight,
            ["extents_wrap"] = text.FixedBox
        }.ToJsonString();
    }

    /// <summary>
    /// libobs stores colors as 0xAABBGGRR, red in the low byte. Opacity has its own setting, so
    /// the alpha byte stays opaque.
    /// </summary>
    internal static long ToObsColor(string hex)
    {
        HexColor.TryParse(hex, out var red, out var green, out var blue);
        return 0xFF000000L | ((long)blue << 16) | ((long)green << 8) | red;
    }

    private static string StyleName(TextSourceSettings text) => (text.Bold, text.Italic) switch
    {
        (true, true) => "Bold Italic",
        (true, false) => "Bold",
        (false, true) => "Italic",
        _ => "Regular"
    };
}
