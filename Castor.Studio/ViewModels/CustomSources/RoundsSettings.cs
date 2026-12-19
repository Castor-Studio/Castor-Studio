using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>How rounds are counted: by number, or through named stages.</summary>
public enum RoundsMode
{
    // Round 3 / 5, through a template.
    Numbered,

    // Q1, Q2, Mi-temps…: each stage shows its own name.
    Stages
}

/// <summary>One named stage.</summary>
public sealed record RoundStage
{
    // Keeps the current stage across edits and moves of the list.
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "";
}

/// <summary>How rounds are set up, saved with their scene. Where the match stands is live state.</summary>
public sealed record RoundsSettings
{
    public const int MaxRounds = 999;
    public const int MaxStages = 100;

    public RoundsMode Mode { get; init; } = RoundsMode.Numbered;

    // Numbered: what the source shows, with {current} and {total} (TextTemplate).
    public string Template { get; init; } = "Manche {current} / {total}";
    public int Total { get; init; } = 5;

    public IReadOnlyList<RoundStage> Stages { get; init; } = [];

    // Shown once past the last round or stage. Empty: the last one is as far as it goes.
    public string EndText { get; init; } = "";

    public static RoundsSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    /// <summary>Every number within range, every stage with an id of its own, and no more of them than the dock can hold.</summary>
    public RoundsSettings Normalized()
    {
        var ids = new HashSet<Guid>();
        var stages = (Stages ?? [])
            .Where(stage => stage != null)
            .Take(MaxStages)
            .Select(stage => stage with
            {
                Id = stage.Id != Guid.Empty && ids.Add(stage.Id) ? stage.Id : NewId(ids),
                Name = stage.Name ?? ""
            })
            .ToList();

        return this with
        {
            Mode = Enum.IsDefined(Mode) ? Mode : RoundsMode.Numbered,
            Template = Template ?? "",
            Total = Math.Clamp(Total, 1, MaxRounds),
            Stages = stages,
            EndText = EndText ?? ""
        };
    }

    private static Guid NewId(HashSet<Guid> ids)
    {
        var id = Guid.NewGuid();
        ids.Add(id);
        return id;
    }

    // Two settings are the same with the same stages, not the same list.
    public bool Equals(RoundsSettings? other) =>
        other is not null
        && Mode == other.Mode
        && Template == other.Template
        && Total == other.Total
        && Stages.SequenceEqual(other.Stages)
        && EndText == other.EndText;

    public override int GetHashCode() => HashCode.Combine(Mode, Template, Total, Stages.Count, EndText);

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static RoundsSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<RoundsSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}
