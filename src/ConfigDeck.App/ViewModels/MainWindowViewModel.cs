using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConfigDeck.App.Services;

namespace ConfigDeck.App.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly AppServices _services;

    [ObservableProperty] private ViewModelBase _currentView;
    [ObservableProperty] private string _activePage = "dashboard";
    [ObservableProperty] private int _alertCount;

    public DashboardViewModel DashboardVm { get; }
    public GamesViewModel GamesVm { get; }
    public ProfilesViewModel ProfilesVm { get; }
    public ConfigEditorViewModel EditorVm { get; }
    public BackupsViewModel BackupsVm { get; }
    public SettingsViewModel SettingsVm { get; }

    public ObservableCollection<ToastMessage> Toasts => _services.Notifications.Toasts;

    public bool IsDashboardActive => ActivePage == "dashboard";
    public bool IsGamesActive => ActivePage == "games";
    public bool IsProfilesActive => ActivePage == "profiles";
    public bool IsEditorActive => ActivePage == "editor";
    public bool IsBackupsActive => ActivePage == "backups";
    public bool IsSettingsActive => ActivePage == "settings";
    public bool HasAlerts => AlertCount > 0;

    public MainWindowViewModel(AppServices services)
    {
        _services = services;

        DashboardVm = new DashboardViewModel(services, this);
        GamesVm = new GamesViewModel(services, this);
        ProfilesVm = new ProfilesViewModel(services, this);
        EditorVm = new ConfigEditorViewModel(services, this);
        BackupsVm = new BackupsViewModel(services);
        SettingsVm = new SettingsViewModel(services);

        _currentView = DashboardVm;

        _services.ChangeDetectionService.ChangesDetected += OnExternalChangesDetected;
    }

    partial void OnActivePageChanged(string value)
    {
        OnPropertyChanged(nameof(IsDashboardActive));
        OnPropertyChanged(nameof(IsGamesActive));
        OnPropertyChanged(nameof(IsProfilesActive));
        OnPropertyChanged(nameof(IsEditorActive));
        OnPropertyChanged(nameof(IsBackupsActive));
        OnPropertyChanged(nameof(IsSettingsActive));
    }

    partial void OnAlertCountChanged(int value) => OnPropertyChanged(nameof(HasAlerts));

    public async Task InitializeAsync()
    {
        await _services.ChangeDetectionService.StartMonitoringAsync();
        await DashboardVm.LoadAsync();
    }

    [RelayCommand]
    public void Navigate(string page)
    {
        ActivePage = page;
        CurrentView = page switch
        {
            "games" => GamesVm,
            "profiles" => ProfilesVm,
            "editor" => EditorVm,
            "backups" => BackupsVm,
            "settings" => SettingsVm,
            _ => DashboardVm
        };

        _ = CurrentView.LoadAsync();
    }

    [RelayCommand]
    private void DismissToast(string id) => _services.Notifications.Dismiss(id);

    public async Task OpenProfilesForGameAsync(string gameId)
    {
        ActivePage = "profiles";
        CurrentView = ProfilesVm;
        await ProfilesVm.SelectGameAsync(gameId);
    }

    public async Task OpenEditorAsync(string gameId, string profileId)
    {
        ActivePage = "editor";
        CurrentView = EditorVm;
        await EditorVm.OpenContextAsync(gameId, profileId, compareMode: false);
    }

    public async Task OpenCompareAsync(string gameId, string profileId)
    {
        ActivePage = "editor";
        CurrentView = EditorVm;
        await EditorVm.OpenContextAsync(gameId, profileId, compareMode: true);
    }

    public async Task OpenCompareWithLiveAsync(string gameId, string configFileId)
    {
        ActivePage = "editor";
        CurrentView = EditorVm;
        await EditorVm.OpenContextAsync(gameId, configFileId: configFileId, compareMode: true, compareWithLive: true);
    }

    public async Task ApplyProfileWithSafetyPromptsAsync(string gameId, string gameName, string profileId)
    {
        var result = await _services.ConfigApplier.ApplyProfileAsync(gameId, profileId, forceOverwriteExternalChanges: false);

        if (result.RequiresExternalChangeConfirmation)
        {
            var modifiedLabels = result.ExternalChanges.Select(c => $"{c.Label} ({c.Message})").ToList();
            var decision = await _services.Dialogs.PromptExternalChangeAsync(gameName, modifiedLabels);

            if (decision == ExternalChangeAction.BackupAndOverwrite)
            {
                result = await _services.ConfigApplier.ApplyProfileAsync(gameId, profileId, forceOverwriteExternalChanges: true);
            }
            else if (decision == ExternalChangeAction.CaptureAsNewProfile)
            {
                var capturedName = $"Captured {DateTime.Now:yyyy-MM-dd HHmm}";
                var captureRes = await _services.ProfileManager.CreateProfileFromLiveFilesAsync(
                    gameId, capturedName, "Saved before applying another profile.", "Custom");
                _services.Notifications.Show(captureRes.Message, captureRes.Success ? ToastKind.Success : ToastKind.Error);
                return;
            }
            else
            {
                _services.Notifications.Show("Profile switch cancelled. No files were modified.", ToastKind.Info);
                return;
            }
        }

        _services.Notifications.Show(result.Message, result.Success ? ToastKind.Success : ToastKind.Error);
        if (result.Warnings.Count > 0)
        {
            _services.Notifications.Show(string.Join(" ", result.Warnings), ToastKind.Warning);
        }
    }

    private void OnExternalChangesDetected(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            var changes = await _services.ChangeDetectionService.DetectChangesForAllGamesAsync();
            AlertCount = changes.Count(c =>
                c.Status is Core.Models.FileSyncStatus.ModifiedExternally
                    or Core.Models.FileSyncStatus.Missing
                    or Core.Models.FileSyncStatus.Inaccessible);

            if (IsDashboardActive)
            {
                await DashboardVm.LoadAsync();
            }
        });
    }
}
