using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConfigDeck.App.Services;
using ConfigDeck.Core.Models;

namespace ConfigDeck.App.ViewModels;

public sealed class ProfileListItem
{
    public required ConfigProfile Profile { get; init; }
    public bool IsActive { get; init; }
    public int SnapshotCount => Profile.Snapshots.Count;
}

public sealed partial class ProfilesViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly MainWindowViewModel _shell;

    [ObservableProperty] private Game? _selectedGame;
    [ObservableProperty] private bool _hasGames;
    [ObservableProperty] private bool _hasProfiles;
    [ObservableProperty] private bool _isCreatePanelOpen;
    [ObservableProperty] private bool _isRenamePanelOpen;
    [ObservableProperty] private string _newProfileName = string.Empty;
    [ObservableProperty] private string _newProfileDescription = string.Empty;
    [ObservableProperty] private string _newProfileCategory = "Custom";
    [ObservableProperty] private bool _captureFromLive = true;
    [ObservableProperty] private ConfigProfile? _renamingProfile;
    [ObservableProperty] private string _renameValue = string.Empty;
    [ObservableProperty] private string _renameDescription = string.Empty;
    [ObservableProperty] private string _renameCategory = "Custom";

    public ObservableCollection<Game> Games { get; } = [];
    public ObservableCollection<ProfileListItem> Profiles { get; } = [];
    public IReadOnlyList<string> CategoryPresets => ProfileCategories.Presets;

    public ProfilesViewModel(AppServices services, MainWindowViewModel shell)
    {
        _services = services;
        _shell = shell;
    }

    partial void OnSelectedGameChanged(Game? value)
    {
        _ = LoadProfilesForSelectedGameAsync();
    }

    public override async Task LoadAsync()
    {
        var prevId = SelectedGame?.Id;
        var games = await _services.GameManager.GetAllGamesAsync();
        Games.Clear();
        foreach (var g in games)
        {
            Games.Add(g);
        }
        HasGames = Games.Count > 0;
        SelectedGame = Games.FirstOrDefault(g => g.Id == prevId) ?? Games.FirstOrDefault();
        await LoadProfilesForSelectedGameAsync();
    }

    public async Task SelectGameAsync(string gameId)
    {
        await LoadAsync();
        SelectedGame = Games.FirstOrDefault(g => g.Id == gameId) ?? SelectedGame;
    }

    private async Task LoadProfilesForSelectedGameAsync()
    {
        Profiles.Clear();
        if (SelectedGame is null)
        {
            HasProfiles = false;
            return;
        }

        var freshGame = await _services.GameManager.GetGameByIdAsync(SelectedGame.Id);
        var activeId = freshGame?.ActiveProfileId ?? SelectedGame.ActiveProfileId;
        var list = await _services.ProfileManager.GetProfilesForGameAsync(SelectedGame.Id);

        foreach (var p in list)
        {
            Profiles.Add(new ProfileListItem
            {
                Profile = p,
                IsActive = p.Id == activeId
            });
        }
        HasProfiles = Profiles.Count > 0;
    }

    [RelayCommand]
    private void OpenCreateProfile(string? presetCategory = null)
    {
        if (SelectedGame is null) return;
        NewProfileCategory = string.IsNullOrWhiteSpace(presetCategory) ? "Custom" : presetCategory;
        NewProfileName = string.IsNullOrWhiteSpace(presetCategory) ? string.Empty : presetCategory;
        NewProfileDescription = string.Empty;
        CaptureFromLive = true;
        IsRenamePanelOpen = false;
        IsCreatePanelOpen = true;
    }

    [RelayCommand]
    private void CancelPanels()
    {
        IsCreatePanelOpen = false;
        IsRenamePanelOpen = false;
    }

    [RelayCommand]
    private async Task CreateProfileAsync()
    {
        if (SelectedGame is null) return;

        var res = CaptureFromLive
            ? await _services.ProfileManager.CreateProfileFromLiveFilesAsync(
                SelectedGame.Id, NewProfileName, NewProfileDescription, NewProfileCategory)
            : await _services.ProfileManager.CreateBlankOrClonedProfileAsync(
                SelectedGame.Id, NewProfileName, NewProfileDescription, NewProfileCategory);

        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        if (res.Warnings.Count > 0)
        {
            _services.Notifications.Show(string.Join(" ", res.Warnings), ToastKind.Warning);
        }

        if (res.Success)
        {
            IsCreatePanelOpen = false;
            await LoadProfilesForSelectedGameAsync();
        }
    }

    [RelayCommand]
    private async Task DuplicateProfileAsync(ProfileListItem item)
    {
        var newName = $"{item.Profile.Name} (Copy)";
        var counter = 2;
        while (Profiles.Any(p => string.Equals(p.Profile.Name, newName, StringComparison.OrdinalIgnoreCase)))
        {
            newName = $"{item.Profile.Name} (Copy {counter++})";
        }

        var res = await _services.ProfileManager.DuplicateProfileAsync(item.Profile.Id, newName);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        await LoadProfilesForSelectedGameAsync();
    }

    [RelayCommand]
    private void BeginRename(ProfileListItem item)
    {
        RenamingProfile = item.Profile;
        RenameValue = item.Profile.Name;
        RenameDescription = item.Profile.Description;
        RenameCategory = item.Profile.Category;
        IsCreatePanelOpen = false;
        IsRenamePanelOpen = true;
    }

    [RelayCommand]
    private async Task ConfirmRenameAsync()
    {
        if (RenamingProfile is null) return;
        var res = await _services.ProfileManager.RenameProfileAsync(
            RenamingProfile.Id, RenameValue, RenameDescription, RenameCategory);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        if (res.Success)
        {
            IsRenamePanelOpen = false;
            await LoadProfilesForSelectedGameAsync();
        }
    }

    [RelayCommand]
    private async Task DeleteProfileAsync(ProfileListItem item)
    {
        var settings = await _services.Repository.GetSettingsAsync();
        if (settings.ConfirmBeforeDelete)
        {
            var confirmed = await _services.Dialogs.ConfirmAsync(
                $"Delete profile '{item.Profile.Name}'?",
                "This removes the saved profile from ConfigDeck. Your actual game configuration files and backups will NOT be deleted.",
                "Delete Profile",
                isDanger: true);
            if (!confirmed) return;
        }

        var res = await _services.ProfileManager.DeleteProfileAsync(item.Profile.Id);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        await LoadProfilesForSelectedGameAsync();
    }

    [RelayCommand]
    private async Task ApplyProfileAsync(ProfileListItem item)
    {
        if (SelectedGame is null) return;
        await _shell.ApplyProfileWithSafetyPromptsAsync(SelectedGame.Id, SelectedGame.Name, item.Profile.Id);
        await LoadProfilesForSelectedGameAsync();
    }

    [RelayCommand]
    private async Task EditProfileAsync(ProfileListItem item)
    {
        if (SelectedGame is null) return;
        await _shell.OpenEditorAsync(SelectedGame.Id, item.Profile.Id);
    }

    [RelayCommand]
    private async Task CompareProfileAsync(ProfileListItem item)
    {
        if (SelectedGame is null) return;
        await _shell.OpenCompareAsync(SelectedGame.Id, item.Profile.Id);
    }

    [RelayCommand]
    private async Task ExportBundleAsync(ProfileListItem item)
    {
        var safeName = string.Concat(item.Profile.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dest = await _services.Dialogs.PickSaveFileAsync(
            "Export Portable Profile Bundle",
            $"{safeName}.configdeck.json",
            "json");
        if (string.IsNullOrWhiteSpace(dest)) return;

        var res = await _services.ProfileManager.ExportProfileBundleAsync(item.Profile.Id, dest);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
    }

    [RelayCommand]
    private async Task ImportBundleAsync()
    {
        if (SelectedGame is null) return;
        var src = await _services.Dialogs.PickOpenFileAsync(
            "Import ConfigDeck Profile Bundle",
            [new FilePickerFileType("ConfigDeck Bundle") { Patterns = ["*.json"] }]);
        if (string.IsNullOrWhiteSpace(src)) return;

        var res = await _services.ProfileManager.ImportProfileBundleAsync(SelectedGame.Id, src);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        if (res.Warnings.Count > 0)
        {
            _services.Notifications.Show(string.Join(" ", res.Warnings), ToastKind.Warning);
        }
        await LoadProfilesForSelectedGameAsync();
    }
}
