using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConfigDeck.App.Services;
using ConfigDeck.Core.Models;

namespace ConfigDeck.App.ViewModels;

public sealed partial class SettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    [ObservableProperty] private int _maxAutoBackupsPerGame = 20;
    [ObservableProperty] private bool _enableExternalChangeMonitoring = true;
    [ObservableProperty] private int _changeScanIntervalSeconds = 10;
    [ObservableProperty] private bool _confirmBeforeDelete = true;
    [ObservableProperty] private string _backupDirectoryOverride = string.Empty;
    [ObservableProperty] private string _dataDirectory = string.Empty;
    [ObservableProperty] private string _databasePath = string.Empty;
    [ObservableProperty] private string _defaultBackupDirectory = string.Empty;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
    }

    public override async Task LoadAsync()
    {
        DataDirectory = _services.AppPaths.DataDirectory;
        DatabasePath = _services.AppPaths.DatabasePath;
        DefaultBackupDirectory = _services.AppPaths.DefaultBackupDirectory;

        var settings = await _services.Repository.GetSettingsAsync();
        MaxAutoBackupsPerGame = settings.MaxAutoBackupsPerGame;
        EnableExternalChangeMonitoring = settings.EnableExternalChangeMonitoring;
        ChangeScanIntervalSeconds = settings.ChangeScanIntervalSeconds;
        ConfirmBeforeDelete = settings.ConfirmBeforeDelete;
        BackupDirectoryOverride = settings.BackupDirectoryOverride ?? string.Empty;
    }

    [RelayCommand]
    private async Task BrowseBackupDirectoryAsync()
    {
        var dir = await _services.Dialogs.PickFolderAsync("Select Custom Backup Directory");
        if (!string.IsNullOrWhiteSpace(dir))
        {
            BackupDirectoryOverride = dir;
        }
    }

    [RelayCommand]
    private void ClearBackupOverride() => BackupDirectoryOverride = string.Empty;

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        var settings = new AppSettings
        {
            MaxAutoBackupsPerGame = Math.Clamp(MaxAutoBackupsPerGame, 1, 500),
            EnableExternalChangeMonitoring = EnableExternalChangeMonitoring,
            ChangeScanIntervalSeconds = Math.Clamp(ChangeScanIntervalSeconds, 2, 300),
            ConfirmBeforeDelete = ConfirmBeforeDelete,
            BackupDirectoryOverride = string.IsNullOrWhiteSpace(BackupDirectoryOverride)
                ? null
                : BackupDirectoryOverride.Trim()
        };

        await _services.Repository.SaveSettingsAsync(settings);
        await _services.ChangeDetectionService.StartMonitoringAsync();
        _services.Notifications.Show("Settings saved locally.", ToastKind.Success);
    }
}
