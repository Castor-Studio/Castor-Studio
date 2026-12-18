using System.Text.Json;
using System.Text.Json.Nodes;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>How a score is set up, saved with its scene. The scores themselves are live state.</summary>
public sealed record ScoreSettings
{
    public const string DefaultTemplate = "{home} {homeScore} - {awayScore} {away}";
    public const int MaxStep = 100;

    public string HomeName { get; init; } = "Domicile";
    public string AwayName { get; init; } = "Extérieur";

    // What the source shows, with placeholders for the names and the scores (TextTemplate).
    public string Template { get; init; } = DefaultTemplate;

    // What the large buttons of the dock add or take away, beside +1 and -1.
    public int Step { get; init; } = 2;

    // Scores stop at zero unless this is set.
    public bool AllowNegative { get; init; }

    public static ScoreSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public ScoreSettings Normalized() => this with
    {
        HomeName = HomeName ?? "",
        AwayName = AwayName ?? "",
        Template = Template ?? DefaultTemplate,
        Step = Math.Clamp(Step, 1, MaxStep)
    };

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static ScoreSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<ScoreSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}
