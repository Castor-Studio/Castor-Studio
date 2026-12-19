namespace CastorApplication.Models.Studio;

public enum SourceKind
{
    Video = 0,
    Audio = 1,
    Media = 2,
    Text = 3,
    Image = 4,
    Color = 5,
    // A text source whose content Castor computes (a timer, a score): the engine sees a text.
    Custom = 6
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
    Color,
    // Computed by Castor and drawn as a text.
    Custom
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
