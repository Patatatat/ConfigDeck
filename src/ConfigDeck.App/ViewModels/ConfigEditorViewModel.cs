using System.Collections.ObjectModel;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ConfigDeck.App.Services;
using ConfigDeck.Core.Models;
using ConfigDeck.Core.Utilities;

namespace ConfigDeck.App.ViewModels;

public sealed partial class EditableSettingRow : ObservableObject
{
    public string Section { get; init; } = string.Empty;
    public string Key { get; init; } = string.Empty;
    public int OccurrenceIndex { get; init; }
    public string OriginalValue { get; set; } = string.Empty;
    public string DisplaySection => string.IsNullOrEmpty(Section) ? "Global" : Section;

    [ObservableProperty] private string _value = string.Empty;
    public bool IsModified => !string.Equals(Value, OriginalValue, StringComparison.Ordinal);
}

public sealed class CompareSourceOption
{
    public string Id { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public bool IsLiveDisk { get; init; }
    public override string ToString() => DisplayName;
}

public sealed partial class ConfigEditorViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly MainWindowViewModel _shell;
    private List<EditableSettingRow> _allSettings = [];
    private List<DiffEntry> _allDiffEntries = [];
    private List<LineDiffEntry> _allLineDiffs = [];
    private string _loadedContent = string.Empty;
    private bool _suppressSelectionReload;

    [ObservableProperty] private Game? _selectedGame;
    [ObservableProperty] private ConfigProfile? _selectedProfile;
    [ObservableProperty] private GameConfigFile? _selectedConfigFile;
    [ObservableProperty] private ConfigFormat _effectiveFormat = ConfigFormat.Raw;
    [ObservableProperty] private bool _isCompareMode;
    [ObservableProperty] private bool _isVisualMode = true;
    [ObservableProperty] private bool _isStructuredSupported;
    [ObservableProperty] private string _rawEditorText = string.Empty;
    [ObservableProperty] private string _settingSearch = string.Empty;
    [ObservableProperty] private string _validationSummary = "Ready";
    [ObservableProperty] private bool _isValidationValid = true;
    [ObservableProperty] private string _newSettingSection = string.Empty;
    [ObservableProperty] private string _newSettingKey = string.Empty;
    [ObservableProperty] private string _newSettingValue = string.Empty;
    [ObservableProperty] private bool _hasSelection;

    // Compare mode state
    [ObservableProperty] private CompareSourceOption? _leftCompareSource;
    [ObservableProperty] private CompareSourceOption? _rightCompareSource;
    [ObservableProperty] private string _diffFilter = "All";
    [ObservableProperty] private string _diffSearch = string.Empty;
    [ObservableProperty] private int _changedCount;
    [ObservableProperty] private int _addedCount;
    [ObservableProperty] private int _removedCount;
    [ObservableProperty] private int _identicalCount;
    [ObservableProperty] private bool _isDiffStructured;

    public ObservableCollection<Game> Games { get; } = [];
    public ObservableCollection<ConfigProfile> Profiles { get; } = [];
    public ObservableCollection<GameConfigFile> ConfigFiles { get; } = [];
    public ObservableCollection<EditableSettingRow> FilteredSettings { get; } = [];
    public ObservableCollection<CompareSourceOption> CompareSources { get; } = [];
    public ObservableCollection<DiffEntry> FilteredDiffEntries { get; } = [];
    public ObservableCollection<LineDiffEntry> DiffLineEntries { get; } = [];
    public IReadOnlyList<string> DiffFilterOptions { get; } = ["All", "Changed", "Added", "Removed", "Identical"];

    public ConfigEditorViewModel(AppServices services, MainWindowViewModel shell)
    {
        _services = services;
        _shell = shell;
    }

    partial void OnSelectedGameChanged(Game? value)
    {
        if (!_suppressSelectionReload) _ = OnGameChangedAsync();
    }

    partial void OnSelectedProfileChanged(ConfigProfile? value)
    {
        if (!_suppressSelectionReload) _ = LoadCurrentSnapshotAsync();
    }

    partial void OnSelectedConfigFileChanged(GameConfigFile? value)
    {
        if (!_suppressSelectionReload)
        {
            _ = LoadCurrentSnapshotAsync();
            if (IsCompareMode) _ = RunComparisonAsync();
        }
    }

    partial void OnRawEditorTextChanged(string value) => ValidateRawText();
    partial void OnSettingSearchChanged(string value) => ApplySettingFilter();
    partial void OnLeftCompareSourceChanged(CompareSourceOption? value)
    {
        if (!_suppressSelectionReload && IsCompareMode) _ = RunComparisonAsync();
    }

    partial void OnRightCompareSourceChanged(CompareSourceOption? value)
    {
        if (!_suppressSelectionReload && IsCompareMode) _ = RunComparisonAsync();
    }

    partial void OnDiffFilterChanged(string value) => ApplyDiffFilter();
    partial void OnDiffSearchChanged(string value) => ApplyDiffFilter();

    public override async Task LoadAsync()
    {
        _suppressSelectionReload = true;
        try
        {
            var prevGameId = SelectedGame?.Id;
            var prevProfileId = SelectedProfile?.Id;
            var prevFileId = SelectedConfigFile?.Id;

            var games = await _services.GameManager.GetAllGamesAsync();
            Games.Clear();
            foreach (var g in games) Games.Add(g);

            SelectedGame = Games.FirstOrDefault(g => g.Id == prevGameId) ?? Games.FirstOrDefault();
            await RefreshGameDependentsAsync(prevProfileId, prevFileId);
        }
        finally
        {
            _suppressSelectionReload = false;
        }

        await LoadCurrentSnapshotAsync();
        if (IsCompareMode) await RunComparisonAsync();
    }

    public async Task OpenContextAsync(string gameId, string? profileId = null, string? configFileId = null, bool compareMode = false, bool compareWithLive = false)
    {
        IsCompareMode = compareMode;
        await LoadAsync();

        _suppressSelectionReload = true;
        try
        {
            SelectedGame = Games.FirstOrDefault(g => g.Id == gameId) ?? SelectedGame;
            await RefreshGameDependentsAsync(profileId, configFileId);

            if (compareWithLive)
            {
                var activeId = SelectedGame?.ActiveProfileId;
                LeftCompareSource = CompareSources.FirstOrDefault(s => s.Id == activeId)
                                    ?? CompareSources.FirstOrDefault(s => !s.IsLiveDisk);
                RightCompareSource = CompareSources.FirstOrDefault(s => s.IsLiveDisk);
            }
            else if (compareMode && CompareSources.Count >= 2)
            {
                LeftCompareSource = CompareSources.FirstOrDefault(s => s.Id == profileId) ?? CompareSources[0];
                RightCompareSource = CompareSources.FirstOrDefault(s => s.Id != LeftCompareSource.Id) ?? CompareSources[1];
            }
        }
        finally
        {
            _suppressSelectionReload = false;
        }

        await LoadCurrentSnapshotAsync();
        if (IsCompareMode) await RunComparisonAsync();
    }

    private async Task OnGameChangedAsync()
    {
        _suppressSelectionReload = true;
        try
        {
            await RefreshGameDependentsAsync(null, null);
        }
        finally
        {
            _suppressSelectionReload = false;
        }
        await LoadCurrentSnapshotAsync();
        if (IsCompareMode) await RunComparisonAsync();
    }

    private async Task RefreshGameDependentsAsync(string? preferProfileId, string? preferFileId)
    {
        Profiles.Clear();
        ConfigFiles.Clear();
        CompareSources.Clear();

        if (SelectedGame is null)
        {
            SelectedProfile = null;
            SelectedConfigFile = null;
            HasSelection = false;
            return;
        }

        var profiles = await _services.ProfileManager.GetProfilesForGameAsync(SelectedGame.Id);
        foreach (var p in profiles)
        {
            Profiles.Add(p);
            CompareSources.Add(new CompareSourceOption { Id = p.Id, DisplayName = p.Name, IsLiveDisk = false });
        }
        CompareSources.Add(new CompareSourceOption { Id = "__LIVE__", DisplayName = "Live Disk File", IsLiveDisk = true });

        foreach (var f in SelectedGame.ConfigFiles)
        {
            ConfigFiles.Add(f);
        }

        SelectedProfile = Profiles.FirstOrDefault(p => p.Id == preferProfileId)
                          ?? Profiles.FirstOrDefault(p => p.Id == SelectedGame.ActiveProfileId)
                          ?? Profiles.FirstOrDefault();
        SelectedConfigFile = ConfigFiles.FirstOrDefault(f => f.Id == preferFileId)
                             ?? ConfigFiles.FirstOrDefault();
        LeftCompareSource = CompareSources.FirstOrDefault(s => s.Id == SelectedProfile?.Id) ?? CompareSources.FirstOrDefault();
        RightCompareSource = CompareSources.FirstOrDefault(s => s.Id != LeftCompareSource?.Id) ?? CompareSources.FirstOrDefault();
    }

    private async Task LoadCurrentSnapshotAsync()
    {
        _allSettings.Clear();
        FilteredSettings.Clear();

        if (SelectedGame is null || SelectedProfile is null || SelectedConfigFile is null)
        {
            HasSelection = false;
            RawEditorText = string.Empty;
            ValidationSummary = "Select a game, profile, and config file.";
            IsValidationValid = true;
            return;
        }

        HasSelection = true;
        var profile = await _services.ProfileManager.GetProfileByIdAsync(SelectedProfile.Id);
        var snapshot = profile?.Snapshots.FirstOrDefault(s => s.ConfigFileId == SelectedConfigFile.Id);
        _loadedContent = snapshot?.Content ?? string.Empty;
        RawEditorText = _loadedContent;

        var configuredFormat = snapshot?.Format ?? SelectedConfigFile.Format;
        var parser = _services.ParserRegistry.ResolveParser(configuredFormat, _loadedContent, SelectedConfigFile.FilePath);
        EffectiveFormat = parser.Format;

        var parsed = parser.Parse(_loadedContent);
        IsStructuredSupported = parsed.IsStructured;
        if (!parsed.IsStructured && IsVisualMode)
        {
            IsVisualMode = false;
        }

        _allSettings = parsed.Entries
            .Select(e => new EditableSettingRow
            {
                Section = e.Section,
                Key = e.Key,
                OccurrenceIndex = e.OccurrenceIndex,
                OriginalValue = e.Value,
                Value = e.Value
            })
            .ToList();

        ApplySettingFilter();
        ValidateRawText();
    }

    private void ApplySettingFilter()
    {
        FilteredSettings.Clear();
        var q = SettingSearch.Trim();
        var items = string.IsNullOrEmpty(q)
            ? _allSettings
            : _allSettings.Where(s =>
                s.Key.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.Section.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                s.Value.Contains(q, StringComparison.OrdinalIgnoreCase));

        foreach (var row in items)
        {
            FilteredSettings.Add(row);
        }
    }

    private void ValidateRawText()
    {
        if (SelectedConfigFile is null)
        {
            return;
        }

        var result = _services.ValidationService.ValidateContent(RawEditorText, EffectiveFormat, SelectedConfigFile.FilePath);
        IsValidationValid = result.IsValid;
        if (result.IsValid && !result.HasWarnings)
        {
            ValidationSummary = $"Valid {EffectiveFormat}";
        }
        else if (result.IsValid)
        {
            ValidationSummary = result.Issues[0].ToString();
        }
        else
        {
            ValidationSummary = result.Issues.First(i => i.Severity == ValidationSeverity.Error).ToString();
        }
    }

    [RelayCommand]
    private void ShowEditorMode() => IsCompareMode = false;

    [RelayCommand]
    private async Task ShowCompareModeAsync()
    {
        IsCompareMode = true;
        await RunComparisonAsync();
    }

    [RelayCommand]
    private void ToggleVisualMode()
    {
        if (!IsVisualMode && !IsStructuredSupported)
        {
            _services.Notifications.Show("This file format is unstructured or contains syntax errors. Fix it in Raw mode first.", ToastKind.Warning);
            return;
        }

        if (IsVisualMode)
        {
            // Sync any visual edits back to raw text before switching.
            RawEditorText = BuildContentFromVisualEdits();
            IsVisualMode = false;
        }
        else
        {
            var parser = _services.ParserRegistry.ResolveParser(EffectiveFormat, RawEditorText, SelectedConfigFile?.FilePath);
            var parsed = parser.Parse(RawEditorText);
            if (!parsed.IsStructured)
            {
                _services.Notifications.Show("Cannot switch to Visual mode while the file has syntax errors or unstructured content.", ToastKind.Warning);
                return;
            }
            _loadedContent = RawEditorText;
            _allSettings = parsed.Entries
                .Select(e => new EditableSettingRow
                {
                    Section = e.Section,
                    Key = e.Key,
                    OccurrenceIndex = e.OccurrenceIndex,
                    OriginalValue = e.Value,
                    Value = e.Value
                })
                .ToList();
            ApplySettingFilter();
            IsVisualMode = true;
        }
    }

    [RelayCommand]
    private void AddSetting()
    {
        if (string.IsNullOrWhiteSpace(NewSettingKey))
        {
            _services.Notifications.Show("Enter a setting key.", ToastKind.Warning);
            return;
        }

        var row = new EditableSettingRow
        {
            Section = NewSettingSection.Trim(),
            Key = NewSettingKey.Trim(),
            OriginalValue = string.Empty,
            Value = NewSettingValue
        };
        _allSettings.Add(row);
        NewSettingKey = string.Empty;
        NewSettingValue = string.Empty;
        ApplySettingFilter();
    }

    [RelayCommand]
    private void DeleteSetting(EditableSettingRow row)
    {
        if (SelectedConfigFile is null) return;
        var parser = _services.ParserRegistry.GetParser(EffectiveFormat);
        var current = BuildContentFromVisualEdits();
        _loadedContent = parser.ApplyEdits(current, [new ConfigEditOperation
        {
            Kind = ConfigEditKind.Delete,
            Section = row.Section,
            Key = row.Key,
            OccurrenceIndex = row.OccurrenceIndex
        }]);
        RawEditorText = _loadedContent;
        _allSettings.Remove(row);
        ApplySettingFilter();
    }

    [RelayCommand]
    private async Task SaveSnapshotAsync()
    {
        if (SelectedProfile is null || SelectedConfigFile is null) return;

        var contentToSave = IsVisualMode && IsStructuredSupported
            ? BuildContentFromVisualEdits()
            : RawEditorText;

        var validation = _services.ValidationService.ValidateContent(contentToSave, EffectiveFormat, SelectedConfigFile.FilePath);
        if (!validation.IsValid)
        {
            var err = validation.Issues.First(i => i.Severity == ValidationSeverity.Error).ToString();
            _services.Notifications.Show($"Cannot save invalid configuration: {err}", ToastKind.Error);
            return;
        }

        var res = await _services.ProfileManager.UpdateSnapshotContentAsync(
            SelectedProfile.Id, SelectedConfigFile.Id, contentToSave, EffectiveFormat);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        if (res.Success)
        {
            await LoadCurrentSnapshotAsync();
        }
    }

    [RelayCommand]
    private Task RevertSnapshotAsync() => LoadCurrentSnapshotAsync();

    [RelayCommand]
    private async Task ImportFileIntoSnapshotAsync()
    {
        if (SelectedProfile is null || SelectedConfigFile is null) return;
        var path = await _services.Dialogs.PickOpenFileAsync("Import Configuration File");
        if (string.IsNullOrWhiteSpace(path)) return;

        var res = await _services.ProfileManager.ImportConfigFileIntoProfileAsync(
            SelectedProfile.Id, SelectedConfigFile.Id, path);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
        await LoadCurrentSnapshotAsync();
    }

    [RelayCommand]
    private async Task ExportSnapshotFileAsync()
    {
        if (SelectedProfile is null || SelectedConfigFile is null) return;
        var fileName = Path.GetFileName(SelectedConfigFile.FilePath);
        var ext = Path.GetExtension(fileName).TrimStart('.');
        var dest = await _services.Dialogs.PickSaveFileAsync("Export Configuration File", fileName, string.IsNullOrEmpty(ext) ? "txt" : ext);
        if (string.IsNullOrWhiteSpace(dest)) return;

        var res = await _services.ProfileManager.ExportSnapshotToFileAsync(
            SelectedProfile.Id, SelectedConfigFile.Id, dest);
        _services.Notifications.Show(res.Message, res.Success ? ToastKind.Success : ToastKind.Error);
    }

    [RelayCommand]
    private async Task RunComparisonAsync()
    {
        _allDiffEntries.Clear();
        _allLineDiffs.Clear();
        FilteredDiffEntries.Clear();
        DiffLineEntries.Clear();

        if (SelectedConfigFile is null || LeftCompareSource is null || RightCompareSource is null)
        {
            return;
        }

        var leftText = await ReadCompareContentAsync(LeftCompareSource, SelectedConfigFile);
        var rightText = await ReadCompareContentAsync(RightCompareSource, SelectedConfigFile);

        var diff = _services.ComparisonService.Compare(
            leftText, rightText, SelectedConfigFile.Format, SelectedConfigFile.FilePath);

        IsDiffStructured = diff.IsStructured;
        ChangedCount = diff.ChangedCount;
        AddedCount = diff.AddedCount;
        RemovedCount = diff.RemovedCount;
        IdenticalCount = diff.IdenticalCount;

        _allDiffEntries = diff.Entries;
        _allLineDiffs = diff.LineEntries;
        ApplyDiffFilter();
    }

    private void ApplyDiffFilter()
    {
        FilteredDiffEntries.Clear();
        DiffLineEntries.Clear();

        var q = DiffSearch.Trim();
        var entries = _allDiffEntries.AsEnumerable();
        if (!string.Equals(DiffFilter, "All", StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<DiffKind>(DiffFilter, ignoreCase: true, out var filterKind))
        {
            entries = entries.Where(e => e.Kind == filterKind);
        }

        if (!string.IsNullOrEmpty(q))
        {
            entries = entries.Where(e =>
                e.DisplayKey.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (e.LeftValue?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (e.RightValue?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        foreach (var e in entries) FilteredDiffEntries.Add(e);

        var lines = _allLineDiffs.AsEnumerable();
        if (!string.Equals(DiffFilter, "All", StringComparison.OrdinalIgnoreCase) &&
            Enum.TryParse<DiffKind>(DiffFilter, ignoreCase: true, out var lineFilterKind))
        {
            lines = lines.Where(l => l.Kind == lineFilterKind);
        }
        foreach (var l in lines) DiffLineEntries.Add(l);
    }

    [RelayCommand]
    private async Task CopyRightToLeftAsync(DiffEntry entry)
    {
        if (LeftCompareSource is null || LeftCompareSource.IsLiveDisk || SelectedConfigFile is null)
        {
            _services.Notifications.Show("Left side must be a saved profile to receive copied values.", ToastKind.Warning);
            return;
        }

        var profile = await _services.ProfileManager.GetProfileByIdAsync(LeftCompareSource.Id);
        var snap = profile?.Snapshots.FirstOrDefault(s => s.ConfigFileId == SelectedConfigFile.Id);
        if (snap is null) return;

        var parser = _services.ParserRegistry.ResolveParser(snap.Format, snap.Content, SelectedConfigFile.FilePath);
        var op = entry.RightValue is null
            ? new ConfigEditOperation { Kind = ConfigEditKind.Delete, Section = entry.Section, Key = entry.Key, OccurrenceIndex = entry.OccurrenceIndex }
            : new ConfigEditOperation { Kind = ConfigEditKind.Upsert, Section = entry.Section, Key = entry.Key, NewValue = entry.RightValue, OccurrenceIndex = entry.OccurrenceIndex };

        var updated = parser.ApplyEdits(snap.Content, [op]);
        var res = await _services.ProfileManager.UpdateSnapshotContentAsync(LeftCompareSource.Id, SelectedConfigFile.Id, updated, parser.Format);
        _services.Notifications.Show(res.Success ? $"Copied '{entry.Key}' to '{LeftCompareSource.DisplayName}'." : res.Message,
            res.Success ? ToastKind.Success : ToastKind.Error);
        await RunComparisonAsync();
    }

    private async Task<string> ReadCompareContentAsync(CompareSourceOption source, GameConfigFile cfgFile)
    {
        if (source.IsLiveDisk)
        {
            if (!File.Exists(cfgFile.FilePath))
            {
                return string.Empty;
            }
            try
            {
                return await Sha256Hashing.ReadAllTextSharedAsync(cfgFile.FilePath);
            }
            catch (Exception ex)
            {
                _services.Notifications.Show($"Could not read live file: {ex.Message}", ToastKind.Warning);
                return string.Empty;
            }
        }

        var profile = await _services.ProfileManager.GetProfileByIdAsync(source.Id);
        return profile?.Snapshots.FirstOrDefault(s => s.ConfigFileId == cfgFile.Id)?.Content ?? string.Empty;
    }

    private string BuildContentFromVisualEdits()
    {
        var edits = _allSettings
            .Where(s => s.IsModified)
            .Select(s => new ConfigEditOperation
            {
                Kind = ConfigEditKind.Upsert,
                Section = s.Section,
                Key = s.Key,
                NewValue = s.Value,
                OccurrenceIndex = s.OccurrenceIndex
            })
            .ToList();

        if (edits.Count == 0)
        {
            return _loadedContent;
        }

        var parser = _services.ParserRegistry.GetParser(EffectiveFormat);
        return parser.ApplyEdits(_loadedContent, edits);
    }
}
