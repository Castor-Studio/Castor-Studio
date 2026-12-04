namespace CastorApplication.Models.Studio;

public enum SourceKind
{
    Video = 0,
    Audio = 1,
    Media = 2,
    // Saved as numbers: 3 and 4 belong to text and image sources.
    Color = 5
}

public enum SourceOrigin
{
    HardwareVideo,
    HardwareAudio,
    Network,
    File,
    // Saved as a number: 4 belongs to text sources.
    Color = 5
}

public enum VideoCaptureKind
{
    Window,
    Monitor,
    Camera,
    Network,
    File,
    // Saved as a number: 4 belongs to text sources.
    Color = 5
}

public enum AudioCaptureKind
{
    LoopbackGlobal,
    LoopbackWindow,
    Microphone,
    CameraMic,
    File,
    // Saved as a number: 4 belongs to text sources.
    Color = 5
}
