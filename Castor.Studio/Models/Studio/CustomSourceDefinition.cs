using System.Text.Json.Nodes;

namespace CastorApplication.Models.Studio;

/// <summary>
/// What makes a text source a custom one: which kind of custom source it is, and how the operator
/// set it up. The engine never sees this: it only ever draws the text Castor computes from it.
/// </summary>
/// <remarks>
/// Settings belong to the scene, like a text's style, and travel with it on export. What changes
/// on its own while the source runs (a timer's elapsed time) is not kept here but in
/// <c>CustomSourceStateStore</c>, so a ticking source never makes the scenes look modified.
/// </remarks>
public sealed class CustomSourceDefinition
{
    // Stable key of the custom source kind, as CustomSourceCatalog lists it ("timer"...).
    public string Type { get; set; } = "";

    // Owned by the custom source kind, which reads and writes its own fields. Null when the kind
    // keeps no settings, or for a file written before it had any.
    public JsonObject? Settings { get; set; }

    public CustomSourceDefinition Clone() => new()
    {
        Type = Type,
        Settings = Settings?.DeepClone().AsObject()
    };
}
