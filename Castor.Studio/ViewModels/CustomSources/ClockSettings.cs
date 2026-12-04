using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CastorApplication.ViewModels.CustomSources;

public enum ClockContent
{
    Time,
    Date,
    DateAndTime
}

public enum ClockDateStyle
{
    // 04/12/2026
    Short,

    // vendredi 4 décembre 2026
    Long
}

/// <summary>What a clock shows, saved with its scene.</summary>
public sealed record ClockSettings
{
    // Empty: the computer's own time zone, whichever it is when the scene is opened.
    public string TimeZoneId { get; init; } = "";

    public ClockContent Content { get; init; } = ClockContent.Time;
    public bool Use24Hour { get; init; } = true;
    public bool ShowSeconds { get; init; } = true;
    public ClockDateStyle DateStyle { get; init; } = ClockDateStyle.Long;
    public string Prefix { get; init; } = "";
    public string Suffix { get; init; } = "";

    public static ClockSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public ClockSettings Normalized() => this with
    {
        TimeZoneId = TimeZoneId?.Trim() ?? "",
        Content = Enum.IsDefined(Content) ? Content : ClockContent.Time,
        DateStyle = Enum.IsDefined(DateStyle) ? DateStyle : ClockDateStyle.Long,
        Prefix = Prefix ?? "",
        Suffix = Suffix ?? ""
    };

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static ClockSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<ClockSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}

/// <summary>Turns a moment into what a clock shows.</summary>
internal static class ClockText
{
    // The app speaks French: day and month names follow it, whatever language Windows is in.
    public static CultureInfo Language { get; } = CultureInfo.GetCultureInfo("fr-FR");

    public static string Format(DateTimeOffset moment, ClockSettings settings)
    {
        var date = settings.DateStyle == ClockDateStyle.Long
            ? moment.ToString(Language.DateTimeFormat.LongDatePattern, Language)
            : moment.ToString(Language.DateTimeFormat.ShortDatePattern, Language);
        var time = Time(moment, settings);

        var text = settings.Content switch
        {
            ClockContent.Date => date,
            ClockContent.DateAndTime => $"{date} {time}",
            _ => time
        };
        return settings.Prefix + text + settings.Suffix;
    }

    private static string Time(DateTimeOffset moment, ClockSettings settings)
    {
        var seconds = settings.ShowSeconds ? ":ss" : "";
        if (settings.Use24Hour) return moment.ToString("HH:mm" + seconds, Language);

        // French has no morning and afternoon marks of its own: the English ones are the usual.
        var marks = Language.DateTimeFormat;
        var mark = moment.Hour < 12
            ? marks.AMDesignator is { Length: > 0 } am ? am : "AM"
            : marks.PMDesignator is { Length: > 0 } pm ? pm : "PM";
        return moment.ToString("h:mm" + seconds, Language) + " " + mark;
    }
}
