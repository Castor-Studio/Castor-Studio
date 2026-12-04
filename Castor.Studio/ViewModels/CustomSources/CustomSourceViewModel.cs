using System.ComponentModel;
using System.Text.Json.Nodes;
using CastorApplication.Models.Studio;
using CastorApplication.ViewModels.Scenes;
using CommunityToolkit.Mvvm.ComponentModel;

namespace CastorApplication.ViewModels.CustomSources;

/// <summary>
/// One custom source of a scene, alive for as long as the source is: it owns the source's state,
/// turns it into the text the engine draws, and is what the source's dock controls.
/// </summary>
/// <remarks>
/// What a kind keeps falls in two parts. Settings (a timer's mode or format) are part of the scene:
/// <see cref="CommitSettings"/> writes them on the source, and they are saved and exported with
/// it. Live state (a timer's running time) changes on its own: <see cref="CommitState"/> hands it
/// to <see cref="CustomSourceHost"/>, which keeps it apart so it survives a restart without the
/// scenes ever looking modified. The text itself is never saved: it is computed again.
/// </remarks>
public abstract partial class CustomSourceViewModel : ViewModelBase, IDisposable
{
    // What the engine refused last, if anything: the dock shows it.
    [ObservableProperty] private string _error = "";

    protected CustomSourceViewModel(CustomSourceType type, CustomSourceContext context)
    {
        Type = type;
        Source = context.Source;
        Time = context.Time;
        Source.PropertyChanged += OnSourcePropertyChanged;
    }

    public CustomSourceType Type { get; }
    public SourceItemViewModel Source { get; }

    // The dock is titled after the source, and follows its renames.
    public string Name => Source.Name;

    protected TimeProvider Time { get; }

    /// <summary>The text to show now.</summary>
    public abstract string Format();

    /// <summary>
    /// How often the text can change with nobody touching anything (a running timer), so the
    /// host knows how often to compute it again. Null while it only changes on a command.
    /// </summary>
    public virtual TimeSpan? RefreshInterval => null;

    /// <summary>
    /// Whether the source shows in its scene, as the scene item's visibility: a kind that comes and
    /// goes (a lower third) hides without losing its text. Most kinds always show.
    /// </summary>
    public virtual bool IsShown => true;

    /// <summary>
    /// Called on every tick, before the text is computed again: a kind whose state moves on its
    /// own (a countdown reaching zero) settles it here, so <see cref="Format"/> stays a pure read.
    /// </summary>
    protected internal virtual void Advance()
    {
    }

    /// <summary>The settings to save with the scene.</summary>
    public abstract JsonObject SaveSettings();

    /// <summary>The live state to keep across a restart, or null when there is none.</summary>
    public virtual JsonObject? SaveState() => null;

    /// <summary>
    /// Takes back what <see cref="SaveState"/> returned before the restart. Called once, before
    /// the first text is computed; anything unreadable is the kind's to ignore.
    /// </summary>
    public virtual void RestoreState(JsonObject state)
    {
    }

    // Raised when the text may have changed, or how often it changes.
    internal event EventHandler? DisplayChanged;

    // Raised when the live state changed and should be kept.
    internal event EventHandler? StateChanged;

    /// <summary>The text may have changed: it is computed again and sent if it did.</summary>
    protected void InvalidateDisplay() => DisplayChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>The settings changed: they are written on the source, to be saved with the scene.</summary>
    protected void CommitSettings()
    {
        Source.CustomSource = new CustomSourceDefinition { Type = Type.Key, Settings = SaveSettings() };
        InvalidateDisplay();
    }

    /// <summary>The live state changed: it is kept for the next launch.</summary>
    protected void CommitState()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
        InvalidateDisplay();
    }

    private void OnSourcePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SourceItemViewModel.Name)) OnPropertyChanged(nameof(Name));
    }

    public virtual void Dispose()
    {
        Source.PropertyChanged -= OnSourcePropertyChanged;
        GC.SuppressFinalize(this);
    }
}
