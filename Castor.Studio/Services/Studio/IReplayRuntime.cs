using System.Runtime.CompilerServices;
using CastorApplication.Models.Studio;
using CastorApplication.Services.Diagnostics;

namespace CastorApplication.Services.Studio;

internal sealed class ReplayBufferStateChangedEventArgs(bool isActive, string message = "") : EventArgs
{
    public bool IsActive { get; } = isActive;

    // Why the buffer stopped or could not start; empty for a normal start or stop.
    public string Message { get; } = message;
}

internal sealed class ReplayClipSavedEventArgs(string path) : EventArgs
{
    // Full path of the complete, closed clip file.
    public string Path { get; } = path;
}

internal sealed record ReplayClipResult(StudioRuntimeStatus Status, string Path = "", string Message = "")
{
    public bool IsSuccess => Status == StudioRuntimeStatus.Success;

    public static ReplayClipResult Success(string path) => new(StudioRuntimeStatus.Success, path);

    public static ReplayClipResult Unavailable(string message) =>
        new(StudioRuntimeStatus.Unavailable, Message: message);

    public static ReplayClipResult Failure(string message, [CallerMemberName] string operation = "")
    {
        AppLog.Warning($"{operation} failed: {message}");
        return new(StudioRuntimeStatus.Failure, Message: message);
    }
}

// The replay buffer keeps the last seconds of the program in memory while something follows
// the program channel (a live, or a program recording), and writes them to a clip file on
// demand. It records a view of output channel 0 only, with encoders of its own: a clip never
// contains what plays on the other channels (the replays), and it can be saved while a
// recording is paused.
internal interface IReplayRuntime
{
    bool IsAvailable { get; }
    string UnavailableMessage { get; }

    // True once the buffer has started and until it stops.
    bool IsReplayBufferActive { get; }

    event EventHandler<ReplayBufferStateChangedEventArgs>? ReplayBufferStateChanged;

    // Raised once per clip file written, whoever asked for it.
    event EventHandler<ReplayClipSavedEventArgs>? ReplayClipSaved;

    // Writes the buffered seconds to a new clip file and returns once the file is complete.
    // Saves asked for while a clip is being written go into the next clip together: each of
    // them returns that clip's path. A clip starts on a keyframe, so it can be up to one
    // second shorter than the buffer.
    Task<ReplayClipResult> SaveReplayClipAsync(CancellationToken cancellationToken);
}
