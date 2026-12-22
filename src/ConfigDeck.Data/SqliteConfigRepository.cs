using System.Globalization;
using ConfigDeck.Core.Abstractions;
using ConfigDeck.Core.Models;
using Microsoft.Data.Sqlite;

namespace ConfigDeck.Data;

public sealed class SqliteConfigRepository : IConfigRepository
{
    private readonly SqliteConnectionFactory _connectionFactory;

    public SqliteConfigRepository(SqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    public async Task<IReadOnlyList<Game>> GetAllGamesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var games = new List<Game>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, name, install_directory, icon_path, notes, active_profile_id, created_at_utc, updated_at_utc
                FROM games
                ORDER BY name COLLATE NOCASE ASC;
                """;
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                games.Add(MapGame(reader));
            }
        }

        if (games.Count == 0)
        {
            return games;
        }

        var filesByGame = await LoadAllConfigFilesAsync(conn, cancellationToken).ConfigureAwait(false);
        foreach (var game in games)
        {
            if (filesByGame.TryGetValue(game.Id, out var files))
            {
                game.ConfigFiles = files;
            }
        }

        return games;
    }

    public async Task<Game?> GetGameByIdAsync(string gameId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        Game? game = null;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, name, install_directory, icon_path, notes, active_profile_id, created_at_utc, updated_at_utc
                FROM games
                WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", gameId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                game = MapGame(reader);
            }
        }

        if (game is null)
        {
            return null;
        }

        game.ConfigFiles = await LoadConfigFilesForGameAsync(conn, gameId, cancellationToken).ConfigureAwait(false);
        return game;
    }

    public async Task UpsertGameAsync(Game game, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO games (id, name, install_directory, icon_path, notes, active_profile_id, created_at_utc, updated_at_utc)
                VALUES ($id, $name, $install_dir, $icon_path, $notes, $active_profile_id, $created_at, $updated_at)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    install_directory = excluded.install_directory,
                    icon_path = excluded.icon_path,
                    notes = excluded.notes,
                    active_profile_id = excluded.active_profile_id,
                    updated_at_utc = excluded.updated_at_utc;
                """;
            cmd.Parameters.AddWithValue("$id", game.Id);
            cmd.Parameters.AddWithValue("$name", game.Name);
            cmd.Parameters.AddWithValue("$install_dir", game.InstallDirectory ?? string.Empty);
            cmd.Parameters.AddWithValue("$icon_path", (object?)game.IconPath ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$notes", game.Notes ?? string.Empty);
            cmd.Parameters.AddWithValue("$active_profile_id", (object?)game.ActiveProfileId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$created_at", game.CreatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$updated_at", game.UpdatedAtUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        // Sync config files while preserving existing row IDs (and therefore profile snapshots).
        var keepIds = game.ConfigFiles.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var existingIds = new List<string>();
        await using (var listCmd = conn.CreateCommand())
        {
            listCmd.Transaction = tx;
            listCmd.CommandText = "SELECT id FROM game_config_files WHERE game_id = $game_id;";
            listCmd.Parameters.AddWithValue("$game_id", game.Id);
            await using var reader = await listCmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                existingIds.Add(reader.GetString(0));
            }
        }

        foreach (var existingId in existingIds)
        {
            if (!keepIds.Contains(existingId))
            {
                await using var delCmd = conn.CreateCommand();
                delCmd.Transaction = tx;
                delCmd.CommandText = "DELETE FROM game_config_files WHERE id = $id;";
                delCmd.Parameters.AddWithValue("$id", existingId);
                await delCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        foreach (var file in game.ConfigFiles)
        {
            file.GameId = game.Id;
            await UpsertConfigFileInternalAsync(conn, tx, file, cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteGameAsync(string gameId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM games WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", gameId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpsertConfigFileAsync(GameConfigFile configFile, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await UpsertConfigFileInternalAsync(conn, null, configFile, cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteConfigFileAsync(string configFileId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM game_config_files WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", configFileId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpdateConfigFileHashesAsync(
        string configFileId,
        string? lastAppliedHash,
        string? lastSeenHash,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE game_config_files
            SET last_applied_hash = $applied,
                last_seen_hash = $seen
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", configFileId);
        cmd.Parameters.AddWithValue("$applied", (object?)lastAppliedHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$seen", (object?)lastSeenHash ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ConfigProfile>> GetProfilesForGameAsync(string gameId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var profiles = new List<ConfigProfile>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, game_id, name, description, category, created_at_utc, updated_at_utc
                FROM profiles
                WHERE game_id = $game_id
                ORDER BY name COLLATE NOCASE ASC;
                """;
            cmd.Parameters.AddWithValue("$game_id", gameId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                profiles.Add(MapProfile(reader));
            }
        }

        if (profiles.Count == 0)
        {
            return profiles;
        }

        await PopulateSnapshotsAsync(conn, profiles, cancellationToken).ConfigureAwait(false);
        return profiles;
    }

    public async Task<IReadOnlyList<ConfigProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var profiles = new List<ConfigProfile>();
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, game_id, name, description, category, created_at_utc, updated_at_utc
                FROM profiles
                ORDER BY updated_at_utc DESC;
                """;
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                profiles.Add(MapProfile(reader));
            }
        }

        if (profiles.Count == 0)
        {
            return profiles;
        }

        await PopulateSnapshotsAsync(conn, profiles, cancellationToken).ConfigureAwait(false);
        return profiles;
    }

    public async Task<ConfigProfile?> GetProfileByIdAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        ConfigProfile? profile = null;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, game_id, name, description, category, created_at_utc, updated_at_utc
                FROM profiles
                WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", profileId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                profile = MapProfile(reader);
            }
        }

        if (profile is null)
        {
            return null;
        }

        await PopulateSnapshotsAsync(conn, [profile], cancellationToken).ConfigureAwait(false);
        return profile;
    }

    public async Task UpsertProfileAsync(ConfigProfile profile, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO profiles (id, game_id, name, description, category, created_at_utc, updated_at_utc)
                VALUES ($id, $game_id, $name, $desc, $cat, $created, $updated)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    description = excluded.description,
                    category = excluded.category,
                    updated_at_utc = excluded.updated_at_utc;
                """;
            cmd.Parameters.AddWithValue("$id", profile.Id);
            cmd.Parameters.AddWithValue("$game_id", profile.GameId);
            cmd.Parameters.AddWithValue("$name", profile.Name);
            cmd.Parameters.AddWithValue("$desc", profile.Description ?? string.Empty);
            cmd.Parameters.AddWithValue("$cat", profile.Category ?? "Custom");
            cmd.Parameters.AddWithValue("$created", profile.CreatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$updated", profile.UpdatedAtUtc.ToString("O"));
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var snapshot in profile.Snapshots)
        {
            snapshot.ProfileId = profile.Id;
            await UpsertSnapshotInternalAsync(conn, tx, snapshot, cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteProfileAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var clearCmd = conn.CreateCommand())
        {
            clearCmd.Transaction = tx;
            clearCmd.CommandText = "UPDATE games SET active_profile_id = NULL WHERE active_profile_id = $id;";
            clearCmd.Parameters.AddWithValue("$id", profileId);
            await clearCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await using (var delCmd = conn.CreateCommand())
        {
            delCmd.Transaction = tx;
            delCmd.CommandText = "DELETE FROM profiles WHERE id = $id;";
            delCmd.Parameters.AddWithValue("$id", profileId);
            await delCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task UpsertSnapshotAsync(ProfileFileSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await UpsertSnapshotInternalAsync(conn, null, snapshot, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BackupRecord>> GetBackupsAsync(string? gameId = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        var backups = new List<BackupRecord>();
        await using (var cmd = conn.CreateCommand())
        {
            if (string.IsNullOrEmpty(gameId))
            {
                cmd.CommandText = """
                    SELECT id, game_id, game_name, profile_id, profile_name, trigger_type, backup_directory, notes, created_at_utc, file_count, total_size_bytes
                    FROM backups
                    ORDER BY created_at_utc DESC;
                    """;
            }
            else
            {
                cmd.CommandText = """
                    SELECT id, game_id, game_name, profile_id, profile_name, trigger_type, backup_directory, notes, created_at_utc, file_count, total_size_bytes
                    FROM backups
                    WHERE game_id = $game_id
                    ORDER BY created_at_utc DESC;
                    """;
                cmd.Parameters.AddWithValue("$game_id", gameId);
            }

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                backups.Add(MapBackup(reader));
            }
        }

        if (backups.Count == 0)
        {
            return backups;
        }

        await PopulateBackupFilesAsync(conn, backups, cancellationToken).ConfigureAwait(false);
        return backups;
    }

    public async Task<BackupRecord?> GetBackupByIdAsync(string backupId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        BackupRecord? backup = null;
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT id, game_id, game_name, profile_id, profile_name, trigger_type, backup_directory, notes, created_at_utc, file_count, total_size_bytes
                FROM backups
                WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", backupId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                backup = MapBackup(reader);
            }
        }

        if (backup is null)
        {
            return null;
        }

        await PopulateBackupFilesAsync(conn, [backup], cancellationToken).ConfigureAwait(false);
        return backup;
    }

    public async Task InsertBackupAsync(BackupRecord backup, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO backups (id, game_id, game_name, profile_id, profile_name, trigger_type, backup_directory, notes, created_at_utc, file_count, total_size_bytes)
                VALUES ($id, $game_id, $game_name, $profile_id, $profile_name, $trigger, $dir, $notes, $created, $count, $size);
                """;
            cmd.Parameters.AddWithValue("$id", backup.Id);
            cmd.Parameters.AddWithValue("$game_id", backup.GameId);
            cmd.Parameters.AddWithValue("$game_name", backup.GameName);
            cmd.Parameters.AddWithValue("$profile_id", (object?)backup.ProfileId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$profile_name", (object?)backup.ProfileName ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$trigger", (int)backup.Trigger);
            cmd.Parameters.AddWithValue("$dir", backup.BackupDirectory);
            cmd.Parameters.AddWithValue("$notes", backup.Notes ?? string.Empty);
            cmd.Parameters.AddWithValue("$created", backup.CreatedAtUtc.ToString("O"));
            cmd.Parameters.AddWithValue("$count", backup.FileCount);
            cmd.Parameters.AddWithValue("$size", backup.TotalSizeBytes);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var file in backup.Files)
        {
            file.BackupId = backup.Id;
            await using var fileCmd = conn.CreateCommand();
            fileCmd.Transaction = tx;
            fileCmd.CommandText = """
                INSERT INTO backup_files (id, backup_id, config_file_id, label, original_file_path, backup_relative_path, sha256_hash, size_bytes, existed_on_disk)
                VALUES ($id, $backup_id, $cfg_id, $label, $orig, $rel, $hash, $size, $existed);
                """;
            fileCmd.Parameters.AddWithValue("$id", file.Id);
            fileCmd.Parameters.AddWithValue("$backup_id", file.BackupId);
            fileCmd.Parameters.AddWithValue("$cfg_id", file.ConfigFileId);
            fileCmd.Parameters.AddWithValue("$label", file.Label);
            fileCmd.Parameters.AddWithValue("$orig", file.OriginalFilePath);
            fileCmd.Parameters.AddWithValue("$rel", file.BackupRelativePath);
            fileCmd.Parameters.AddWithValue("$hash", file.Sha256Hash ?? string.Empty);
            fileCmd.Parameters.AddWithValue("$size", file.SizeBytes);
            fileCmd.Parameters.AddWithValue("$existed", file.ExistedOnDisk ? 1 : 0);
            await fileCmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteBackupAsync(string backupId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM backups WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", backupId);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<ActivityLogEntry>> GetRecentActivityAsync(int limit = 50, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, game_id, game_name, profile_name, action, details, severity, created_at_utc
            FROM activity_logs
            ORDER BY created_at_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        var list = new List<ActivityLogEntry>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(new ActivityLogEntry
            {
                Id = reader.GetString(0),
                GameId = reader.IsDBNull(1) ? null : reader.GetString(1),
                GameName = reader.GetString(2),
                ProfileName = reader.IsDBNull(3) ? null : reader.GetString(3),
                Action = reader.GetString(4),
                Details = reader.GetString(5),
                Severity = (ActivitySeverity)reader.GetInt32(6),
                CreatedAtUtc = ParseTimestamp(reader.GetString(7))
            });
        }

        return list;
    }

    public async Task InsertActivityAsync(ActivityLogEntry entry, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO activity_logs (id, game_id, game_name, profile_name, action, details, severity, created_at_utc)
            VALUES ($id, $game_id, $game_name, $profile_name, $action, $details, $severity, $created);
            """;
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$game_id", (object?)entry.GameId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$game_name", entry.GameName ?? string.Empty);
        cmd.Parameters.AddWithValue("$profile_name", (object?)entry.ProfileName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$action", entry.Action);
        cmd.Parameters.AddWithValue("$details", entry.Details ?? string.Empty);
        cmd.Parameters.AddWithValue("$severity", (int)entry.Severity);
        cmd.Parameters.AddWithValue("$created", entry.CreatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM app_settings;";

        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            dict[reader.GetString(0)] = reader.GetString(1);
        }

        var settings = new AppSettings();
        if (dict.TryGetValue(nameof(AppSettings.MaxAutoBackupsPerGame), out var maxStr) &&
            int.TryParse(maxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxBackups))
        {
            settings.MaxAutoBackupsPerGame = Math.Clamp(maxBackups, 1, 500);
        }

        if (dict.TryGetValue(nameof(AppSettings.EnableExternalChangeMonitoring), out var monStr) &&
            bool.TryParse(monStr, out var mon))
        {
            settings.EnableExternalChangeMonitoring = mon;
        }

        if (dict.TryGetValue(nameof(AppSettings.ChangeScanIntervalSeconds), out var intStr) &&
            int.TryParse(intStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var interval))
        {
            settings.ChangeScanIntervalSeconds = Math.Clamp(interval, 2, 300);
        }

        if (dict.TryGetValue(nameof(AppSettings.ConfirmBeforeDelete), out var delStr) &&
            bool.TryParse(delStr, out var confirmDelete))
        {
            settings.ConfirmBeforeDelete = confirmDelete;
        }

        if (dict.TryGetValue(nameof(AppSettings.BackupDirectoryOverride), out var dirOverride) &&
            !string.IsNullOrWhiteSpace(dirOverride))
        {
            settings.BackupDirectoryOverride = dirOverride;
        }

        return settings;
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await using var conn = await _connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        var pairs = new (string Key, string Value)[]
        {
            (nameof(AppSettings.MaxAutoBackupsPerGame), Math.Clamp(settings.MaxAutoBackupsPerGame, 1, 500).ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.EnableExternalChangeMonitoring), settings.EnableExternalChangeMonitoring.ToString()),
            (nameof(AppSettings.ChangeScanIntervalSeconds), Math.Clamp(settings.ChangeScanIntervalSeconds, 2, 300).ToString(CultureInfo.InvariantCulture)),
            (nameof(AppSettings.ConfirmBeforeDelete), settings.ConfirmBeforeDelete.ToString()),
            (nameof(AppSettings.BackupDirectoryOverride), settings.BackupDirectoryOverride ?? string.Empty)
        };

        foreach (var (key, value) in pairs)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO app_settings (key, value) VALUES ($k, $v)
                ON CONFLICT(key) DO UPDATE SET value = excluded.value;
                """;
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpsertConfigFileInternalAsync(
        SqliteConnection conn,
        SqliteTransaction? tx,
        GameConfigFile file,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO game_config_files (id, game_id, label, file_path, format, is_required, last_applied_hash, last_seen_hash, created_at_utc)
            VALUES ($id, $game_id, $label, $path, $fmt, $req, $applied, $seen, $created)
            ON CONFLICT(id) DO UPDATE SET
                label = excluded.label,
                file_path = excluded.file_path,
                format = excluded.format,
                is_required = excluded.is_required,
                last_applied_hash = excluded.last_applied_hash,
                last_seen_hash = excluded.last_seen_hash;
            """;
        cmd.Parameters.AddWithValue("$id", file.Id);
        cmd.Parameters.AddWithValue("$game_id", file.GameId);
        cmd.Parameters.AddWithValue("$label", file.Label);
        cmd.Parameters.AddWithValue("$path", file.FilePath);
        cmd.Parameters.AddWithValue("$fmt", (int)file.Format);
        cmd.Parameters.AddWithValue("$req", file.IsRequired ? 1 : 0);
        cmd.Parameters.AddWithValue("$applied", (object?)file.LastAppliedHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$seen", (object?)file.LastSeenHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", file.CreatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task UpsertSnapshotInternalAsync(
        SqliteConnection conn,
        SqliteTransaction? tx,
        ProfileFileSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO profile_file_snapshots (id, profile_id, config_file_id, format, content, content_hash, updated_at_utc)
            VALUES ($id, $profile_id, $cfg_id, $fmt, $content, $hash, $updated)
            ON CONFLICT(profile_id, config_file_id) DO UPDATE SET
                format = excluded.format,
                content = excluded.content,
                content_hash = excluded.content_hash,
                updated_at_utc = excluded.updated_at_utc;
            """;
        cmd.Parameters.AddWithValue("$id", snapshot.Id);
        cmd.Parameters.AddWithValue("$profile_id", snapshot.ProfileId);
        cmd.Parameters.AddWithValue("$cfg_id", snapshot.ConfigFileId);
        cmd.Parameters.AddWithValue("$fmt", (int)snapshot.Format);
        cmd.Parameters.AddWithValue("$content", snapshot.Content ?? string.Empty);
        cmd.Parameters.AddWithValue("$hash", snapshot.ContentHash ?? string.Empty);
        cmd.Parameters.AddWithValue("$updated", snapshot.UpdatedAtUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task<Dictionary<string, List<GameConfigFile>>> LoadAllConfigFilesAsync(
        SqliteConnection conn,
        CancellationToken cancellationToken)
    {
        var map = new Dictionary<string, List<GameConfigFile>>(StringComparer.Ordinal);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, game_id, label, file_path, format, is_required, last_applied_hash, last_seen_hash, created_at_utc
            FROM game_config_files
            ORDER BY label COLLATE NOCASE ASC;
            """;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var file = MapConfigFile(reader);
            if (!map.TryGetValue(file.GameId, out var list))
            {
                list = [];
                map[file.GameId] = list;
            }
            list.Add(file);
        }
        return map;
    }

    private static async Task<List<GameConfigFile>> LoadConfigFilesForGameAsync(
        SqliteConnection conn,
        string gameId,
        CancellationToken cancellationToken)
    {
        var list = new List<GameConfigFile>();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, game_id, label, file_path, format, is_required, last_applied_hash, last_seen_hash, created_at_utc
            FROM game_config_files
            WHERE game_id = $game_id
            ORDER BY label COLLATE NOCASE ASC;
            """;
        cmd.Parameters.AddWithValue("$game_id", gameId);
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            list.Add(MapConfigFile(reader));
        }
        return list;
    }

    private static async Task PopulateSnapshotsAsync(
        SqliteConnection conn,
        List<ConfigProfile> profiles,
        CancellationToken cancellationToken)
    {
        var map = profiles.ToDictionary(p => p.Id, StringComparer.Ordinal);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, profile_id, config_file_id, format, content, content_hash, updated_at_utc
            FROM profile_file_snapshots;
            """;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var profileId = reader.GetString(1);
            if (!map.TryGetValue(profileId, out var profile))
            {
                continue;
            }

            profile.Snapshots.Add(new ProfileFileSnapshot
            {
                Id = reader.GetString(0),
                ProfileId = profileId,
                ConfigFileId = reader.GetString(2),
                Format = (ConfigFormat)reader.GetInt32(3),
                Content = reader.GetString(4),
                ContentHash = reader.GetString(5),
                UpdatedAtUtc = ParseTimestamp(reader.GetString(6))
            });
        }
    }

    private static async Task PopulateBackupFilesAsync(
        SqliteConnection conn,
        List<BackupRecord> backups,
        CancellationToken cancellationToken)
    {
        var map = backups.ToDictionary(b => b.Id, StringComparer.Ordinal);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, backup_id, config_file_id, label, original_file_path, backup_relative_path, sha256_hash, size_bytes, existed_on_disk
            FROM backup_files;
            """;
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var backupId = reader.GetString(1);
            if (!map.TryGetValue(backupId, out var backup))
            {
                continue;
            }

            backup.Files.Add(new BackupFileEntry
            {
                Id = reader.GetString(0),
                BackupId = backupId,
                ConfigFileId = reader.GetString(2),
                Label = reader.GetString(3),
                OriginalFilePath = reader.GetString(4),
                BackupRelativePath = reader.GetString(5),
                Sha256Hash = reader.GetString(6),
                SizeBytes = reader.GetInt64(7),
                ExistedOnDisk = reader.GetInt32(8) != 0
            });
        }
    }

    private static Game MapGame(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Name = r.GetString(1),
        InstallDirectory = r.GetString(2),
        IconPath = r.IsDBNull(3) ? null : r.GetString(3),
        Notes = r.GetString(4),
        ActiveProfileId = r.IsDBNull(5) ? null : r.GetString(5),
        CreatedAtUtc = ParseTimestamp(r.GetString(6)),
        UpdatedAtUtc = ParseTimestamp(r.GetString(7))
    };

    private static GameConfigFile MapConfigFile(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        GameId = r.GetString(1),
        Label = r.GetString(2),
        FilePath = r.GetString(3),
        Format = (ConfigFormat)r.GetInt32(4),
        IsRequired = r.GetInt32(5) != 0,
        LastAppliedHash = r.IsDBNull(6) ? null : r.GetString(6),
        LastSeenHash = r.IsDBNull(7) ? null : r.GetString(7),
        CreatedAtUtc = ParseTimestamp(r.GetString(8))
    };

    private static ConfigProfile MapProfile(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        GameId = r.GetString(1),
        Name = r.GetString(2),
        Description = r.GetString(3),
        Category = r.GetString(4),
        CreatedAtUtc = ParseTimestamp(r.GetString(5)),
        UpdatedAtUtc = ParseTimestamp(r.GetString(6))
    };

    private static BackupRecord MapBackup(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        GameId = r.GetString(1),
        GameName = r.GetString(2),
        ProfileId = r.IsDBNull(3) ? null : r.GetString(3),
        ProfileName = r.IsDBNull(4) ? null : r.GetString(4),
        Trigger = (BackupTrigger)r.GetInt32(5),
        BackupDirectory = r.GetString(6),
        Notes = r.GetString(7),
        CreatedAtUtc = ParseTimestamp(r.GetString(8)),
        FileCount = r.GetInt32(9),
        TotalSizeBytes = r.GetInt64(10)
    };

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto
            : DateTimeOffset.UtcNow;
}
