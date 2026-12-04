using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>Which session a session duration follows.</summary>
public enum FollowedSession
{
    Live,

    // The recording that follows the program, not one recording a scene of its own.
    Recording
}

/// <summary>How a session duration is set up, saved with its scene.</summary>
public sealed record SessionDurationSettings
{
    public FollowedSession Session { get; init; } = FollowedSession.Live;
    public TimerFormat Format { get; init; } = TimerFormat.HoursMinutesSeconds;
    public string Prefix { get; init; } = "";
    public string Suffix { get; init; } = "";

    // Shown while the session is not running. Empty: nothing shows.
    public string IdleText { get; init; } = "";

    public static SessionDurationSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public SessionDurationSettings Normalized() => this with
    {
        Session = Enum.IsDefined(Session) ? Session : FollowedSession.Live,
        Format = Enum.IsDefined(Format) ? Format : TimerFormat.HoursMinutesSeconds,
        Prefix = Prefix ?? "",
        Suffix = Suffix ?? "",
        IdleText = IdleText ?? ""
    };

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static SessionDurationSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<SessionDurationSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}
