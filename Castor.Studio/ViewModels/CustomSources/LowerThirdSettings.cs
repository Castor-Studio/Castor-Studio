using System.Text.Json;
using System.Text.Json.Nodes;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>One person a lower third can name: who they are and what they do.</summary>
public sealed record LowerThirdPreset
{
    // Keeps the preset selected across edits and moves of the list.
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "";
    public string Role { get; init; } = "";
}

/// <summary>How a lower third is set up, saved with its scene, presets included.</summary>
public sealed record LowerThirdSettings
{
    public const int MaxPresets = 500;
    public const int MinAutoHide = 1;
    public const int MaxAutoHide = 600;

    public IReadOnlyList<LowerThirdPreset> Presets { get; init; } = [];

    // What the source shows, with {name} and {role} (TextTemplate). Two lines by default.
    public string Template { get; init; } = "{name}\n{role}";

    // Null: shown until hidden from the dock.
    public int? AutoHideSeconds { get; init; }

    public static LowerThirdSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Every preset with an id of its own, no more of them than the dock can hold, the delay within range.</summary>
    public LowerThirdSettings Normalized()
    {
        var ids = new HashSet<Guid>();
        var presets = (Presets ?? [])
            .Where(preset => preset != null)
            .Take(MaxPresets)
            .Select(preset => preset with
            {
                Id = preset.Id != Guid.Empty && ids.Add(preset.Id) ? preset.Id : NewId(ids),
                Name = preset.Name ?? "",
                Role = preset.Role ?? ""
            })
            .ToList();

        return this with
        {
            Presets = presets,
            Template = Template ?? "",
            AutoHideSeconds = AutoHideSeconds is { } seconds ? Math.Clamp(seconds, MinAutoHide, MaxAutoHide) : null
        };
    }

    private static Guid NewId(HashSet<Guid> ids)
    {
        var id = Guid.NewGuid();
        ids.Add(id);
        return id;
    }

    // Two settings are the same with the same presets, not the same list.
    public bool Equals(LowerThirdSettings? other) =>
        other is not null
        && Presets.SequenceEqual(other.Presets)
        && Template == other.Template
        && AutoHideSeconds == other.AutoHideSeconds;

    public override int GetHashCode() => HashCode.Combine(Presets.Count, Template, AutoHideSeconds);

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static LowerThirdSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<LowerThirdSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}
