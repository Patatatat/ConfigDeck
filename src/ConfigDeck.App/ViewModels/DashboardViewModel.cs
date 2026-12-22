using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConfigDeck.App.Services;
using ConfigDeck.Core.Models;

namespace ConfigDeck.App.ViewModels;

public sealed partial class DashboardGameRow : ObservableObject
{
    public required Game Game { get; init; }
    public string ActiveProfileName { get; set; } = "None";
    public FileSyncStatus OverallStatus { get; set; } = FileSyncStatus.NoActiveProfile;
    public string StatusLabel => OverallStatus switch
    {
        FileSyncStatus.InSync => "In Sync",
        FileSyncStatus.ModifiedExternally => "Changed",
        FileSyncStatus.Missing => "Missing",
        FileSyncStatus.Inaccessible => "Access Error",
        _ => "No Active Profile"
    };

    public ObservableCollection<ConfigProfile> Profiles { get; } = [];

    [ObservableProperty]
    private ConfigProfile? _selectedProfile;
}

public sealed partial class DashboardViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly MainWindowViewModel _shell;

    [ObservableProperty] private int _totalGames;
    [ObservableProperty] private int _totalProfiles;
    [ObservableProperty] private int _totalBackups;
    [ObservableProperty] private int _alertCount;
    [ObservableProperty] private bool _hasAlerts;
    [ObservableProperty] private bool _hasGames;
    [ObservableProperty] private bool _hasActivity;
    [ObservableProperty] private bool _isScanning;

    public ObservableCollection<ChangeDetectionItem> Alerts { get; } = [];
    public ObservableCollection<DashboardGameRow> QuickSwitchGames { get; } = [];
    public ObservableCollection<ActivityLogEntry> RecentActivity { get; } = [];

    public DashboardViewModel(AppServices services, MainWindowViewModel shell)
    {
        _services = services;
        _shell = shell;
    }

    public override async Task LoadAsync()
    {
        IsScanning = true;
        try
        {
            var games = await _services.GameManager.GetAllGamesAsync();
            var profiles = await _services.ProfileManager.GetAllProfilesAsync();
            var backups = await _services.BackupManager.GetBackupsAsync();
            var changes = await _services.ChangeDetectionService.DetectChangesForAllGamesAsync();
            var activity = await _services.Repository.GetRecentActivityAsync(15);

            TotalGames = games.Count;
            TotalProfiles = profiles.Count;
            TotalBackups = backups.Count;
            HasGames = games.Count > 0;

            Alerts.Clear();
            foreach (var item in changes.Where(c =>
                         c.Status is FileSyncStatus.ModifiedExternally or FileSyncStatus.Missing or FileSyncStatus.Inaccessible))
            {
                Alerts.Add(item);
            }
            AlertCount = Alerts.Count;
            HasAlerts = Alerts.Count > 0;
            _shell.AlertCount = AlertCount;

            var profileGroups = profiles.GroupBy(p => p.GameId).ToDictionary(g => g.Key, g => g.ToList());
            var changeGroups = changes.GroupBy(c => c.GameId).ToDictionary(g => g.Key, g => g.ToList());

            QuickSwitchGames.Clear();
            foreach (var game in games)
            {
                var gameProfiles = profileGroups.GetValueOrDefault(game.Id) ?? [];
                var active = gameProfiles.FirstOrDefault(p => p.Id == game.ActiveProfileId);
                var gameChanges = changeGroups.GetValueOrDefault(game.Id) ?? [];

                var overall = FileSyncStatus.NoActiveProfile;
                if (gameChanges.Any(c => c.Status == FileSyncStatus.Inaccessible))
                    overall = FileSyncStatus.Inaccessible;
                else if (gameChanges.Any(c => c.Status == FileSyncStatus.Missing))
                    overall = FileSyncStatus.Missing;
                else if (gameChanges.Any(c => c.Status == FileSyncStatus.ModifiedExternally))
                    overall = FileSyncStatus.ModifiedExternally;
                else if (gameChanges.Any(c => c.Status == FileSyncStatus.InSync))
                    overall = FileSyncStatus.InSync;

                var row = new DashboardGameRow
                {
                    Game = game,
                    ActiveProfileName = active?.Name ?? "None",
                    OverallStatus = overall
                };
                foreach (var p in gameProfiles)
                {
                    row.Profiles.Add(p);
                }
                row.SelectedProfile = active ?? gameProfiles.FirstOrDefault();
                QuickSwitchGames.Add(row);
            }

            RecentActivity.Clear();
            foreach (var entry in activity)
            {
                RecentActivity.Add(entry);
            }
            HasActivity = RecentActivity.Count > 0;
        }
        catch (Exception ex)
        {
            _services.Notifications.Show($"Failed to refresh dashboard: {ex.Message}", ToastKind.Error);
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private Task ScanNowAsync() => LoadAsync();

    [RelayCommand]
    private void GoToGames() => _shell.Navigate("games");

    [RelayCommand]
    private async Task ApplyQuickProfileAsync(DashboardGameRow row)
    {
        if (row.SelectedProfile is null)
        {
            _services.Notifications.Show("Select a profile first.", ToastKind.Warning);
            return;
        }

        await _shell.ApplyProfileWithSafetyPromptsAsync(row.Game.Id, row.Game.Name, row.SelectedProfile.Id);
        await LoadAsync();
    }

    [RelayCommand]
    private async Task CompareAlertWithLiveAsync(ChangeDetectionItem alert)
    {
        await _shell.OpenCompareWithLiveAsync(alert.GameId, alert.ConfigFileId);
    }

    [RelayCommand]
    private async Task CaptureAlertToNewProfileAsync(ChangeDetectionItem alert)
    {
        var name = $"Captured {DateTime.Now:yyyy-MM-dd HHmm}";
        var res = await _services.ProfileManager.CreateProfileFromLiveFilesAsync(
            alert.GameId, name, "Captured from externally modified configuration files.", "Custom");
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        await LoadAsync();
    }
}
