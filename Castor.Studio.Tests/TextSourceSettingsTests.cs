using System.Text.Json.Nodes;
using CastorApplication.Models.Export;
using CastorApplication.Models.Studio;
using CastorApplication.Services.Studio;

namespace Castor.Studio.Tests;

public sealed class TextSourceSettingsTests
{
    [Fact]
    public void Engine_settings_carry_the_font_as_an_object_and_colors_red_in_the_low_byte()
    {
        var settings = TextSourceSettings.Default with
        {
            Text = "Castor",
            FontFamily = "Segoe UI",
            FontSize = 72,
            Bold = true,
            Italic = true,
            Color = "#FF8000",
            Opacity = 80,
            Alignment = TextSourceAlignment.Center,
            BackgroundOpacity = 50,
            Outline = true,
            OutlineSize = 3,
            FixedBox = true,
            BoxWidth = 640,
            BoxHeight = 90
        };

        var json = JsonNode.Parse(TextSourceObsSettings.ToJson(settings))!;

        Assert.Equal("Castor", (string?)json["text"]);
        Assert.Equal("Segoe UI", (string?)json["font"]!["face"]);
        Assert.Equal(72, (int)json["font"]!["size"]!);
        Assert.Equal(3, (int)json["font"]!["flags"]!);
        // 0xAABBGGRR: #FF8000 is red 0xFF, green 0x80, blue 0x00.
        Assert.Equal(0xFF0080FFL, (long)json["color"]!);
        Assert.Equal(80, (int)json["opacity"]!);
        Assert.Equal("center", (string?)json["align"]);
        Assert.Equal(50, (int)json["bk_opacity"]!);
        Assert.True((bool)json["outline"]!);
        Assert.Equal(3, (int)json["outline_size"]!);
        Assert.True((bool)json["extents"]!);
        Assert.True((bool)json["extents_wrap"]!);
        Assert.Equal(640, (int)json["extents_cx"]!);
        Assert.Equal(90, (int)json["extents_cy"]!);
    }

    [Fact]
    public void Out_of_range_values_are_brought_back_before_reaching_the_engine()
    {
        var normalized = new TextSourceSettings
        {
            FontFamily = "  ",
            FontSize = -4,
            Color = "pas une couleur",
            Opacity = 250,
            BackgroundColor = "#abc123",
            OutlineSize = 0,
            BoxWidth = 1
        }.Normalized();

        Assert.Equal(TextSourceSettings.DefaultFontFamily, normalized.FontFamily);
        Assert.Equal(TextSourceSettings.MinFontSize, normalized.FontSize);
        Assert.Equal("#FFFFFF", normalized.Color);
        Assert.Equal(100, normalized.Opacity);
        Assert.Equal("#ABC123", normalized.BackgroundColor);
        Assert.Equal(1, normalized.OutlineSize);
        Assert.Equal(TextSourceSettings.MinBoxSize, normalized.BoxWidth);
    }

    [Fact]
    public void Text_style_survives_an_export_and_an_import()
    {
        var style = TextSourceSettings.Default with
        {
            Text = "Ligne 1\nLigne 2",
            FontFamily = "Consolas",
            Italic = true,
            Color = "#34D399",
            Alignment = TextSourceAlignment.Right,
            Outline = true,
            OutlineColor = "#123456"
        };
        var scene = new SceneDefinition
        {
            Name = "Scène",
            Sources = [new SourceDefinition { Name = "Titre", Kind = SourceKind.Text, Origin = SourceOrigin.Text, Text = style }]
        };

        var back = SceneExportMapper.FromExport(SceneExportMapper.ToExport(scene));

        var source = Assert.Single(back.Sources);
        Assert.Equal(SourceOrigin.Text, source.Origin);
        Assert.Equal(style, source.Text);
    }
}
