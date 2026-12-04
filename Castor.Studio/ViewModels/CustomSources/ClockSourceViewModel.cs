using System.Text.Json.Nodes;
using CastorApplication.ViewModels.Scenes;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>A time zone the clock can follow, as the dock lists it.</summary>
/// <param name="Id">Empty for the computer's own time zone.</param>
public sealed record ClockZoneOption(string Id, string Label);

/// <summary>
/// The current time and / or date, in the computer's time zone or another one. Everything about
/// it is a setting: there is no live state, the wall clock is all it reads.
/// </summary>
public sealed class ClockSourceViewModel : CustomSourceViewModel
{
    public const string Key = "clock";

    public static CustomSourceType Kind { get; } = new(
        Key, "Horloge", SourceIcons.Clock,
        "L'heure et la date, ici ou dans un autre fuseau",
        (type, context) => new ClockSourceViewModel(type, context));

    // The text is computed again ten times a second: it changes within a tenth of a second of
    // the boundary, and is only sent when it did.
    private static readonly TimeSpan Refresh = TimeSpan.FromMilliseconds(100);

    private static readonly string[] SettingProperties =
    [
        nameof(SelectedZone), nameof(ZoneError), nameof(HasZoneError),
        nameof(ShowsTime), nameof(ShowsDate), nameof(ShowsDateAndTime), nameof(HasTime), nameof(HasDate),
        nameof(Use24Hour), nameof(Use12Hour), nameof(ShowSeconds), nameof(ShortDate), nameof(LongDate),
        nameof(Prefix), nameof(Suffix)
    ];

    private ClockSettings _settings;
    private TimeZoneInfo _zone;
    private string _zoneError = "";

    private ClockSourceViewModel(CustomSourceType type, CustomSourceContext context)
        : base(type, context)
    {
        _settings = ClockSettings.FromJson(context.Settings);
        _zone = ResolveZone(_settings.TimeZoneId);
        Zones =
        [
            new ClockZoneOption("", $"Heure locale ({Time.LocalTimeZone.DisplayName})"),
            .. TimeZoneInfo.GetSystemTimeZones().Select(zone => new ClockZoneOption(zone.Id, zone.DisplayName))
        ];
    }

    public ClockSettings Settings => _settings;

    public IReadOnlyList<ClockZoneOption> Zones { get; }

    public ClockZoneOption? SelectedZone
    {
        get => Zones.FirstOrDefault(zone => zone.Id == _settings.TimeZoneId);
        set
        {
            if (value != null) Change(_settings with { TimeZoneId = value.Id });
        }
    }

    // A scene saved on a computer that knows a time zone this one does not.
    public string ZoneError => _zoneError;
    public bool HasZoneError => _zoneError.Length > 0;

    // One per radio button: the one unchecked by another's click has nothing to do.
    public bool ShowsTime
    {
        get => _settings.Content == ClockContent.Time;
        set { if (value) Change(_settings with { Content = ClockContent.Time }); }
    }

    public bool ShowsDate
    {
        get => _settings.Content == ClockContent.Date;
        set { if (value) Change(_settings with { Content = ClockContent.Date }); }
    }

    public bool ShowsDateAndTime
    {
        get => _settings.Content == ClockContent.DateAndTime;
        set { if (value) Change(_settings with { Content = ClockContent.DateAndTime }); }
    }

    public bool HasTime => _settings.Content != ClockContent.Date;
    public bool HasDate => _settings.Content != ClockContent.Time;

    public bool Use24Hour
    {
        get => _settings.Use24Hour;
        set { if (value) Change(_settings with { Use24Hour = true }); }
    }

    public bool Use12Hour
    {
        get => !_settings.Use24Hour;
        set { if (value) Change(_settings with { Use24Hour = false }); }
    }

    public bool ShowSeconds
    {
        get => _settings.ShowSeconds;
        set => Change(_settings with { ShowSeconds = value });
    }

    public bool ShortDate
    {
        get => _settings.DateStyle == ClockDateStyle.Short;
        set { if (value) Change(_settings with { DateStyle = ClockDateStyle.Short }); }
    }

    public bool LongDate
    {
        get => _settings.DateStyle == ClockDateStyle.Long;
        set { if (value) Change(_settings with { DateStyle = ClockDateStyle.Long }); }
    }

    public string Prefix
    {
        get => _settings.Prefix;
        set => Change(_settings with { Prefix = value });
    }

    public string Suffix
    {
        get => _settings.Suffix;
        set => Change(_settings with { Suffix = value });
    }

    public override TimeSpan? RefreshInterval => Refresh;

    // Converting the instant, not adding an offset to it: a time zone with daylight saving time
    // changes offset at its transition, to the second.
    public override string Format() =>
        ClockText.Format(TimeZoneInfo.ConvertTime(Time.GetUtcNow(), _zone), _settings);

    public override JsonObject SaveSettings() => _settings.ToJson();

    private void Change(ClockSettings settings)
    {
        settings = settings.Normalized();
        if (settings == _settings) return;

        if (settings.TimeZoneId != _settings.TimeZoneId) _zone = ResolveZone(settings.TimeZoneId);
        _settings = settings;
        foreach (var name in SettingProperties) OnPropertyChanged(name);
        CommitSettings();
    }

    private TimeZoneInfo ResolveZone(string id)
    {
        _zoneError = "";
        if (id.Length == 0) return Time.LocalTimeZone;

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            _zoneError = $"Le fuseau « {id} » est inconnu de cet ordinateur : l'heure locale est affichée.";
            return Time.LocalTimeZone;
        }
    }
}
