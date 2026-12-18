using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.CustomSources;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CastorApplication.ViewModels.Scenes;

public partial class SourceItemViewModel : ViewModelBase
{
    public Guid Id { get; }

    [ObservableProperty]
    private string _name;

    [ObservableProperty]
    private SourceKind _kind;

    [ObservableProperty]
    private string _color;

    [ObservableProperty]
    private bool _isActive = true;

    [ObservableProperty]
    private bool _loop;

    // Set by ScenesViewModel while this row's name is edited inline.
    [ObservableProperty]
    private bool _isRenaming;

    // What a text source shows, as last accepted by the engine. Null for other kinds.
    [ObservableProperty]
    private TextSourceSettings? _textSettings;
    // Images only.
    [ObservableProperty]
    private bool _unloadWhenHidden;

    // An image whose file could not be found when the scene was loaded. The source stays in the
    // scene and shows nothing until it is pointed at a file again.
    [ObservableProperty]
    private bool _isFileMissing;

    // An image keeps its source when its file is replaced: where it reads from can change.
    [ObservableProperty]
    private string _originLabel;

    [ObservableProperty]
    private string _originPath;

    // What a color source paints, as last accepted by the engine. Null for other kinds.
    [ObservableProperty]
    private ColorSourceSettings? _colorFillSettings;

    // What a custom source is and how it is set up. Null for other kinds.
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Type), nameof(IconPath))]
    private CustomSourceDefinition? _customSource;

    // The text a custom source shows now, as computed by Castor. Never saved: it is computed
    // again, and the saved style keeps its own placeholder text.
    [ObservableProperty]
    private string? _liveText;

    public SourceOrigin Origin { get; }
    public VideoCaptureKind? VideoCaptureKind { get; }
    public AudioCaptureKind? AudioCaptureKind { get; }

    public string Type => Kind switch
    {
        SourceKind.Video => VideoCaptureKind switch
        {
            Models.Studio.VideoCaptureKind.Camera => "Caméra",
            Models.Studio.VideoCaptureKind.Network => "Caméra RTMP",
            Models.Studio.VideoCaptureKind.Monitor => "Écran",
            Models.Studio.VideoCaptureKind.Window => "Fenêtre",
            _ => "Vidéo"
        },
        SourceKind.Audio => AudioCaptureKind switch
        {
            Models.Studio.AudioCaptureKind.Microphone or Models.Studio.AudioCaptureKind.CameraMic => "Micro",
            Models.Studio.AudioCaptureKind.LoopbackGlobal or Models.Studio.AudioCaptureKind.LoopbackWindow => "Audio système",
            _ => "Audio"
        },
        SourceKind.Media => "Média",
        SourceKind.Text => "Texte",
        SourceKind.Image => "Image",
        SourceKind.Color => "Couleur",
        SourceKind.Custom => CustomSourceCatalog.Builtin.Find(CustomSource?.Type)?.Label ?? "Personnalisée",
        _ => "Source"
    };

    // Sources saved before the capture kind was recorded fall back to the generic icon of
    // their kind: a camera for video, a speaker for audio.
    public string IconPath => Kind switch
    {
        SourceKind.Video => VideoCaptureKind switch
        {
            Models.Studio.VideoCaptureKind.Monitor => SourceIcons.Monitor,
            Models.Studio.VideoCaptureKind.Window => SourceIcons.Window,
            Models.Studio.VideoCaptureKind.Network => SourceIcons.Network,
            _ => SourceIcons.Camera
        },
        SourceKind.Audio => AudioCaptureKind is Models.Studio.AudioCaptureKind.Microphone or Models.Studio.AudioCaptureKind.CameraMic
            ? SourceIcons.Mic
            : SourceIcons.Volume,
        SourceKind.Text => SourceIcons.Text,
        SourceKind.Image => SourceIcons.Photo,
        SourceKind.Color => SourceIcons.Palette,
        SourceKind.Custom => CustomSourceCatalog.Builtin.Find(CustomSource?.Type)?.IconPath ?? SourceIcons.Text,
        _ => SourceIcons.Movie
    };

    public bool IsFileSource => Origin == SourceOrigin.File;
    public bool IsTextSource => Kind == SourceKind.Text;
    public bool IsImageSource => Kind == SourceKind.Image;

    // A still image has nothing to play again: only media files loop.
    public bool IsLoopable => IsFileSource && Kind == SourceKind.Media;
    public bool IsColorSource => Kind == SourceKind.Color;
    public bool IsCustomSource => Kind == SourceKind.Custom;

    // Drawn as a text, so styled like one: a plain text, or a custom source.
    public bool HasTextStyle => Kind is SourceKind.Text or SourceKind.Custom;

    // A custom source's text is computed: only its look is edited.
    public string TextEditLabel => IsCustomSource ? "Modifier le style" : "Modifier le texte";

    public SourceItemViewModel(SourceDefinition source)
    {
        Id = source.Id;
        _name = source.Name;
        _kind = source.Kind;
        _color = source.Color;
        _loop = source.Loop;
        Origin = source.Origin;
        _originLabel = source.OriginLabel;
        _originPath = source.OriginPath;
        VideoCaptureKind = source.VideoCaptureKind;
        AudioCaptureKind = source.AudioCaptureKind;
        _textSettings = source.Text;
        _unloadWhenHidden = source.UnloadWhenHidden;
        _colorFillSettings = source.ColorFill;
        _customSource = source.Custom?.Clone();
    }

    public SourceDefinition ToDefinition() => new()
    {
        Id = Id,
        Name = Name,
        Kind = Kind,
        Color = Color,
        Loop = Loop,
        Origin = Origin,
        OriginLabel = OriginLabel,
        OriginPath = OriginPath,
        VideoCaptureKind = VideoCaptureKind,
        AudioCaptureKind = AudioCaptureKind,
        Text = TextSettings,
        UnloadWhenHidden = UnloadWhenHidden,
        ColorFill = ColorFillSettings,
        Custom = CustomSource?.Clone()
    };

    internal void RefreshLoopState() => OnPropertyChanged(nameof(Loop));

    partial void OnKindChanged(SourceKind value)
    {
        OnPropertyChanged(nameof(Type));
        OnPropertyChanged(nameof(IconPath));
        OnPropertyChanged(nameof(IsTextSource));
        OnPropertyChanged(nameof(IsImageSource));
        OnPropertyChanged(nameof(IsLoopable));
        OnPropertyChanged(nameof(IsColorSource));
        OnPropertyChanged(nameof(IsCustomSource));
        OnPropertyChanged(nameof(HasTextStyle));
        OnPropertyChanged(nameof(TextEditLabel));
    }
}
