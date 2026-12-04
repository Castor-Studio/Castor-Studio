using System.Runtime.CompilerServices;
using System.Text;
using CastorApplication.Models.Studio;
using CastorApplication.Services.Diagnostics;

namespace CastorApplication.Services.Studio;

internal sealed record SourceCatalog(
    IReadOnlyList<CaptureSourceOption> VideoSources,
    IReadOnlyList<AudioSourceOption> AudioSources,
    string Message = "");

internal abstract record SourceAddRequest(Guid SourceId, string RequestedName)
{
    public sealed record Video(Guid SourceId, string RequestedName, CaptureSourceOption Option)
        : SourceAddRequest(SourceId, RequestedName);

    public sealed record Audio(Guid SourceId, string RequestedName, AudioSourceOption Option)
        : SourceAddRequest(SourceId, RequestedName);

    public sealed record Media(Guid SourceId, string RequestedName, string FilePath, bool Loop)
        : SourceAddRequest(SourceId, RequestedName);

    public sealed record Text(Guid SourceId, string RequestedName, TextSourceSettings Settings)
        : SourceAddRequest(SourceId, RequestedName);

    public sealed record Image(Guid SourceId, string RequestedName, string FilePath, bool UnloadWhenHidden)
        : SourceAddRequest(SourceId, RequestedName);

    public sealed record ColorFill(Guid SourceId, string RequestedName, ColorSourceSettings Settings)
        : SourceAddRequest(SourceId, RequestedName);

    public sealed record Network(Guid SourceId, string RequestedName, string Url)
        : SourceAddRequest(SourceId, RequestedName)
    {
        // The URL usually carries the stream key: it must never end up in a log.
        protected override bool PrintMembers(StringBuilder builder)
        {
            if (base.PrintMembers(builder)) builder.Append(", ");
            builder.Append("Url = <redacted>");
            return true;
        }
    }
}

internal sealed record SourceRuntimeResult(
    StudioRuntimeStatus Status,
    string EffectiveName = "",
    string Message = "")
{
    public bool IsSuccess => Status == StudioRuntimeStatus.Success;

    public static SourceRuntimeResult Success(string effectiveName = "") =>
        new(StudioRuntimeStatus.Success, effectiveName);

    public static SourceRuntimeResult Unavailable(string message) =>
        new(StudioRuntimeStatus.Unavailable, Message: message);

    public static SourceRuntimeResult Failure(string message, [CallerMemberName] string operation = "")
    {
        AppLog.Warning($"{operation} failed: {message}");
        return new(StudioRuntimeStatus.Failure, Message: message);
    }
}

internal sealed record SourceOrderResult(
    StudioRuntimeStatus Status,
    IReadOnlyList<Guid> SourceIds,
    string Message = "")
{
    public bool IsSuccess => Status == StudioRuntimeStatus.Success;

    public static SourceOrderResult Success(IReadOnlyList<Guid> sourceIds) =>
        new(StudioRuntimeStatus.Success, sourceIds);

    public static SourceOrderResult Unavailable(string message) =>
        new(StudioRuntimeStatus.Unavailable, [], message);

    public static SourceOrderResult Failure(string message, [CallerMemberName] string operation = "")
    {
        AppLog.Warning($"{operation} failed: {message}");
        return new(StudioRuntimeStatus.Failure, [], message);
    }
}

internal sealed record SceneCompositionResult(
    StudioRuntimeStatus Status,
    SceneComposition Composition,
    string Message = "")
{
    public bool IsSuccess => Status == StudioRuntimeStatus.Success;

    public static SceneCompositionResult Success(SceneComposition composition) =>
        new(StudioRuntimeStatus.Success, composition);

    public static SceneCompositionResult Unavailable(string message) =>
        new(StudioRuntimeStatus.Unavailable, SceneComposition.Empty, message);

    public static SceneCompositionResult Failure(string message, [CallerMemberName] string operation = "")
    {
        AppLog.Warning($"{operation} failed: {message}");
        return new(StudioRuntimeStatus.Failure, SceneComposition.Empty, message);
    }
}

internal sealed record SourceTransformResult(
    StudioRuntimeStatus Status,
    SourceTransform? Transform,
    string Message = "")
{
    public bool IsSuccess => Status == StudioRuntimeStatus.Success;

    public static SourceTransformResult Success(SourceTransform transform) =>
        new(StudioRuntimeStatus.Success, transform);

    public static SourceTransformResult Unavailable(string message) =>
        new(StudioRuntimeStatus.Unavailable, null, message);

    public static SourceTransformResult Failure(string message, [CallerMemberName] string operation = "")
    {
        AppLog.Warning($"{operation} failed: {message}");
        return new(StudioRuntimeStatus.Failure, null, message);
    }
}

internal interface ISourceRuntime
{
    bool IsAvailable { get; }
    string UnavailableMessage { get; }

    Task<SourceCatalog> EnumerateSourcesAsync(CancellationToken cancellationToken);
    SourceRuntimeResult AddSource(Guid sceneId, SourceAddRequest request);
    SourceRuntimeResult RemoveSource(Guid sceneId, Guid sourceId);
    SourceRuntimeResult SetMediaLoop(Guid sceneId, Guid sourceId, bool loop);

    /// <summary>
    /// Gives a color source a new color, opacity or size, applied in place: the source keeps
    /// its name, its layer and its transform. A refused update leaves it as it was.
    /// </summary>
    SourceRuntimeResult UpdateColorSource(Guid sceneId, Guid sourceId, ColorSourceSettings settings);

    SourceRuntimeResult RenameSource(Guid sceneId, Guid sourceId, string requestedName);

    /// <summary>
    /// Shows or hides a source in its scene, through the scene item's visibility: the source keeps
    /// its content, its layer and its transform while hidden.
    /// </summary>
    SourceRuntimeResult SetSourceVisible(Guid sceneId, Guid sourceId, bool visible);

    /// <summary>
    /// Gives a text source new content and style, applied in place: the source keeps its name,
    /// its layer and its transform. A refused update leaves it as it was.
    /// </summary>
    SourceRuntimeResult UpdateTextSource(Guid sceneId, Guid sourceId, TextSourceSettings settings);

    /// <summary>
    /// Points an image source at a file and sets whether it is freed while hidden, in place: the
    /// source keeps its name, its layer and its transform. A missing file is accepted, the source
    /// then shows nothing until it is given one that exists.
    /// </summary>
    SourceRuntimeResult UpdateImageSource(Guid sceneId, Guid sourceId, string filePath, bool unloadWhenHidden);

    /// <summary>
    /// Stacking order the engine holds for this scene, from foreground to background. This is
    /// the only truth about order: nothing else must compute it.
    /// </summary>
    SourceOrderResult GetSourceOrder(Guid sceneId);

    /// <summary>
    /// Places a source at rank <paramref name="layerIndex"/> of this order, where 0 is the
    /// foreground. Only the engine knows its own internal numbering.
    /// </summary>
    SourceRuntimeResult MoveSource(Guid sceneId, Guid sourceId, int layerIndex);

    /// <summary>
    /// Composition the engine returns for this scene: its canvas size and each source's
    /// transform, in stacking order (rank 0 = foreground). Everything is read in one go, so the
    /// interface draws a consistent state rather than reads taken at different moments.
    /// </summary>
    SceneCompositionResult GetSceneComposition(Guid sceneId);

    /// <summary>
    /// Gives a source this placement (position, scale, crop) in one go, and returns the transform
    /// the engine then composes. That confirmed value, not the requested one, describes what is
    /// rendered.
    /// </summary>
    /// <remarks>
    /// A refused placement touches nothing: the source keeps exactly the transform it had, never
    /// a mix of the old and the new.
    /// </remarks>
    SourceTransformResult SetSourceTransform(Guid sceneId, Guid sourceId, SourcePlacement placement);

    /// <summary>
    /// Zooms a source's image inside its frame, without touching the frame itself, and returns
    /// the confirmed transform. The zoom then follows the source: moving, stretching or cropping
    /// the frame keeps it. <see cref="SourceZoom.None"/> gives back the full image.
    /// </summary>
    /// <remarks>
    /// A refused zoom touches nothing, like a refused placement.
    /// </remarks>
    SourceTransformResult SetSourceZoom(Guid sceneId, Guid sourceId, SourceZoom zoom);

    /// <summary>
    /// Gives a source back a saved layout, frame and zoom, and returns the confirmed transform.
    /// Unlike <see cref="SetSourceZoom"/>, a zoom on a source with no image yet (a file still
    /// opening, a camera starting up) is not refused: it waits for the image.
    /// </summary>
    SourceTransformResult SetSourceLayout(Guid sceneId, Guid sourceId, SourceLayout layout)
    {
        var placed = SetSourceTransform(sceneId, sourceId, layout.Placement);
        return placed.IsSuccess && layout.Zoom.IsZoomed
            ? SetSourceZoom(sceneId, sourceId, layout.Zoom)
            : placed;
    }
}
