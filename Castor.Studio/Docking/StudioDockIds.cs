namespace CastorApplication.Docking;

public static class StudioDockIds
{
    public const string Root = "StudioRoot";
    public const string StudioColumn = "StudioColumn";
    public const string PreviewRow = "StudioPreviewRow";
    public const string PreviewDock = "PreviewDock";
    public const string CustomSourcesDock = "CustomSourcesDock";
    public const string BottomBar = "StudioBottomBar";
    public const string SceneSelectorDock = "SceneSelectorDock";
    public const string ControlsRow = "StudioControlsRow";
    public const string StatusDock = "StatusDock";
    public const string StreamControlsDock = "StreamControlsDock";

    public const string Preview = "Preview";
    public const string SceneSelector = "SceneSelector";
    public const string Status = "Status";
    public const string StreamControls = "StreamControls";

    // A custom source's panel is named after the source, so a saved layout finds it again.
    private const string CustomSourcePrefix = "CustomSource:";

    public static string CustomSourcePanel(Guid sourceId) => CustomSourcePrefix + sourceId.ToString("N");

    public static bool TryGetCustomSource(string? id, out Guid sourceId)
    {
        sourceId = Guid.Empty;
        return id is not null
               && id.StartsWith(CustomSourcePrefix, StringComparison.Ordinal)
               && Guid.TryParseExact(id[CustomSourcePrefix.Length..], "N", out sourceId);
    }

    public static bool IsCustomSourcePanel(string? id) => TryGetCustomSource(id, out _);
}
