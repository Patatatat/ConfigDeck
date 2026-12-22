using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConfigDeck.App.Services;
using ConfigDeck.Core.Models;

namespace ConfigDeck.App.ViewModels;

public sealed partial class BackupListItem : ObservableObject
{
    public required BackupRecord Record { get; init; }
    [ObservableProperty] private string _integrityStatus = "Unchecked";
    [ObservableProperty] private bool _integrityChecked;
    [ObservableProperty] private bool _isIntegrityValid = true;
}

public sealed class GameFilterOption
{
    public string? GameId { get; init; }
    public string DisplayName { get; init; } = "All Games";
    public override string ToString() => DisplayName;
}

public sealed partial class BackupsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    [ObservableProperty] private GameFilterOption? _selectedFilter;
    [ObservableProperty] private Game? _manualBackupGame;
    [ObservableProperty] private string _manualBackupNotes = string.Empty;
    [ObservableProperty] private bool _hasBackups;
    [ObservableProperty] private bool _hasGames;

    public ObservableCollection<GameFilterOption> FilterOptions { get; } = [];
    public ObservableCollection<Game> Games { get; } = [];
    public ObservableCollection<BackupListItem> Backups { get; } = [];

    public BackupsViewModel(AppServices services)
    {
        _services = services;
    }

    partial void OnSelectedFilterChanged(GameFilterOption? value)
    {
        _ = LoadBackupsOnlyAsync();
    }

    public override async Task LoadAsync()
    {
        var prevFilterId = SelectedFilter?.GameId;
        var prevManualGameId = ManualBackupGame?.Id;

        var games = await _services.GameManager.GetAllGamesAsync();
        Games.Clear();
        FilterOptions.Clear();
        FilterOptions.Add(new GameFilterOption { GameId = null, DisplayName = "All Games" });

        foreach (var g in games)
        {
            Games.Add(g);
            FilterOptions.Add(new GameFilterOption { GameId = g.Id, DisplayName = g.Name });
        }

        HasGames = Games.Count > 0;
        SelectedFilter = FilterOptions.FirstOrDefault(f => f.GameId == prevFilterId) ?? FilterOptions[0];
        ManualBackupGame = Games.FirstOrDefault(g => g.Id == prevManualGameId) ?? Games.FirstOrDefault();

        await LoadBackupsOnlyAsync();
    }

    private async Task LoadBackupsOnlyAsync()
    {
        Backups.Clear();
        var list = await _services.BackupManager.GetBackupsAsync(SelectedFilter?.GameId);
        foreach (var b in list)
        {
            Backups.Add(new BackupListItem { Record = b });
        }
        HasBackups = Backups.Count > 0;
    }

    [RelayCommand]
    private async Task CreateManualBackupAsync()
    {
        if (ManualBackupGame is null)
        {
            _services.Notifications.Show("Select a game first.", ToastKind.Warning);
            return;
        }

        var res = await _services.BackupManager.CreateBackupAsync(
            ManualBackupGame.Id,
            BackupTrigger.Manual,
            ManualBackupGame.ActiveProfileId,
            notes: string.IsNullOrWhiteSpace(ManualBackupNotes) ? "Manual user backup." : ManualBackupNotes.Trim());

        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        if (res.Success)
        {
            ManualBackupNotes = string.Empty;
            await LoadBackupsOnlyAsync();
        }
    }

    [RelayCommand]
    private async Task VerifyIntegrityAsync(BackupListItem item)
    {
        var result = await _services.BackupManager.VerifyBackupIntegrityAsync(item.Record.Id);
        item.IntegrityChecked = true;
        item.IsIntegrityValid = result.IsValid;
        item.IntegrityStatus = result.IsValid ? "Verified OK" : "Corrupted / Missing";
        _services.Notifications.Show(result.Message, result.IsValid ? ToastKind.Success : ToastKind.Error);
    }

    [RelayCommand]
    private async Task RestoreBackupAsync(BackupListItem item)
    {
        var confirmed = await _services.Dialogs.ConfirmAsync(
            $"Restore backup for {item.Record.GameName}?",
            $"ConfigDeck will create a safety backup of the current live files before restoring this {item.Record.Trigger} backup from {item.Record.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}.",
            "Restore Backup",
            isDanger: false);
        if (!confirmed) return;

        var res = await _services.BackupManager.RestoreBackupAsync(item.Record.Id);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        if (res.Warnings.Count > 0)
        {
            _services.Notifications.Show(string.Join(" ", res.Warnings), ToastKind.Warning);
        }
        await LoadBackupsOnlyAsync();
    }

    [RelayCommand]
    private async Task DeleteBackupAsync(BackupListItem item)
    {
        var settings = await _services.Repository.GetSettingsAsync();
        if (settings.ConfirmBeforeDelete)
        {
            var confirmed = await _services.Dialogs.ConfirmAsync(
                "Delete backup?",
                $"Permanently delete this {item.Record.Trigger} backup for '{item.Record.GameName}' from {item.Record.CreatedAtUtc.ToLocalTime():yyyy-MM-dd HH:mm}? This cannot be undone.",
                "Delete Backup",
                isDanger: true);
            if (!confirmed) return;
        }

        var res = await _services.BackupManager.DeleteBackupAsync(item.Record.Id);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        await LoadBackupsOnlyAsync();
    }
}
