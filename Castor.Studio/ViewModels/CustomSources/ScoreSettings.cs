using System.Text;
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

    // What the source shows, with placeholders for the names and the scores (ScoreTemplate).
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

/// <summary>
/// Turns a score's template into its text. Placeholders are written between braces and are not
/// case sensitive; a brace on its own is written twice.
/// </summary>
internal static class ScoreTemplate
{
    public const string Home = "home";
    public const string HomeScore = "homeScore";
    public const string Away = "away";
    public const string AwayScore = "awayScore";

    private static readonly string[] Placeholders = [Home, HomeScore, Away, AwayScore];

    /// <summary>What is wrong with the template, in the operator's words; null when it can be shown.</summary>
    public static string? Check(string template) => Render(template, _ => "", out var error) == null ? error : null;

    /// <summary>The text for these values, or null (and why) when the template cannot be shown.</summary>
    public static string? Render(string template, Func<string, string> value, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(template))
        {
            error = "Le modèle est vide.";
            return null;
        }

        var text = new StringBuilder();
        for (var index = 0; index < template.Length; index++)
        {
            var character = template[index];
            var next = index + 1 < template.Length ? template[index + 1] : '\0';

            if (character == '{' && next == '{' || character == '}' && next == '}')
            {
                text.Append(character);
                index++;
                continue;
            }

            if (character == '}')
            {
                error = "Une accolade « } » ferme sans avoir été ouverte. Pour l'afficher, écrivez « }} ».";
                return null;
            }

            if (character != '{')
            {
                text.Append(character);
                continue;
            }

            var end = template.IndexOf('}', index + 1);
            if (end < 0)
            {
                error = "Une accolade « { » n'est pas fermée. Pour l'afficher, écrivez « {{ ».";
                return null;
            }

            var written = template[(index + 1)..end].Trim();
            var name = Placeholders.FirstOrDefault(placeholder => string.Equals(placeholder, written, StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                error = $"« {{{written}}} » n'existe pas. Utilisez {{home}}, {{homeScore}}, {{away}} ou {{awayScore}}.";
                return null;
            }

            text.Append(value(name));
            index = end;
        }

        return text.ToString();
    }
}
