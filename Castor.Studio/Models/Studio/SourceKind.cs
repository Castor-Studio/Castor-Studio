namespace CastorApplication.Models.Studio;

public enum SourceKind
{
    Video = 0,
    Audio = 1,
    Media = 2,
    // Saved as a number: 3 belongs to text sources.
    Image = 4
}

public enum SourceOrigin
{
    HardwareVideo,
    HardwareAudio,
    Network,
    File
}

public enum VideoCaptureKind
{
    Window,
    Monitor,
    Camera,
    Network,
    File
}

public enum AudioCaptureKind
{
    LoopbackGlobal,
    LoopbackWindow,
    Microphone,
    CameraMic,
    File
}
