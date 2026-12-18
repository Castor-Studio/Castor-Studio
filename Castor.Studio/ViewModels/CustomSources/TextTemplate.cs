using System.Text;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// A custom source's display template: text with placeholders between braces, such as
/// <c>{home} {homeScore}</c>. Placeholders are not case sensitive and may have spaces inside the
/// braces; a brace on its own is written twice.
/// </summary>
internal sealed class TextTemplate(params string[] placeholders)
{
    /// <summary>The text for these values, or null (and why, in the operator's words) when it cannot be shown.</summary>
    /// <param name="value">The text of a placeholder; null when it has nothing to show now.</param>
    public string? Render(string template, Func<string, string?> value, out string error)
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
            var name = placeholders.FirstOrDefault(placeholder => string.Equals(placeholder, written, StringComparison.OrdinalIgnoreCase));
            if (name == null)
            {
                error = $"« {{{written}}} » n'existe pas. Utilisez {Choices()}.";
                return null;
            }

            if (value(name) is not { } shown)
            {
                error = $"« {{{name}}} » n'a rien à afficher pour l'instant.";
                return null;
            }

            text.Append(shown);
            index = end;
        }

        return text.ToString();
    }

    // "{a}, {b} ou {c}"
    private string Choices()
    {
        var names = placeholders.Select(placeholder => $"{{{placeholder}}}").ToList();
        return names.Count == 1 ? names[0] : string.Join(", ", names[..^1]) + " ou " + names[^1];
    }
}
