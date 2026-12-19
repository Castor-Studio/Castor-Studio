using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CastorApplication.ViewModels.CustomSources;

public enum TimerMode
{
    // From a duration down to zero.
    Countdown,

    // Up from zero.
    Stopwatch,

    // Down to a date and time: the wall clock, by definition, rather than a run that can pause.
    CountdownToDate
}

public enum TimerFormat
{
    // Hours count past 24: a two-day countdown reads 48:00:00.
    HoursMinutesSeconds,

    // Minutes count past 60: an hour and a half reads 90:00.
    MinutesSeconds
}

/// <summary>What a timer is set to show, saved with its scene.</summary>
public sealed record TimerSettings
{
    public static readonly TimeSpan MaxDuration = new(99, 59, 59);

    public TimerMode Mode { get; init; } = TimerMode.Countdown;
    public TimeSpan Duration { get; init; } = TimeSpan.FromMinutes(5);

    // Null until the operator picks one.
    public DateTimeOffset? Target { get; init; }

    public TimerFormat Format { get; init; } = TimerFormat.MinutesSeconds;
    public bool ShowTenths { get; init; }
    public string Prefix { get; init; } = "";
    public string Suffix { get; init; } = "";

    // Shown in place of zero once a countdown ends. Empty: zero stays.
    public string EndText { get; init; } = "";

    // A countdown that reaches zero keeps going, below zero.
    public bool RunPastZero { get; init; }

    public static TimerSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public TimerSettings Normalized() => this with
    {
        Mode = Enum.IsDefined(Mode) ? Mode : TimerMode.Countdown,
        Duration = Duration < TimeSpan.Zero ? TimeSpan.Zero : Duration > MaxDuration ? MaxDuration : Duration,
        Format = Enum.IsDefined(Format) ? Format : TimerFormat.MinutesSeconds,
        Prefix = Prefix ?? "",
        Suffix = Suffix ?? "",
        EndText = EndText ?? ""
    };

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static TimerSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<TimerSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}
