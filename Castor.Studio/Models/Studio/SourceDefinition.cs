namespace CastorApplication.Models.Studio;

public sealed class SourceDefinition
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public SourceKind Kind { get; set; }
    public string Color { get; set; } = "#5b8def";
    public bool Loop { get; set; } = true;
    public SourceOrigin Origin { get; set; }
    public string OriginLabel { get; set; } = "";
    public string OriginPath { get; set; } = "";

    // What a hardware source captures, for its icon and label. Null for file sources and for
    // sources saved before these were recorded.
    public VideoCaptureKind? VideoCaptureKind { get; set; }
    public AudioCaptureKind? AudioCaptureKind { get; set; }

    // What a text source shows and how. Null for every other kind of source.
    public TextSourceSettings? Text { get; set; }
    // Images only: frees the picture from memory while the source is hidden, at the cost of
    // reading the file again when it shows.
    public bool UnloadWhenHidden { get; set; }

    // What a color source paints, and its size. Null for every other kind of source.
    public ColorSourceSettings? ColorFill { get; set; }

    // What a custom source is and how it is set up. Its look is the text style above, whose own
    // text is only a placeholder: what shows is computed live. Null for every other kind.
    public CustomSourceDefinition? Custom { get; set; }

    // The engine owns the composition: this is only a copy read from it when saving, and given
    // back to it when loading. Null when nothing was read (older files, engine unavailable).
    public SourceLayout? Layout { get; set; }
}

public sealed record CaptureSourceOption(
    string Id,
    string Label,
    VideoCaptureKind Type,
    string DevicePath = "",
    int Index = -1);

public sealed record AudioSourceOption(
    string Id,
    string Label,
    AudioCaptureKind Type,
    string DeviceId = "",
    int Index = -1);

// A device of the local network that accepts RTMP connections. RTMP cannot list the streams
// a device serves, so only its address is known: the stream path is left to the operator.
public sealed record DiscoveredRtmpServer(string Address, string HostName = "")
{
    public string Server => $"rtmp://{Address}:{RtmpStreamUrl.DefaultPort}";
    public string Title => HostName.Length > 0 ? HostName : Address;
}
