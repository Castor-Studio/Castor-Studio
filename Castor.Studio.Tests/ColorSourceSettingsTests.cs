using CastorApplication.Models.Studio;

namespace Castor.Studio.Tests;

public sealed class ColorSourceSettingsTests
{
    [Theory]
    [InlineData("#1f2937", "#1F2937")]
    [InlineData("1F2937", "#1F2937")]
    [InlineData(" #0f0 ", "#00FF00")]
    public void Colors_are_read_in_every_usual_form(string typed, string expected)
    {
        Assert.True(ColorSourceSettings.TryNormalizeColor(typed, out var color));
        Assert.Equal(expected, color);
    }

    [Theory]
    [InlineData("")]
    [InlineData("#12")]
    [InlineData("#GGGGGG")]
    [InlineData("#1F29371")]
    public void Anything_else_is_not_a_color(string typed) =>
        Assert.False(ColorSourceSettings.TryNormalizeColor(typed, out _));

    [Fact]
    public void Libobs_gets_the_color_as_alpha_blue_green_red()
    {
        Assert.Equal(0xFF0080FFL, new ColorSourceSettings { Color = "#FF8000" }.ToObsColor());
        Assert.Equal(0x800080FFL, new ColorSourceSettings { Color = "#FF8000", Opacity = 50 }.ToObsColor());
        Assert.Equal(0x000080FFL, new ColorSourceSettings { Color = "#FF8000", Opacity = 0 }.ToObsColor());
    }

    [Fact]
    public void Values_from_a_file_are_brought_back_into_range()
    {
        var read = new ColorSourceSettings { Color = "pas une couleur", Opacity = 140, Width = 0, Height = 99999 }.Normalized();

        Assert.Equal(ColorSourceSettings.DefaultColor, read.Color);
        Assert.Equal(100, read.Opacity);
        Assert.Equal(ColorSourceSettings.MinSize, read.Width);
        Assert.Equal(ColorSourceSettings.MaxSize, read.Height);
    }

    [Fact]
    public void A_canvas_sized_color_keeps_the_canvas_size()
    {
        var fill = ColorSourceSettings.ForCanvas(2560, 1440, "#ffffff");

        Assert.Equal(new ColorSourceSettings { Color = "#FFFFFF", Width = 2560, Height = 1440 }, fill);
    }
}
