using System.Text.Json;
using System.Text.Json.Nodes;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>How a counter is set up, saved with its scene. The value itself is live state.</summary>
public sealed record CounterSettings
{
    public const int MaxValue = 999_999;
    public const int MaxStep = 1_000;

    // What the source shows, with {value} and {goal} (TextTemplate).
    public string Template { get; init; } = "{value}";

    // Where the counter starts, and where a reset brings it back.
    public int StartValue { get; init; }

    // What the large buttons of the dock add or take away, beside +1 and -1.
    public int Step { get; init; } = 5;

    // Null: no goal. Counting toward it, the value stops there.
    public int? Goal { get; init; }

    // Shown in place of the template once the goal is reached. Empty: the template stays.
    public string EndText { get; init; } = "";

    // Null: no bound on that side.
    public int? Minimum { get; init; }
    public int? Maximum { get; init; }

    public static CounterSettings Default { get; } = new();

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>
    /// Every number within range, the bounds in order, and the start and the goal within the
    /// bounds: the value can then always be kept inside them.
    /// </summary>
    public CounterSettings Normalized()
    {
        var minimum = Limit(Minimum);
        var maximum = Limit(Maximum);
        if (minimum > maximum) (minimum, maximum) = (maximum, minimum);

        var low = minimum ?? -MaxValue;
        var high = maximum ?? MaxValue;
        return this with
        {
            Template = Template ?? "",
            EndText = EndText ?? "",
            Step = Math.Clamp(Step, 1, MaxStep),
            Minimum = minimum,
            Maximum = maximum,
            StartValue = Math.Clamp(StartValue, low, high),
            Goal = Goal is { } goal ? Math.Clamp(goal, low, high) : null
        };
    }

    private static int? Limit(int? value) => value is { } number ? Math.Clamp(number, -MaxValue, MaxValue) : null;

    public JsonObject ToJson() => JsonSerializer.SerializeToNode(this, JsonOptions)!.AsObject();

    // Settings written by a newer build, or edited by hand, fall back on what cannot be read.
    public static CounterSettings FromJson(JsonObject? json)
    {
        if (json == null) return Default;

        try
        {
            return (json.Deserialize<CounterSettings>(JsonOptions) ?? Default).Normalized();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or InvalidOperationException)
        {
            return Default;
        }
    }
}
