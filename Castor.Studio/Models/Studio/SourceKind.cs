namespace CastorApplication.Models.Studio;

public enum SourceKind
{
    Video = 0,
    Audio = 1,
    Media = 2,
    Text = 3,
    // Saved as numbers: 4 belongs to image sources.
    Color = 5
}

// Saved as numbers: new values only ever go at the end.
public enum SourceOrigin
{
    HardwareVideo,
    HardwareAudio,
    Network,
    File,
    // Content written in Castor itself: nothing to open on the machine.
    Text,
    // Painted by the engine itself, like a text: nothing to open either.
    Color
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
