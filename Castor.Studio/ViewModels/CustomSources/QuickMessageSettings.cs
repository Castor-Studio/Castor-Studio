using System.Text.Json;
using System.Text.Json.Nodes;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>One prepared quick message.</summary>
public sealed record QuickMessage
{
    // Keeps the message on screen across edits and moves of the list.
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Text { get; init; } = "";

    // Null: stays on screen until hidden from the dock.
    public int? AutoHideSeconds { get; init; }
}

/// <summary>How a quick message source is set up, saved with its scene, messages included.</summary>
public sealed record QuickMessageSettings
{
    public const int MaxMessages = 100;
    public const int MinAutoHide = 1;
    public const int MaxAutoHide = 3_600;

    public IReadOnlyList<QuickMessage> Messages { get; init; } = [];

    // How long a message typed in the dock stays. Null: until hidden.
    public int? FreeTextAutoHideSeconds { get; init; }

    public static QuickMessageSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Every message with an id of its own, no more of them than the dock can hold, every delay within range.</summary>
    public QuickMessageSettings Normalized()
    {
        var ids = new HashSet<Guid>();
        var messages = (Messages ?? [])
            .Where(message => message != null)
            .Take(MaxMessages)
            .Select(message => message with
            {
                Id = message.Id != Guid.Empty && ids.Add(message.Id) ? message.Id : NewId(ids),
                Text = message.Text ?? "",
                AutoHideSeconds = Limit(message.AutoHideSeconds)
            })
            .ToList();

        return this with { Messages = messages, FreeTextAutoHideSeconds = Limit(FreeTextAutoHideSeconds) };
    }

    private static int? Limit(int? seconds) => seconds is { } value ? Math.Clamp(value, MinAutoHide, MaxAutoHide) : null;

    private static Guid NewId(HashSet<Guid> ids)
    {
        var id = Guid.NewGuid();
        ids.Add(id);
        return id;
    }

    // Two settings are the same with the same messages, not the same list.
    public bool Equals(QuickMessageSettings? other) =>
        other is not null
        && Messages.SequenceEqual(other.Messages)
        && FreeTextAutoHideSeconds == other.FreeTextAutoHideSeconds;

    public override int GetHashCode() => HashCode.Combine(Messages.Count, FreeTextAutoHideSeconds);

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static QuickMessageSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<QuickMessageSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}
