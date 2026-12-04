using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;
using CastorApplication.ViewModels.Studio;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>What a custom source is given when it is brought to life for a source of a scene.</summary>
/// <param name="Source">The text source it draws into, as the scene lists it.</param>
/// <param name="Settings">Its saved settings, null for a new source or one saved without any.</param>
/// <param name="Time">Every reading of the clock goes through it, so tests can move time.</param>
/// <param name="Workspace">The studio, for a kind that shows what the app is doing (the live, a recording).</param>
public sealed record CustomSourceContext(
    SourceItemViewModel Source, JsonObject? Settings, TimeProvider Time, StudioWorkspaceViewModel? Workspace = null);

/// <summary>
/// A kind of custom source the operator can add: a timer, a score... Each kind computes its text
/// in its own view model, which is also what its dock on the Studio page shows.
/// </summary>
/// <param name="Key">Saved with the source: never change it once a kind has shipped.</param>
/// <param name="Label">Shown in the add-source dialog and as the source's type.</param>
/// <param name="IconPath">Path data, drawn like the other source icons.</param>
/// <param name="Description">One line under the label in the add-source dialog.</param>
public sealed record CustomSourceType(
    string Key,
    string Label,
    string IconPath,
    string Description,
    Func<CustomSourceType, CustomSourceContext, CustomSourceViewModel> Create);

/// <summary>The custom source kinds the app offers.</summary>
public sealed class CustomSourceCatalog(IReadOnlyList<CustomSourceType> types)
{
    // Every kind shipped with the app. Each custom source adds itself here.
    public static CustomSourceCatalog Builtin { get; } = new([TimerSourceViewModel.Kind, ScoreSourceViewModel.Kind, ClockSourceViewModel.Kind, CounterSourceViewModel.Kind, TickerSourceViewModel.Kind, LowerThirdSourceViewModel.Kind, QuickMessageSourceViewModel.Kind, SessionDurationSourceViewModel.Kind, RoundsSourceViewModel.Kind, LapTimerSourceViewModel.Kind]);

    public IReadOnlyList<CustomSourceType> Types { get; } = types;

    public CustomSourceType? Find(string? key) =>
        Types.FirstOrDefault(type => string.Equals(type.Key, key, StringComparison.Ordinal));
}
