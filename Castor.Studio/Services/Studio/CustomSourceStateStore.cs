using System.Text.Json;
using System.Text.Json.Nodes;
using CastorApplication.Services.Diagnostics;
using CastorApplication.Services.Settings;

namespace CastorApplication.Services.Studio;

/// <summary>
/// The live state of custom sources (a running timer, a score), by source id. Kept apart from the
/// scenes and written as soon as it changes: it has to survive a restart whether or not the
/// scenes were saved, and it must never make them look modified.
/// </summary>
public sealed class CustomSourceStateStore(string path)
{
    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "castor-studio", "custom-sources.json");

    private const int Version = 1;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    // An unreadable file is a lost state, not a reason to keep the app from starting.
    public Dictionary<Guid, JsonObject> Load()
    {
        var states = new Dictionary<Guid, JsonObject>();
        try
        {
            if (!File.Exists(path)) return states;
            if (JsonNode.Parse(File.ReadAllText(path))?["sources"] is not JsonObject sources) return states;

            foreach (var (key, value) in sources)
            {
                if (Guid.TryParse(key, out var id) && value is JsonObject state)
                    states[id] = state.DeepClone().AsObject();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            AppLog.Warning($"Custom sources: state file unreadable, starting from scratch: {exception.Message}");
        }

        return states;
    }

    public void Save(IReadOnlyDictionary<Guid, JsonObject> states)
    {
        var sources = new JsonObject();
        foreach (var (id, state) in states) sources[id.ToString("D")] = state.DeepClone();

        try
        {
            var root = new JsonObject { ["version"] = Version, ["sources"] = sources };
            if (Path.GetDirectoryName(path) is { Length: > 0 } directory) Directory.CreateDirectory(directory);
            SettingsService.WriteFileAtomically(path, root.ToJsonString(JsonOptions));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            AppLog.Warning($"Custom sources: state not saved: {exception.Message}");
        }
    }
}
