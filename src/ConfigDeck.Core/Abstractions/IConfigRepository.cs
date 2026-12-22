using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Abstractions;

public interface IConfigRepository
{
    // Games
    Task<IReadOnlyList<Game>> GetAllGamesAsync(CancellationToken cancellationToken = default);
    Task<Game?> GetGameByIdAsync(string gameId, CancellationToken cancellationToken = default);
    Task UpsertGameAsync(Game game, CancellationToken cancellationToken = default);
    Task DeleteGameAsync(string gameId, CancellationToken cancellationToken = default);

    // Game config files
    Task UpsertConfigFileAsync(GameConfigFile configFile, CancellationToken cancellationToken = default);
    Task DeleteConfigFileAsync(string configFileId, CancellationToken cancellationToken = default);
    Task UpdateConfigFileHashesAsync(string configFileId, string? lastAppliedHash, string? lastSeenHash, CancellationToken cancellationToken = default);

    // Profiles
    Task<IReadOnlyList<ConfigProfile>> GetProfilesForGameAsync(string gameId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConfigProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default);
    Task<ConfigProfile?> GetProfileByIdAsync(string profileId, CancellationToken cancellationToken = default);
    Task UpsertProfileAsync(ConfigProfile profile, CancellationToken cancellationToken = default);
    Task DeleteProfileAsync(string profileId, CancellationToken cancellationToken = default);

    // Profile snapshots
    Task UpsertSnapshotAsync(ProfileFileSnapshot snapshot, CancellationToken cancellationToken = default);

    // Backups (intentionally decoupled from game cascade deletes)
    Task<IReadOnlyList<BackupRecord>> GetBackupsAsync(string? gameId = null, CancellationToken cancellationToken = default);
    Task<BackupRecord?> GetBackupByIdAsync(string backupId, CancellationToken cancellationToken = default);
    Task InsertBackupAsync(BackupRecord backup, CancellationToken cancellationToken = default);
    Task DeleteBackupAsync(string backupId, CancellationToken cancellationToken = default);

    // Activity logs
    Task<IReadOnlyList<ActivityLogEntry>> GetRecentActivityAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task InsertActivityAsync(ActivityLogEntry entry, CancellationToken cancellationToken = default);

    // App settings
    Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default);
    Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default);
}
