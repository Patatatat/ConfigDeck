using ConfigDeck.Core.Abstractions;
using ConfigDeck.Core.Models;
using ConfigDeck.Core.Utilities;

namespace ConfigDeck.Core.Services;

public interface IConfigApplier
{
    Task<ApplyProfileResult> ApplyProfileAsync(
        string gameId,
        string profileId,
        bool forceOverwriteExternalChanges = false,
        CancellationToken cancellationToken = default);
}

public sealed class ConfigApplier : IConfigApplier
{
    private readonly IConfigRepository _repository;
    private readonly IConfigValidationService _validationService;
    private readonly IChangeDetectionService _changeDetectionService;
    private readonly IBackupManager _backupManager;

    public ConfigApplier(
        IConfigRepository repository,
        IConfigValidationService validationService,
        IChangeDetectionService changeDetectionService,
        IBackupManager backupManager)
    {
        _repository = repository;
        _validationService = validationService;
        _changeDetectionService = changeDetectionService;
        _backupManager = backupManager;
    }

    public async Task<ApplyProfileResult> ApplyProfileAsync(
        string gameId,
        string profileId,
        bool forceOverwriteExternalChanges = false,
        CancellationToken cancellationToken = default)
    {
        var game = await _repository.GetGameByIdAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return new ApplyProfileResult { Success = false, Message = "Game not found." };
        }

        var profile = await _repository.GetProfileByIdAsync(profileId, cancellationToken).ConfigureAwait(false);
        if (profile is null || !string.Equals(profile.GameId, game.Id, StringComparison.Ordinal))
        {
            return new ApplyProfileResult { Success = false, Message = "Profile not found for this game." };
        }

        // 1. Detect external modifications — never silently overwrite.
        if (!forceOverwriteExternalChanges)
        {
            var statusItems = await _changeDetectionService.DetectChangesForGameAsync(game.Id, cancellationToken)
                .ConfigureAwait(false);
            var externalChanges = statusItems
                .Where(s => s.Status == FileSyncStatus.ModifiedExternally)
                .ToList();

            if (externalChanges.Count > 0)
            {
                return new ApplyProfileResult
                {
                    Success = false,
                    RequiresExternalChangeConfirmation = true,
                    ExternalChanges = externalChanges,
                    Message = $"External modifications detected in {externalChanges.Count} file(s). Confirm before overwriting."
                };
            }
        }

        // 2. Validate configuration syntax and target accessibility before touching any file.
        var validation = _validationService.ValidateProfileForApply(game, profile);
        if (!validation.IsValid)
        {
            var firstError = validation.Issues.First(i => i.Severity == ValidationSeverity.Error).ToString();
            return new ApplyProfileResult
            {
                Success = false,
                ValidationResult = validation,
                Message = $"Validation failed: {firstError}"
            };
        }

        // 3. Create & verify a mandatory pre-apply backup.
        var backupResult = await _backupManager.CreateBackupAsync(
            game.Id,
            BackupTrigger.PreApply,
            game.ActiveProfileId,
            notes: $"Automatic backup before applying profile '{profile.Name}'.",
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (!backupResult.Success || backupResult.Value is null)
        {
            return new ApplyProfileResult
            {
                Success = false,
                ValidationResult = validation,
                Message = $"Aborted: failed to create pre-apply backup ({backupResult.Message}). No files were modified."
            };
        }

        var integrity = await _backupManager.VerifyBackupIntegrityAsync(backupResult.Value.Id, cancellationToken)
            .ConfigureAwait(false);
        if (!integrity.IsValid)
        {
            return new ApplyProfileResult
            {
                Success = false,
                ValidationResult = validation,
                Message = $"Aborted: backup integrity verification failed ({integrity.Message}). No files were modified."
            };
        }

        // 4. Atomically apply every snapshot; roll back from backup on any failure.
        var snapshotMap = profile.Snapshots.ToDictionary(s => s.ConfigFileId, StringComparer.Ordinal);
        var backupFileMap = backupResult.Value.Files.ToDictionary(f => f.ConfigFileId, StringComparer.Ordinal);
        var appliedFiles = new List<(GameConfigFile File, string NewHash)>();

        try
        {
            foreach (var cfgFile in game.ConfigFiles)
            {
                if (!snapshotMap.TryGetValue(cfgFile.Id, out var snapshot))
                {
                    continue;
                }

                await AtomicFileWriter.WriteAllTextAsync(
                    cfgFile.FilePath,
                    snapshot.Content,
                    createDirectoryIfMissing: true,
                    cancellationToken).ConfigureAwait(false);

                var writtenHash = await Sha256Hashing.ComputeFileHashAsync(cfgFile.FilePath, cancellationToken)
                    .ConfigureAwait(false);
                appliedFiles.Add((cfgFile, writtenHash));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            var rollbackErrors = await RollbackAppliedFilesAsync(backupResult.Value, backupFileMap, appliedFiles, cancellationToken)
                .ConfigureAwait(false);

            var detail = rollbackErrors.Count == 0
                ? $"Apply failed ({ex.Message}). All modified files were rolled back from backup."
                : $"Apply failed ({ex.Message}). Rollback encountered errors: {string.Join("; ", rollbackErrors)}";

            await _repository.InsertActivityAsync(new ActivityLogEntry
            {
                GameId = game.Id,
                GameName = game.Name,
                ProfileName = profile.Name,
                Action = "Profile Apply Failed",
                Details = detail,
                Severity = ActivitySeverity.Error
            }, cancellationToken).ConfigureAwait(false);

            return new ApplyProfileResult
            {
                Success = false,
                ValidationResult = validation,
                BackupRecord = backupResult.Value,
                Message = detail
            };
        }

        // 5. Commit hashes and active profile state.
        foreach (var (file, newHash) in appliedFiles)
        {
            await _repository.UpdateConfigFileHashesAsync(file.Id, newHash, newHash, cancellationToken)
                .ConfigureAwait(false);
            file.LastAppliedHash = newHash;
            file.LastSeenHash = newHash;
        }

        game.ActiveProfileId = profile.Id;
        game.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _repository.UpsertGameAsync(game, cancellationToken).ConfigureAwait(false);

        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = game.Id,
            GameName = game.Name,
            ProfileName = profile.Name,
            Action = "Profile Applied",
            Details = $"Applied '{profile.Name}' ({appliedFiles.Count} file(s)). Recoverable backup created.",
            Severity = ActivitySeverity.Success
        }, cancellationToken).ConfigureAwait(false);

        return new ApplyProfileResult
        {
            Success = true,
            ValidationResult = validation,
            BackupRecord = backupResult.Value,
            Message = $"Applied profile '{profile.Name}' to '{game.Name}' ({appliedFiles.Count} file(s)).",
            Warnings = validation.Issues
                .Where(i => i.Severity == ValidationSeverity.Warning)
                .Select(i => i.ToString())
                .ToList()
        };
    }

    private static async Task<List<string>> RollbackAppliedFilesAsync(
        BackupRecord backup,
        Dictionary<string, BackupFileEntry> backupFileMap,
        List<(GameConfigFile File, string NewHash)> appliedFiles,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        foreach (var (file, _) in appliedFiles)
        {
            if (!backupFileMap.TryGetValue(file.Id, out var backupEntry))
            {
                continue;
            }

            try
            {
                if (backupEntry.ExistedOnDisk)
                {
                    var backupPath = Path.Combine(backup.BackupDirectory, backupEntry.BackupRelativePath);
                    await AtomicFileWriter.CopyFileAtomicAsync(
                        backupPath,
                        file.FilePath,
                        createDirectoryIfMissing: true,
                        cancellationToken).ConfigureAwait(false);
                }
                else if (File.Exists(file.FilePath))
                {
                    File.Delete(file.FilePath);
                }
            }
            catch (Exception rollbackEx)
            {
                errors.Add($"{file.Label}: {rollbackEx.Message}");
            }
        }

        return errors;
    }
}
