using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>How a lap timer is set up, saved with its scene. The run and its laps are live state.</summary>
public sealed record LapTimerSettings
{
    public const int MaxLines = 10;
    public const int MaxReferences = 999;

    // What the source shows, with {time}, {lap}, {last}, {best} and {delta} (TextTemplate).
    public string Template { get; init; } = "{time}";

    public TimerFormat Format { get; init; } = TimerFormat.MinutesSeconds;
    public bool ShowTenths { get; init; } = true;

    // How many of the last laps show on lines of their own under the template.
    public int Lines { get; init; }

    // The time each lap is compared with, lap 1 first. A lap past the list has no comparison.
    public IReadOnlyList<TimeSpan> References { get; init; } = [];

    public static LapTimerSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public LapTimerSettings Normalized() => this with
    {
        Template = Template ?? "",
        Format = Enum.IsDefined(Format) ? Format : TimerFormat.MinutesSeconds,
        Lines = Math.Clamp(Lines, 0, MaxLines),
        References = (References ?? [])
            .Take(MaxReferences)
            .Select(reference => reference < TimeSpan.Zero ? TimeSpan.Zero : reference > TimerSettings.MaxDuration ? TimerSettings.MaxDuration : reference)
            .ToList()
    };

    // Two settings are the same with the same references, not the same list.
    public bool Equals(LapTimerSettings? other) =>
        other is not null
        && Template == other.Template
        && Format == other.Format
        && ShowTenths == other.ShowTenths
        && Lines == other.Lines
        && References.SequenceEqual(other.References);

    public override int GetHashCode() => HashCode.Combine(Template, Format, ShowTenths, Lines, References.Count);

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static LapTimerSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<LapTimerSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}

/// <summary>Lap times as typed and read by people: references, differences, the CSV export.</summary>
internal static class LapTimes
{
    /// <summary>To the hundredth, hours and minutes only when there are some: 1:23.45, 1:02:03.40, 42.10.</summary>
    public static string Precise(TimeSpan value)
    {
        var hundredths = value.Ticks / (TimeSpan.TicksPerMillisecond * 10);
        var seconds = hundredths / 100;
        var fraction = (hundredths % 100).ToString("00", CultureInfo.InvariantCulture);
        if (seconds < 60) return $"{seconds.ToString(CultureInfo.InvariantCulture)}.{fraction}";

        var minutes = seconds / 60;
        if (minutes < 60) return $"{minutes.ToString(CultureInfo.InvariantCulture)}:{seconds % 60:00}.{fraction}";
        return $"{(minutes / 60).ToString(CultureInfo.InvariantCulture)}:{minutes % 60:00}:{seconds % 60:00}.{fraction}";
    }

    /// <summary>Ahead of the reference below zero, behind above: -1.10, +0.42.</summary>
    public static string Difference(TimeSpan value) => (value < TimeSpan.Zero ? "-" : "+") + Precise(value.Duration());

    /// <summary>Reads 83.4, 1:23.45 or 1:02:03, with a point or a comma before the fraction.</summary>
    public static bool TryParse(string text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        var parts = text.Trim().Replace(',', '.').Split(':');
        if (parts.Length > 3) return false;

        if (!decimal.TryParse(parts[^1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds)) return false;
        if (parts.Length > 1 && seconds >= 60) return false;

        long minutes = 0;
        for (var index = 0; index < parts.Length - 1; index++)
        {
            if (!int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out var part)) return false;
            // Minutes stay under an hour once hours are written.
            if (index == 1 && part >= 60) return false;
            minutes = minutes * 60 + part;
        }

        value = TimeSpan.FromMinutes(minutes) + TimeSpan.FromTicks((long)(seconds * TimeSpan.TicksPerSecond));
        return value > TimeSpan.Zero && value <= TimerSettings.MaxDuration;
    }
}
