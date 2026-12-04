using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>In what order a ticker goes through its messages.</summary>
public enum TickerOrder
{
    Sequential,

    // Every message once per round, in a new order each round, never the same one twice in a row.
    Shuffled
}

/// <summary>One message of a ticker.</summary>
public sealed record TickerMessage
{
    // Keeps the message on screen across edits and moves of the list.
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Text { get; init; } = "";

    // A disabled message stays in the list but is skipped.
    public bool Enabled { get; init; } = true;

    // Null: the ticker's own duration.
    public int? DurationSeconds { get; init; }

    // A message shows only with something to show.
    [JsonIgnore]
    public bool IsShowable => Enabled && !string.IsNullOrWhiteSpace(Text);
}

/// <summary>How a ticker is set up, saved with its scene, messages included.</summary>
public sealed record TickerSettings
{
    public const int MinDuration = 1;
    public const int MaxDuration = 3_600;
    public const int MaxMessages = 200;

    public IReadOnlyList<TickerMessage> Messages { get; init; } = [];

    // How long each message stays, unless it has its own.
    public int DurationSeconds { get; init; } = 8;

    public TickerOrder Order { get; init; } = TickerOrder.Sequential;

    // Shown before every message, with the separator between them: "INFO" and " • " give
    // "INFO • message". An empty prefix shows the message alone.
    public string Prefix { get; init; } = "";
    public string Separator { get; init; } = " • ";

    public static TickerSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>How long this message stays on screen.</summary>
    public TimeSpan DurationOf(TickerMessage message) => TimeSpan.FromSeconds(message.DurationSeconds ?? DurationSeconds);

    /// <summary>Every duration within range, every message with an id of its own, and no more of them than the dock can hold.</summary>
    public TickerSettings Normalized()
    {
        var ids = new HashSet<Guid>();
        var messages = (Messages ?? [])
            .Where(message => message != null)
            .Take(MaxMessages)
            .Select(message => message with
            {
                Id = message.Id != Guid.Empty && ids.Add(message.Id) ? message.Id : NewId(ids),
                Text = message.Text ?? "",
                DurationSeconds = message.DurationSeconds is { } seconds ? Math.Clamp(seconds, MinDuration, MaxDuration) : null
            })
            .ToList();

        return this with
        {
            Messages = messages,
            DurationSeconds = Math.Clamp(DurationSeconds, MinDuration, MaxDuration),
            Order = Enum.IsDefined(Order) ? Order : TickerOrder.Sequential,
            Prefix = Prefix ?? "",
            Separator = Separator ?? ""
        };
    }

    private static Guid NewId(HashSet<Guid> ids)
    {
        var id = Guid.NewGuid();
        ids.Add(id);
        return id;
    }

    // Two settings are the same with the same messages, not the same list.
    public bool Equals(TickerSettings? other) =>
        other is not null
        && Messages.SequenceEqual(other.Messages)
        && DurationSeconds == other.DurationSeconds
        && Order == other.Order
        && Prefix == other.Prefix
        && Separator == other.Separator;

    public override int GetHashCode() => HashCode.Combine(Messages.Count, DurationSeconds, Order, Prefix, Separator);

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static TickerSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<TickerSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}
