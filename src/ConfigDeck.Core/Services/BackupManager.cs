using ConfigDeck.Core.Abstractions;
using ConfigDeck.Core.Models;
using ConfigDeck.Core.Utilities;

namespace ConfigDeck.Core.Services;

public interface IBackupManager
{
    Task<IReadOnlyList<BackupRecord>> GetBackupsAsync(string? gameId = null, CancellationToken cancellationToken = default);
    Task<BackupRecord?> GetBackupByIdAsync(string backupId, CancellationToken cancellationToken = default);
    Task<OperationResult<BackupRecord>> CreateBackupAsync(
        string gameId,
        BackupTrigger trigger,
        string? profileId = null,
        string? profileName = null,
        string notes = "",
        CancellationToken cancellationToken = default);
    Task<BackupIntegrityResult> VerifyBackupIntegrityAsync(string backupId, CancellationToken cancellationToken = default);
    Task<OperationResult> RestoreBackupAsync(string backupId, CancellationToken cancellationToken = default);
    Task<OperationResult> DeleteBackupAsync(string backupId, CancellationToken cancellationToken = default);
}

public sealed class BackupManager : IBackupManager
{
    private readonly IConfigRepository _repository;
    private readonly IAppPaths _appPaths;

    public BackupManager(IConfigRepository repository, IAppPaths appPaths)
    {
        _repository = repository;
        _appPaths = appPaths;
    }

    public Task<IReadOnlyList<BackupRecord>> GetBackupsAsync(string? gameId = null, CancellationToken cancellationToken = default) =>
        _repository.GetBackupsAsync(gameId, cancellationToken);

    public Task<BackupRecord?> GetBackupByIdAsync(string backupId, CancellationToken cancellationToken = default) =>
        _repository.GetBackupByIdAsync(backupId, cancellationToken);

    public async Task<OperationResult<BackupRecord>> CreateBackupAsync(
        string gameId,
        BackupTrigger trigger,
        string? profileId = null,
        string? profileName = null,
        string notes = "",
        CancellationToken cancellationToken = default)
    {
        var game = await _repository.GetGameByIdAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return OperationResult<BackupRecord>.Fail("Game not found.");
        }

        if (profileId is null && !string.IsNullOrEmpty(game.ActiveProfileId))
        {
            var active = await _repository.GetProfileByIdAsync(game.ActiveProfileId, cancellationToken).ConfigureAwait(false);
            if (active is not null)
            {
                profileId = active.Id;
                profileName ??= active.Name;
            }
        }

        var settings = await _repository.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        var backupRoot = !string.IsNullOrWhiteSpace(settings.BackupDirectoryOverride)
            ? settings.BackupDirectoryOverride
            : _appPaths.DefaultBackupDirectory;

        var backupId = Guid.NewGuid().ToString("N");
        var folderName = $"{DateTimeOffset.UtcNow:yyyyMMdd_HHmmss_fff}_{backupId[..8]}";
        var backupDir = Path.Combine(backupRoot, game.Id, folderName);

        try
        {
            Directory.CreateDirectory(backupDir);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return OperationResult<BackupRecord>.Fail($"Failed to create backup directory: {ex.Message}");
        }

        var record = new BackupRecord
        {
            Id = backupId,
            GameId = game.Id,
            GameName = game.Name,
            ProfileId = profileId,
            ProfileName = profileName,
            Trigger = trigger,
            BackupDirectory = backupDir,
            Notes = notes ?? string.Empty,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        var warnings = new List<string>();
        long totalSize = 0;

        try
        {
            var fileIndex = 0;
            foreach (var cfgFile in game.ConfigFiles)
            {
                var safeName = SanitizeFileName(Path.GetFileName(cfgFile.FilePath));
                var relativeName = $"{fileIndex:D3}_{safeName}";
                var destPath = Path.Combine(backupDir, relativeName);
                fileIndex++;

                if (!File.Exists(cfgFile.FilePath))
                {
                    record.Files.Add(new BackupFileEntry
                    {
                        BackupId = backupId,
                        ConfigFileId = cfgFile.Id,
                        Label = cfgFile.Label,
                        OriginalFilePath = cfgFile.FilePath,
                        BackupRelativePath = relativeName,
                        Sha256Hash = string.Empty,
                        SizeBytes = 0,
                        ExistedOnDisk = false
                    });
                    warnings.Add($"File '{cfgFile.Label}' did not exist on disk during backup.");
                    continue;
                }

                var srcHash = await Sha256Hashing.ComputeFileHashAsync(cfgFile.FilePath, cancellationToken).ConfigureAwait(false);
                await AtomicFileWriter.CopyFileAtomicAsync(cfgFile.FilePath, destPath, createDirectoryIfMissing: true, cancellationToken)
                    .ConfigureAwait(false);
                var dstHash = await Sha256Hashing.ComputeFileHashAsync(destPath, cancellationToken).ConfigureAwait(false);

                if (!string.Equals(srcHash, dstHash, StringComparison.Ordinal))
                {
                    throw new IOException($"Backup verification checksum mismatch for '{cfgFile.Label}'.");
                }

                var size = new FileInfo(destPath).Length;
                totalSize += size;

                record.Files.Add(new BackupFileEntry
                {
                    BackupId = backupId,
                    ConfigFileId = cfgFile.Id,
                    Label = cfgFile.Label,
                    OriginalFilePath = cfgFile.FilePath,
                    BackupRelativePath = relativeName,
                    Sha256Hash = dstHash,
                    SizeBytes = size,
                    ExistedOnDisk = true
                });
            }

            record.FileCount = record.Files.Count(f => f.ExistedOnDisk);
            record.TotalSizeBytes = totalSize;

            await _repository.InsertBackupAsync(record, cancellationToken).ConfigureAwait(false);
            await _repository.InsertActivityAsync(new ActivityLogEntry
            {
                GameId = game.Id,
                GameName = game.Name,
                ProfileName = profileName,
                Action = "Backup Created",
                Details = $"{trigger} backup saved ({record.FileCount} file(s), {FormatBytes(totalSize)}).",
                Severity = ActivitySeverity.Success
            }, cancellationToken).ConfigureAwait(false);

            if (trigger == BackupTrigger.PreApply)
            {
                await EnforceRetentionPolicyAsync(game.Id, settings.MaxAutoBackupsPerGame, cancellationToken)
                    .ConfigureAwait(false);
            }

            return OperationResult<BackupRecord>.Ok(record, $"Backup created for '{game.Name}'.", warnings);
        }
        catch (Exception ex)
        {
            TryDeleteDirectory(backupDir);
            return OperationResult<BackupRecord>.Fail($"Backup failed for '{game.Name}': {ex.Message}");
        }
    }

    public async Task<BackupIntegrityResult> VerifyBackupIntegrityAsync(string backupId, CancellationToken cancellationToken = default)
    {
        var backup = await _repository.GetBackupByIdAsync(backupId, cancellationToken).ConfigureAwait(false);
        if (backup is null)
        {
            return new BackupIntegrityResult
            {
                IsValid = false,
                Message = "Backup record not found."
            };
        }

        if (!Directory.Exists(backup.BackupDirectory))
        {
            return new BackupIntegrityResult
            {
                IsValid = false,
                Message = "Backup directory is missing from disk.",
                CorruptedOrMissingFiles = [backup.BackupDirectory]
            };
        }

        var issues = new List<string>();
        foreach (var file in backup.Files)
        {
            if (!file.ExistedOnDisk)
            {
                continue;
            }

            var path = Path.Combine(backup.BackupDirectory, file.BackupRelativePath);
            if (!File.Exists(path))
            {
                issues.Add($"{file.Label}: backup file is missing.");
                continue;
            }

            try
            {
                var actualHash = await Sha256Hashing.ComputeFileHashAsync(path, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(actualHash, file.Sha256Hash, StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add($"{file.Label}: SHA-256 checksum mismatch (file may be corrupted).");
                }
            }
            catch (Exception ex)
            {
                issues.Add($"{file.Label}: could not verify ({ex.Message}).");
            }
        }

        return issues.Count == 0
            ? new BackupIntegrityResult { IsValid = true, Message = "All backup files passed SHA-256 integrity verification." }
            : new BackupIntegrityResult
            {
                IsValid = false,
                Message = $"{issues.Count} backup integrity issue(s) detected.",
                CorruptedOrMissingFiles = issues
            };
    }

    public async Task<OperationResult> RestoreBackupAsync(string backupId, CancellationToken cancellationToken = default)
    {
        var backup = await _repository.GetBackupByIdAsync(backupId, cancellationToken).ConfigureAwait(false);
        if (backup is null)
        {
            return OperationResult.Fail("Backup not found.");
        }

        var integrity = await VerifyBackupIntegrityAsync(backupId, cancellationToken).ConfigureAwait(false);
        if (!integrity.IsValid)
        {
            return OperationResult.Fail($"Cannot restore corrupted backup: {integrity.Message}");
        }

        // Always create a safety backup of the current live files before restoring.
        var game = await _repository.GetGameByIdAsync(backup.GameId, cancellationToken).ConfigureAwait(false);
        if (game is not null)
        {
            var preRestore = await CreateBackupAsync(
                game.Id,
                BackupTrigger.PreRestore,
                game.ActiveProfileId,
                notes: $"Automatic safety backup before restoring backup from {backup.CreatedAtUtc:yyyy-MM-dd HH:mm} UTC.",
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (!preRestore.Success)
            {
                return OperationResult.Fail($"Restore aborted because safety backup failed: {preRestore.Message}");
            }
        }

        var restoredCount = 0;
        var warnings = new List<string>();
        try
        {
            foreach (var file in backup.Files)
            {
                if (!file.ExistedOnDisk)
                {
                    warnings.Add($"'{file.Label}' did not exist when this backup was created; left untouched on disk.");
                    continue;
                }

                var backupFilePath = Path.Combine(backup.BackupDirectory, file.BackupRelativePath);
                await AtomicFileWriter.CopyFileAtomicAsync(
                    backupFilePath,
                    file.OriginalFilePath,
                    createDirectoryIfMissing: true,
                    cancellationToken).ConfigureAwait(false);

                restoredCount++;

                if (game is not null && game.ConfigFiles.Any(c => c.Id == file.ConfigFileId))
                {
                    await _repository.UpdateConfigFileHashesAsync(
                        file.ConfigFileId,
                        file.Sha256Hash,
                        file.Sha256Hash,
                        cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return OperationResult.Fail($"Restore failed after restoring {restoredCount} file(s): {ex.Message}");
        }

        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = backup.GameId,
            GameName = backup.GameName,
            ProfileName = backup.ProfileName,
            Action = "Backup Restored",
            Details = $"Restored {restoredCount} file(s) from backup created {backup.CreatedAtUtc:yyyy-MM-dd HH:mm} UTC.",
            Severity = ActivitySeverity.Success
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult.Ok($"Restored {restoredCount} file(s) for '{backup.GameName}'.", warnings);
    }

    public async Task<OperationResult> DeleteBackupAsync(string backupId, CancellationToken cancellationToken = default)
    {
        var backup = await _repository.GetBackupByIdAsync(backupId, cancellationToken).ConfigureAwait(false);
        if (backup is null)
        {
            return OperationResult.Fail("Backup not found.");
        }

        TryDeleteDirectory(backup.BackupDirectory);
        await _repository.DeleteBackupAsync(backupId, cancellationToken).ConfigureAwait(false);
        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = backup.GameId,
            GameName = backup.GameName,
            ProfileName = backup.ProfileName,
            Action = "Backup Deleted",
            Details = $"Deleted {backup.Trigger} backup from {backup.CreatedAtUtc:yyyy-MM-dd HH:mm} UTC.",
            Severity = ActivitySeverity.Info
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult.Ok("Backup deleted.");
    }

    private async Task EnforceRetentionPolicyAsync(string gameId, int maxAutoBackups, CancellationToken cancellationToken)
    {
        var limit = Math.Max(1, maxAutoBackups);
        var backups = await _repository.GetBackupsAsync(gameId, cancellationToken).ConfigureAwait(false);

        // Only prune automatic PreApply backups; preserve Manual, PreRestore, and InitialImport backups.
        var autoBackups = backups
            .Where(b => b.Trigger == BackupTrigger.PreApply)
            .OrderByDescending(b => b.CreatedAtUtc)
            .Skip(limit)
            .ToList();

        foreach (var old in autoBackups)
        {
            TryDeleteDirectory(old.BackupDirectory);
            await _repository.DeleteBackupAsync(old.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    private static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "config.dat";
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "config.dat" : cleaned;
    }

    private static void TryDeleteDirectory(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }
}
