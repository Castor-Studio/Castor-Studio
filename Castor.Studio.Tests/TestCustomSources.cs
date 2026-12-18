using System.Text.Json.Nodes;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Scenes;

namespace Castor.Studio.Tests;

/// <summary>
/// A custom source kind for tests: a counter with a prefix. The count is its live state, the prefix
/// its setting, and <see cref="Suffix"/> stands in for what changes on its own, like a clock.
/// </summary>
internal sealed class CounterSource : CustomSourceViewModel
{
    public const string Key = "test-counter";

    public static CustomSourceType Type { get; } = new(
        Key, "Compteur", SourceIcons.Text, "Compte ce qu'on lui dit",
        (type, context) => new CounterSource(type, context));

    public static CustomSourceCatalog Catalog { get; } = new([Type]);

    private TimeSpan? _refresh;

    private CounterSource(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        Prefix = context.Settings?["prefix"]?.GetValue<string>() ?? "";
    }

    public string Prefix { get; private set; }
    public int Count { get; private set; }

    // Changes without telling anyone: only a tick picks it up.
    public string Suffix { get; set; } = "";

    public bool IsDisposed { get; private set; }

    public override TimeSpan? RefreshInterval => _refresh;

    public override string Format() => $"{Prefix}{Count}{Suffix}";

    public override JsonObject SaveSettings() => new() { ["prefix"] = Prefix };

    public override JsonObject? SaveState() => Count == 0 ? null : new JsonObject { ["count"] = Count };

    public override void RestoreState(JsonObject state)
    {
        if (state.ContainsKey("broken")) throw new FormatException("état illisible");
        Count = state["count"]?.GetValue<int>() ?? 0;
    }

    public void Increment()
    {
        Count++;
        CommitState();
    }

    public void SetPrefix(string prefix)
    {
        Prefix = prefix;
        CommitSettings();
    }

    public void Run(TimeSpan? every)
    {
        _refresh = every;
        InvalidateDisplay();
    }

    public override void Dispose()
    {
        IsDisposed = true;
        base.Dispose();
    }
}
