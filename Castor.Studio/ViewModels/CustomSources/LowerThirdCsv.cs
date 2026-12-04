using System.Text;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// A lower third's presets as a spreadsheet, to prepare an event ahead: one person per row, name
/// then role, under a "Nom;Rôle" header. Written with semicolons, which a French Excel opens in
/// columns; read with semicolons, commas or tabs, whichever the header uses.
/// </summary>
public static class LowerThirdCsv
{
    private const char Separator = ';';
    private static readonly string[] HeaderNames = ["nom", "name"];

    public static string Write(IEnumerable<LowerThirdPreset> presets)
    {
        var text = new StringBuilder();
        text.Append("Nom").Append(Separator).Append("Rôle").Append("\r\n");
        foreach (var preset in presets)
        {
            text.Append(Field(preset.Name)).Append(Separator).Append(Field(preset.Role)).Append("\r\n");
        }

        return text.ToString();
    }

    // Quoted when it holds what would end the field or the row, quotes doubled inside.
    private static string Field(string value) =>
        value.IndexOfAny([Separator, ',', '\t', '"', '\r', '\n']) >= 0
            ? "\"" + value.Replace("\"", "\"\"") + "\""
            : value;

    /// <summary>The presets of this text in order, or null and why, in the operator's words.</summary>
    public static IReadOnlyList<LowerThirdPreset>? Read(string text, out string error)
    {
        error = "";
        text = text.TrimStart('﻿');
        var separator = DetectSeparator(text);

        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (quoted)
            {
                if (character != '"') field.Append(character);
                else if (index + 1 < text.Length && text[index + 1] == '"')
                {
                    field.Append('"');
                    index++;
                }
                else quoted = false;
            }
            else if (character == '"') quoted = true;
            else if (character == separator)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (character is '\r' or '\n')
            {
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n') index++;
                row.Add(field.ToString());
                field.Clear();
                rows.Add(row);
                row = [];
            }
            else field.Append(character);
        }

        if (quoted)
        {
            error = "Un guillemet « \" » n'est pas fermé dans le fichier.";
            return null;
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            rows.Add(row);
        }

        if (rows.Count > 0 && HeaderNames.Contains(rows[0][0].Trim(), StringComparer.OrdinalIgnoreCase)) rows.RemoveAt(0);

        var presets = rows
            .Select(cells => new LowerThirdPreset
            {
                Name = cells[0].Trim(),
                Role = cells.Count > 1 ? cells[1].Trim() : ""
            })
            .Where(preset => preset.Name.Length > 0 || preset.Role.Length > 0)
            .ToList();

        if (presets.Count > LowerThirdSettings.MaxPresets)
        {
            error = $"Le fichier contient {presets.Count} personnes ; la liste en garde {LowerThirdSettings.MaxPresets} au plus.";
            return null;
        }

        return presets;
    }

    // The separator of the first row: the one it holds the most of, outside quotes.
    private static char DetectSeparator(string text)
    {
        var counts = new Dictionary<char, int> { [';'] = 0, [','] = 0, ['\t'] = 0 };
        var quoted = false;
        foreach (var character in text)
        {
            if (character == '"') quoted = !quoted;
            else if (!quoted && character is '\r' or '\n') break;
            else if (!quoted && counts.ContainsKey(character)) counts[character]++;
        }

        var best = counts.MaxBy(pair => pair.Value);
        return best.Value > 0 ? best.Key : Separator;
    }
}
