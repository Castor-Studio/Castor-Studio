namespace CastorApplication.Models.Studio;

public enum SourceKind
{
    Video = 0,
    Audio = 1,
    Media = 2,
    Text = 3,
    Image = 4
}

// Saved as numbers: new values only ever go at the end.
public enum SourceOrigin
{
    HardwareVideo,
    HardwareAudio,
    Network,
    File,
    // Content written in Castor itself: nothing to open on the machine.
    Text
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
