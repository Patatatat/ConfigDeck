using ConfigDeck.Core.Abstractions;
using ConfigDeck.Core.Models;
using ConfigDeck.Core.Utilities;

namespace ConfigDeck.Core.Services;

public interface IChangeDetectionService : IDisposable
{
    event EventHandler? ChangesDetected;
    Task<IReadOnlyList<ChangeDetectionItem>> DetectChangesForGameAsync(string gameId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ChangeDetectionItem>> DetectChangesForAllGamesAsync(CancellationToken cancellationToken = default);
    Task StartMonitoringAsync(CancellationToken cancellationToken = default);
    void StopMonitoring();
}

public sealed class ChangeDetectionService : IChangeDetectionService
{
    private readonly IConfigRepository _repository;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly object _watcherLock = new();
    private CancellationTokenSource? _debounceCts;
    private bool _disposed;

    public event EventHandler? ChangesDetected;

    public ChangeDetectionService(IConfigRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<ChangeDetectionItem>> DetectChangesForGameAsync(
        string gameId,
        CancellationToken cancellationToken = default)
    {
        var game = await _repository.GetGameByIdAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return [];
        }

        ConfigProfile? activeProfile = null;
        if (!string.IsNullOrEmpty(game.ActiveProfileId))
        {
            activeProfile = await _repository.GetProfileByIdAsync(game.ActiveProfileId, cancellationToken).ConfigureAwait(false);
        }

        return await InspectGameFilesAsync(game, activeProfile, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ChangeDetectionItem>> DetectChangesForAllGamesAsync(
        CancellationToken cancellationToken = default)
    {
        var games = await _repository.GetAllGamesAsync(cancellationToken).ConfigureAwait(false);
        var profiles = await _repository.GetAllProfilesAsync(cancellationToken).ConfigureAwait(false);
        var profileMap = profiles.ToDictionary(p => p.Id, StringComparer.Ordinal);

        var allResults = new List<ChangeDetectionItem>();
        foreach (var game in games)
        {
            ConfigProfile? activeProfile = null;
            if (!string.IsNullOrEmpty(game.ActiveProfileId))
            {
                profileMap.TryGetValue(game.ActiveProfileId, out activeProfile);
            }

            var items = await InspectGameFilesAsync(game, activeProfile, cancellationToken).ConfigureAwait(false);
            allResults.AddRange(items);
        }

        return allResults;
    }

    public async Task StartMonitoringAsync(CancellationToken cancellationToken = default)
    {
        StopMonitoring();

        var settings = await _repository.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        if (!settings.EnableExternalChangeMonitoring)
        {
            return;
        }

        var games = await _repository.GetAllGamesAsync(cancellationToken).ConfigureAwait(false);
        var dirComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var uniqueDirs = new HashSet<string>(dirComparer);

        foreach (var game in games)
        {
            foreach (var file in game.ConfigFiles)
            {
                try
                {
                    var dir = Path.GetDirectoryName(Path.GetFullPath(file.FilePath));
                    if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                    {
                        uniqueDirs.Add(dir);
                    }
                }
                catch
                {
                    // Skip invalid or inaccessible paths safely.
                }
            }
        }

        lock (_watcherLock)
        {
            foreach (var dir in uniqueDirs)
            {
                try
                {
                    var watcher = new FileSystemWatcher(dir)
                    {
                        NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
                        IncludeSubdirectories = false,
                        EnableRaisingEvents = true
                    };
                    watcher.Changed += OnFileSystemEvent;
                    watcher.Created += OnFileSystemEvent;
                    watcher.Deleted += OnFileSystemEvent;
                    watcher.Renamed += OnFileSystemEvent;
                    _watchers.Add(watcher);
                }
                catch
                {
                    // Ignore directories where OS watcher limits or permissions block watching.
                }
            }
        }
    }

    public void StopMonitoring()
    {
        lock (_watcherLock)
        {
            foreach (var watcher in _watchers)
            {
                watcher.EnableRaisingEvents = false;
                watcher.Changed -= OnFileSystemEvent;
                watcher.Created -= OnFileSystemEvent;
                watcher.Deleted -= OnFileSystemEvent;
                watcher.Renamed -= OnFileSystemEvent;
                watcher.Dispose();
            }
            _watchers.Clear();
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopMonitoring();
    }

    private void OnFileSystemEvent(object sender, FileSystemEventArgs e)
    {
        if (e.FullPath.Contains(".configdeck.tmp.", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        lock (_watcherLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            var token = _debounceCts.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(600), token).ConfigureAwait(false);
                    if (!token.IsCancellationRequested)
                    {
                        ChangesDetected?.Invoke(this, EventArgs.Empty);
                    }
                }
                catch (TaskCanceledException)
                {
                    // Expected during rapid write bursts.
                }
            }, token);
        }
    }

    private async Task<List<ChangeDetectionItem>> InspectGameFilesAsync(
        Game game,
        ConfigProfile? activeProfile,
        CancellationToken cancellationToken)
    {
        var results = new List<ChangeDetectionItem>();
        var snapshotMap = activeProfile?.Snapshots.ToDictionary(s => s.ConfigFileId, StringComparer.Ordinal)
                          ?? new Dictionary<string, ProfileFileSnapshot>(StringComparer.Ordinal);

        foreach (var file in game.ConfigFiles)
        {
            var item = new ChangeDetectionItem
            {
                GameId = game.Id,
                GameName = game.Name,
                ConfigFileId = file.Id,
                Label = file.Label,
                FilePath = file.FilePath,
                CheckedAtUtc = DateTimeOffset.UtcNow
            };

            if (!File.Exists(file.FilePath))
            {
                item.Status = FileSyncStatus.Missing;
                item.Message = $"Configuration file '{file.Label}' was not found on disk.";
                results.Add(item);
                continue;
            }

            string currentHash;
            try
            {
                currentHash = await Sha256Hashing.ComputeFileHashAsync(file.FilePath, cancellationToken).ConfigureAwait(false);
                item.CurrentHash = currentHash;
            }
            catch (UnauthorizedAccessException ex)
            {
                item.Status = FileSyncStatus.Inaccessible;
                item.Message = $"Permission denied while reading '{file.Label}': {ex.Message}";
                results.Add(item);
                continue;
            }
            catch (IOException ex)
            {
                item.Status = FileSyncStatus.Inaccessible;
                item.Message = $"Cannot read '{file.Label}' (file may be locked by the game): {ex.Message}";
                results.Add(item);
                continue;
            }

            if (activeProfile is null)
            {
                item.Status = FileSyncStatus.NoActiveProfile;
                item.Message = "No active profile is currently assigned to this game.";
                results.Add(item);
                continue;
            }

            var expectedHash = snapshotMap.TryGetValue(file.Id, out var snapshot)
                ? snapshot.ContentHash
                : file.LastAppliedHash;
            item.ExpectedHash = expectedHash;

            if (string.IsNullOrEmpty(expectedHash))
            {
                item.Status = FileSyncStatus.NoActiveProfile;
                item.Message = $"Active profile '{activeProfile.Name}' does not include a snapshot for '{file.Label}'.";
            }
            else if (string.Equals(currentHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                item.Status = FileSyncStatus.InSync;
                item.Message = $"Matches active profile '{activeProfile.Name}'.";
            }
            else
            {
                item.Status = FileSyncStatus.ModifiedExternally;
                item.Message = $"File on disk differs from active profile '{activeProfile.Name}'.";
            }

            if (!string.Equals(file.LastSeenHash, currentHash, StringComparison.OrdinalIgnoreCase))
            {
                await _repository.UpdateConfigFileHashesAsync(file.Id, file.LastAppliedHash, currentHash, cancellationToken)
                    .ConfigureAwait(false);
                file.LastSeenHash = currentHash;
            }

            results.Add(item);
        }

        return results;
    }
}
