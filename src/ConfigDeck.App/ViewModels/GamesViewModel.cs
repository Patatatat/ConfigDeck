using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConfigDeck.App.Services;
using ConfigDeck.Core.Models;

namespace ConfigDeck.App.ViewModels;

public sealed partial class EditableConfigFileRow : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    [ObservableProperty] private string _label = string.Empty;
    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private ConfigFormat _format = ConfigFormat.Auto;
    [ObservableProperty] private bool _isRequired = true;
}

public sealed class GameCardItem
{
    public required Game Game { get; init; }
    public string ActiveProfileName { get; init; } = "None";
    public int ProfileCount { get; init; }
    public FileSyncStatus SyncStatus { get; init; } = FileSyncStatus.NoActiveProfile;
    public Bitmap? IconBitmap { get; init; }
    public bool HasIcon => IconBitmap is not null;

    public string SyncBadgeText => SyncStatus switch
    {
        FileSyncStatus.InSync => "In Sync",
        FileSyncStatus.ModifiedExternally => "External Change",
        FileSyncStatus.Missing => "Missing File",
        FileSyncStatus.Inaccessible => "Access Error",
        _ => "No Active Profile"
    };
}

public sealed partial class GamesViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly MainWindowViewModel _shell;
    private List<GameCardItem> _allCards = [];

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _isEditorOpen;
    [ObservableProperty] private bool _isEditingExisting;
    [ObservableProperty] private bool _hasGames;
    [ObservableProperty] private string _editorTitle = "Add Game";
    [ObservableProperty] private string? _editingGameId;
    [ObservableProperty] private string _formName = string.Empty;
    [ObservableProperty] private string _formInstallDirectory = string.Empty;
    [ObservableProperty] private string _formIconPath = string.Empty;
    [ObservableProperty] private string _formNotes = string.Empty;

    public ObservableCollection<GameCardItem> Games { get; } = [];
    public ObservableCollection<EditableConfigFileRow> FormConfigFiles { get; } = [];
    public IReadOnlyList<ConfigFormat> AvailableFormats { get; } = Enum.GetValues<ConfigFormat>();

    public GamesViewModel(AppServices services, MainWindowViewModel shell)
    {
        _services = services;
        _shell = shell;
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    public override async Task LoadAsync()
    {
        var games = await _services.GameManager.GetAllGamesAsync();
        var profiles = await _services.ProfileManager.GetAllProfilesAsync();
        var changes = await _services.ChangeDetectionService.DetectChangesForAllGamesAsync();

        var profileGroups = profiles.GroupBy(p => p.GameId).ToDictionary(g => g.Key, g => g.ToList());
        var changeGroups = changes.GroupBy(c => c.GameId).ToDictionary(g => g.Key, g => g.ToList());

        _allCards = games.Select(game =>
        {
            var gProfiles = profileGroups.GetValueOrDefault(game.Id) ?? [];
            var active = gProfiles.FirstOrDefault(p => p.Id == game.ActiveProfileId);
            var gChanges = changeGroups.GetValueOrDefault(game.Id) ?? [];

            var status = FileSyncStatus.NoActiveProfile;
            if (gChanges.Any(c => c.Status == FileSyncStatus.Inaccessible)) status = FileSyncStatus.Inaccessible;
            else if (gChanges.Any(c => c.Status == FileSyncStatus.Missing)) status = FileSyncStatus.Missing;
            else if (gChanges.Any(c => c.Status == FileSyncStatus.ModifiedExternally)) status = FileSyncStatus.ModifiedExternally;
            else if (gChanges.Any(c => c.Status == FileSyncStatus.InSync)) status = FileSyncStatus.InSync;

            return new GameCardItem
            {
                Game = game,
                ActiveProfileName = active?.Name ?? "None",
                ProfileCount = gProfiles.Count,
                SyncStatus = status,
                IconBitmap = TryLoadBitmap(game.IconPath)
            };
        }).ToList();

        ApplyFilter();
    }

    private void ApplyFilter()
    {
        Games.Clear();
        var q = SearchQuery.Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _allCards
            : _allCards.Where(c => c.Game.Name.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        foreach (var card in filtered)
        {
            Games.Add(card);
        }
        HasGames = _allCards.Count > 0;
    }

    [RelayCommand]
    private void OpenAddGame()
    {
        IsEditingExisting = false;
        EditingGameId = null;
        EditorTitle = "Add Game";
        FormName = string.Empty;
        FormInstallDirectory = string.Empty;
        FormIconPath = string.Empty;
        FormNotes = string.Empty;
        FormConfigFiles.Clear();
        FormConfigFiles.Add(new EditableConfigFileRow { Label = "Main Config" });
        IsEditorOpen = true;
    }

    [RelayCommand]
    private void OpenEditGame(GameCardItem card)
    {
        IsEditingExisting = true;
        EditingGameId = card.Game.Id;
        EditorTitle = $"Edit {card.Game.Name}";
        FormName = card.Game.Name;
        FormInstallDirectory = card.Game.InstallDirectory;
        FormIconPath = card.Game.IconPath ?? string.Empty;
        FormNotes = card.Game.Notes;
        FormConfigFiles.Clear();
        foreach (var f in card.Game.ConfigFiles)
        {
            FormConfigFiles.Add(new EditableConfigFileRow
            {
                Id = f.Id,
                Label = f.Label,
                FilePath = f.FilePath,
                Format = f.Format,
                IsRequired = f.IsRequired
            });
        }
        if (FormConfigFiles.Count == 0)
        {
            FormConfigFiles.Add(new EditableConfigFileRow { Label = "Main Config" });
        }
        IsEditorOpen = true;
    }

    [RelayCommand]
    private void CancelEditor() => IsEditorOpen = false;

    [RelayCommand]
    private void AddConfigFileRow()
    {
        FormConfigFiles.Add(new EditableConfigFileRow
        {
            Label = $"Config {FormConfigFiles.Count + 1}",
            Format = ConfigFormat.Auto,
            IsRequired = true
        });
    }

    [RelayCommand]
    private void RemoveConfigFileRow(EditableConfigFileRow row) => FormConfigFiles.Remove(row);

    [RelayCommand]
    private async Task BrowseInstallDirectoryAsync()
    {
        var dir = await _services.Dialogs.PickFolderAsync("Select Game Installation Directory");
        if (!string.IsNullOrWhiteSpace(dir))
        {
            FormInstallDirectory = dir;
        }
    }

    [RelayCommand]
    private async Task BrowseIconAsync()
    {
        var path = await _services.Dialogs.PickOpenFileAsync(
            "Select Game Icon or Cover Image",
            [new FilePickerFileType("Images") { Patterns = ["*.png", "*.jpg", "*.jpeg", "*.ico", "*.webp", "*.bmp"] }]);
        if (!string.IsNullOrWhiteSpace(path))
        {
            FormIconPath = path;
        }
    }

    [RelayCommand]
    private async Task BrowseConfigFileAsync(EditableConfigFileRow row)
    {
        var path = await _services.Dialogs.PickOpenFileAsync("Select Game Configuration File");
        if (!string.IsNullOrWhiteSpace(path))
        {
            row.FilePath = path;
            if (string.IsNullOrWhiteSpace(row.Label) || row.Label.StartsWith("Config ", StringComparison.Ordinal) || row.Label == "Main Config")
            {
                row.Label = Path.GetFileNameWithoutExtension(path);
            }
        }
    }

    [RelayCommand]
    private async Task SaveGameAsync()
    {
        var validRows = FormConfigFiles
            .Where(r => !string.IsNullOrWhiteSpace(r.FilePath))
            .Select(r => new GameConfigFile
            {
                Id = r.Id,
                Label = r.Label,
                FilePath = r.FilePath,
                Format = r.Format,
                IsRequired = r.IsRequired
            })
            .ToList();

        if (IsEditingExisting && !string.IsNullOrEmpty(EditingGameId))
        {
            var existing = await _services.GameManager.GetGameByIdAsync(EditingGameId);
            if (existing is null)
            {
                _services.Notifications.Show("Game no longer exists.", ToastKind.Error);
                return;
            }
            existing.Name = FormName;
            existing.InstallDirectory = FormInstallDirectory;
            existing.IconPath = string.IsNullOrWhiteSpace(FormIconPath) ? null : FormIconPath;
            existing.Notes = FormNotes;
            existing.ConfigFiles = validRows;

            var res = await _services.GameManager.UpdateGameAsync(existing);
            _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
            if (!res.Success) return;
        }
        else
        {
            var res = await _services.GameManager.AddGameAsync(
                FormName, FormInstallDirectory, FormIconPath, FormNotes, validRows);
            _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
            if (!res.Success) return;
        }

        IsEditorOpen = false;
        await _services.ChangeDetectionService.StartMonitoringAsync();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RemoveGameAsync(GameCardItem card)
    {
        var settings = await _services.Repository.GetSettingsAsync();
        if (settings.ConfirmBeforeDelete)
        {
            var confirmed = await _services.Dialogs.ConfirmAsync(
                $"Remove {card.Game.Name}?",
                "This removes the game and its ConfigDeck profiles from the local database. Your actual game files and backups will NOT be deleted.",
                "Remove Game",
                isDanger: true);
            if (!confirmed) return;
        }

        var res = await _services.GameManager.RemoveGameAsync(card.Game.Id);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        await _services.ChangeDetectionService.StartMonitoringAsync();
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ManageProfilesAsync(GameCardItem card) =>
        await _shell.OpenProfilesForGameAsync(card.Game.Id);

    [RelayCommand]
    private async Task CreateManualBackupAsync(GameCardItem card)
    {
        var res = await _services.BackupManager.CreateBackupAsync(
            card.Game.Id, BackupTrigger.Manual, card.Game.ActiveProfileId, notes: "Manual backup from My Games.");
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
    }

    private static Bitmap? TryLoadBitmap(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }
        try
        {
            return new Bitmap(path);
        }
        catch
        {
            return null;
        }
    }
}
