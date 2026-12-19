using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using CastorApplication.Models.Studio;
using CastorApplication.Services;
using CastorApplication.Services.Dialogs;
using CastorApplication.ViewModels.CustomSources;
using CastorApplication.ViewModels.Multicam;
using CastorApplication.ViewModels.Scenes;
using CastorApplication.ViewModels.Settings;
using CastorApplication.ViewModels.Studio;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CastorApplication.ViewModels.Shell;

public enum MainPageKind
{
    Studio,
    Multicam,
    Scenes,
    Settings
}

public partial class MainViewModel : ViewModelBase
{
    private readonly StudioViewModel _studioViewModel;
    private readonly StudioDockViewModel _studioDockViewModel;
    private readonly MulticamViewModel _multicamViewModel;
    private readonly ScenesViewModel _scenesViewModel;
    private readonly SettingsViewModel _settingsViewModel;
    private readonly StudioWorkspaceViewModel _workspace;
    private readonly IClassicDesktopStyleApplicationLifetime _desktop;
    private readonly StatusMessageService _messages;
    private readonly IUnsavedScenesDialogService _unsavedScenesDialog;
    private readonly CustomSourceHost? _customSources;
    private readonly int _fixedPanelCount;

    // The menu bar's "Panneaux" entries. Choosing one goes to the Studio page first, since that
    // is where the panel it brings back lives.
    public ObservableCollection<StudioPanelEntry> PanelMenu { get; }

    public string GlobalStatusText => _workspace.IsStreaming
        ? "EN DIRECT"
        : IsRecordingPaused ? "PAUSE" : _workspace.IsRecording ? "REC" : "OFFLINE";
    // Colours come from the "session-state" styles (Controls.axaml), so they follow the theme.
    public bool IsOnAir => _workspace.IsStreaming || _workspace.IsRecording;
    public bool IsRecordingPaused => _workspace.RecordingState == RecordingState.Paused;
    // What the on-air indicators show as paused: a paused recording does not pause a live.
    public bool IsSessionPaused => IsRecordingPaused && !_workspace.IsStreaming;

    // Window-wide shortcut (MainWindow.axaml): pause / resume works from every workspace.
    public IRelayCommand TogglePauseRecordingCommand => _studioViewModel.TogglePauseRecordingCommand;

    // The scene going out, next to the status badge so it reads from every workspace. Shown,
    // not picked: the choice stays with the Studio's "Scène active" selector.
    public SceneItemViewModel? ActiveScene => _workspace.ActiveScene;

    [ObservableProperty] private ViewModelBase? _currentPage;
    [ObservableProperty] private MainPageKind _currentPageKind;

    public bool IsStudioActive => CurrentPageKind == MainPageKind.Studio;
    public bool IsMulticamActive => CurrentPageKind == MainPageKind.Multicam;
    public bool IsScenesActive => CurrentPageKind == MainPageKind.Scenes;
    public bool IsSettingsActive => CurrentPageKind == MainPageKind.Settings;

    internal MainViewModel(
        StudioViewModel studioViewModel,
        StudioDockViewModel studioDockViewModel,
        MulticamViewModel multicamViewModel,
        ScenesViewModel scenesViewModel,
        SettingsViewModel settingsViewModel,
        StudioWorkspaceViewModel workspace,
        IClassicDesktopStyleApplicationLifetime desktop,
        StatusMessageService messages,
        IUnsavedScenesDialogService unsavedScenesDialog,
        CustomSourceHost? customSources = null)
    {
        _messages = messages;
        _unsavedScenesDialog = unsavedScenesDialog;
        _studioViewModel = studioViewModel;
        _studioDockViewModel = studioDockViewModel;
        _multicamViewModel = multicamViewModel;
        _scenesViewModel = scenesViewModel;
        _settingsViewModel = settingsViewModel;
        _workspace = workspace;
        _desktop = desktop;
        _workspace.PropertyChanged += OnWorkspacePropertyChanged;

        // The go-live panel's "Connecter un compte": straight to the accounts section. Leaving
        // Settings then returns to the Studio, where the panel shows the connected account.
        _studioViewModel.AccountSettingsRequested += (_, _) =>
        {
            ShowSettings();
            _settingsViewModel.ShowAccounts();
        };

        _studioViewModel.ScenesPageRequested += (_, _) => ShowScenes();
        _multicamViewModel.ScenesPageRequested += (_, _) => ShowScenes();

        PanelMenu =
        [
            .. _studioDockViewModel.Panels.Select(panel =>
                new StudioPanelEntry(panel.Title, new RelayCommand(() => ShowPanel(panel.Id)))),
        ];
        _fixedPanelCount = PanelMenu.Count;

        // Each custom source's panel is offered after the Studio's own, under the source's name.
        _customSources = customSources;
        if (_customSources != null)
        {
            _customSources.PanelRequested += (_, source) => ShowCustomSourcePanel(source.Source.Id);
            ((INotifyCollectionChanged)_customSources.Sources).CollectionChanged += (_, _) => RefreshCustomPanelMenu();
            RefreshCustomPanelMenu();
        }

        ShowStudio();
    }

    private void RefreshCustomPanelMenu()
    {
        if (_customSources is null) return;

        while (PanelMenu.Count > _fixedPanelCount) PanelMenu.RemoveAt(PanelMenu.Count - 1);
        foreach (var source in _customSources.Sources)
        {
            source.PropertyChanged -= OnCustomSourcePropertyChanged;
            source.PropertyChanged += OnCustomSourcePropertyChanged;
            var id = source.Source.Id;
            PanelMenu.Add(new StudioPanelEntry(source.Name, new RelayCommand(() => ShowCustomSourcePanel(id))));
        }
    }

    private void OnCustomSourcePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CustomSourceViewModel.Name)) RefreshCustomPanelMenu();
    }

    private void ShowCustomSourcePanel(Guid sourceId)
    {
        ShowStudio();
        _studioDockViewModel.ShowCustomSourcePanel(sourceId);
    }

    [RelayCommand]
    private void ShowStudio()
    {
        _studioViewModel.RefreshOutputInfo();
        CurrentPage = _studioDockViewModel;
        CurrentPageKind = MainPageKind.Studio;
    }

    [RelayCommand]
    private void ShowMulticam()
    {
        CurrentPage = _multicamViewModel;
        CurrentPageKind = MainPageKind.Multicam;
    }

    [RelayCommand]
    private void ShowScenes()
    {
        CurrentPage = _scenesViewModel;
        CurrentPageKind = MainPageKind.Scenes;
    }

    [RelayCommand]
    private void ShowSettings()
    {
        CurrentPage = _settingsViewModel;
        CurrentPageKind = MainPageKind.Settings;
    }

    // Settings is configuration, not a place to work in: leaving it goes back to the workspace
    // the operator came from, whatever opened it (the gear, the menu bar).
    private MainPageKind _lastWorkspace = MainPageKind.Studio;

    // The top bar gear: opens Settings, or closes it when it is already open.
    [RelayCommand]
    private void ToggleSettings()
    {
        if (IsSettingsActive) CloseSettings();
        else ShowSettings();
    }

    [RelayCommand(CanExecute = nameof(IsSettingsActive))]
    private void CloseSettings()
    {
        if (!IsSettingsActive) return;

        switch (_lastWorkspace)
        {
            case MainPageKind.Multicam: ShowMulticam(); break;
            case MainPageKind.Scenes: ShowScenes(); break;
            default: ShowStudio(); break;
        }
    }

    // Menu bar entries for the Scenes page's import/export: the logic stays in ScenesViewModel.
    // The Scenes page is shown first so the imported scenes and the result message are visible.
    [RelayCommand]
    private Task ImportScenes()
    {
        ShowScenes();
        return _scenesViewModel.ImportScenesCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private Task ExportScenes()
    {
        ShowScenes();
        return _scenesViewModel.ExportScenesCommand.ExecuteAsync(null);
    }

    // Closing the main window rather than shutting down: every way out goes through
    // MainWindow.OnClosing, and so through ConfirmCloseAsync.
    [RelayCommand]
    private void Quit() => _desktop.MainWindow?.Close();

    // The layout was read before the scenes: panels of custom sources deleted since are dropped
    // only now that the scenes say which ones still exist.
    public async Task LoadSavedScenesAsync()
    {
        await _scenesViewModel.LoadSavedScenesAsync();
        _studioDockViewModel.RemoveOrphanCustomSourcePanels();
    }

    // True when the app may close. With unsaved scene changes the operator chooses; a failed
    // save keeps the app open, on the Scenes page where the error is shown.
    public async Task<bool> ConfirmCloseAsync()
    {
        if (!_scenesViewModel.HasUnsavedSceneChanges) return true;

        switch (await _unsavedScenesDialog.AskAsync())
        {
            case UnsavedScenesChoice.DontSave:
                return true;
            case UnsavedScenesChoice.Save:
                // The page first: changing page clears its messages, and a failure must stay visible.
                ShowScenes();
                return await _scenesViewModel.SaveScenesAsync();
            default:
                return false;
        }
    }

    public void ApplyScreenSize(Size screenSize) => _studioDockViewModel.ApplyScreenSize(screenSize);

    public void PresentFloatingPanels() => _studioDockViewModel.PresentFloatingPanels();

    private void ShowPanel(string id)
    {
        ShowStudio();
        _studioDockViewModel.ShowPanel(id);
    }

    // Brings every panel home in one go, detached windows included. Its own menu entry rather
    // than one more line among the panel names: this is what someone reaches for when the
    // workspace has lost its panels, and a recovery buried in a list is one nobody finds.
    [RelayCommand]
    private void RestoreAllPanels()
    {
        ShowStudio();
        _studioDockViewModel.ResetLayout();
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(StudioWorkspaceViewModel.ActiveScene))
        {
            OnPropertyChanged(nameof(ActiveScene));
            return;
        }

        if (e.PropertyName is not (nameof(StudioWorkspaceViewModel.RecordingState) or nameof(StudioWorkspaceViewModel.IsStreaming))) return;
        OnPropertyChanged(nameof(GlobalStatusText));
        OnPropertyChanged(nameof(IsOnAir));
        OnPropertyChanged(nameof(IsRecordingPaused));
        OnPropertyChanged(nameof(IsSessionPaused));
    }

    partial void OnCurrentPageKindChanged(MainPageKind value)
    {
        if (value != MainPageKind.Settings) _lastWorkspace = value;
        CloseSettingsCommand.NotifyCanExecuteChanged();
        // A message belongs to the page it was shown on: coming back must not find it there.
        _messages.ClearAll();

        OnPropertyChanged(nameof(IsStudioActive));
        OnPropertyChanged(nameof(IsMulticamActive));
        OnPropertyChanged(nameof(IsScenesActive));
        OnPropertyChanged(nameof(IsSettingsActive));
    }
}
