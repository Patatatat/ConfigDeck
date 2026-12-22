using System.Text.Json;
using System.Text.Json.Serialization;
using ConfigDeck.Core.Abstractions;
using ConfigDeck.Core.Models;
using ConfigDeck.Core.Parsing;
using ConfigDeck.Core.Utilities;

namespace ConfigDeck.Core.Services;

public interface IProfileManager
{
    Task<IReadOnlyList<ConfigProfile>> GetProfilesForGameAsync(string gameId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ConfigProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default);
    Task<ConfigProfile?> GetProfileByIdAsync(string profileId, CancellationToken cancellationToken = default);

    Task<OperationResult<ConfigProfile>> CreateProfileFromLiveFilesAsync(
        string gameId,
        string name,
        string description,
        string category,
        bool createInitialBackup = true,
        CancellationToken cancellationToken = default);

    Task<OperationResult<ConfigProfile>> CreateBlankOrClonedProfileAsync(
        string gameId,
        string name,
        string description,
        string category,
        string? sourceProfileId = null,
        CancellationToken cancellationToken = default);

    Task<OperationResult<ConfigProfile>> DuplicateProfileAsync(
        string sourceProfileId,
        string newName,
        CancellationToken cancellationToken = default);

    Task<OperationResult<ConfigProfile>> RenameProfileAsync(
        string profileId,
        string newName,
        string? description = null,
        string? category = null,
        CancellationToken cancellationToken = default);

    Task<OperationResult<ProfileFileSnapshot>> UpdateSnapshotContentAsync(
        string profileId,
        string configFileId,
        string newContent,
        ConfigFormat? formatOverride = null,
        CancellationToken cancellationToken = default);

    Task<OperationResult> DeleteProfileAsync(string profileId, CancellationToken cancellationToken = default);

    Task<OperationResult<ProfileFileSnapshot>> ImportConfigFileIntoProfileAsync(
        string profileId,
        string configFileId,
        string sourceFilePath,
        CancellationToken cancellationToken = default);

    Task<OperationResult> ExportSnapshotToFileAsync(
        string profileId,
        string configFileId,
        string destinationFilePath,
        CancellationToken cancellationToken = default);

    Task<OperationResult> ExportProfileBundleAsync(
        string profileId,
        string destinationFilePath,
        CancellationToken cancellationToken = default);

    Task<OperationResult<ConfigProfile>> ImportProfileBundleAsync(
        string gameId,
        string bundleFilePath,
        string? overrideName = null,
        CancellationToken cancellationToken = default);
}

public sealed class ProfileManager : IProfileManager
{
    private static readonly JsonSerializerOptions BundleJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IConfigRepository _repository;
    private readonly IConfigParserRegistry _parserRegistry;
    private readonly IBackupManager _backupManager;

    public ProfileManager(
        IConfigRepository repository,
        IConfigParserRegistry parserRegistry,
        IBackupManager backupManager)
    {
        _repository = repository;
        _parserRegistry = parserRegistry;
        _backupManager = backupManager;
    }

    public Task<IReadOnlyList<ConfigProfile>> GetProfilesForGameAsync(string gameId, CancellationToken cancellationToken = default) =>
        _repository.GetProfilesForGameAsync(gameId, cancellationToken);

    public Task<IReadOnlyList<ConfigProfile>> GetAllProfilesAsync(CancellationToken cancellationToken = default) =>
        _repository.GetAllProfilesAsync(cancellationToken);

    public Task<ConfigProfile?> GetProfileByIdAsync(string profileId, CancellationToken cancellationToken = default) =>
        _repository.GetProfileByIdAsync(profileId, cancellationToken);

    public async Task<OperationResult<ConfigProfile>> CreateProfileFromLiveFilesAsync(
        string gameId,
        string name,
        string description,
        string category,
        bool createInitialBackup = true,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return OperationResult<ConfigProfile>.Fail("Profile name is required.");
        }

        var game = await _repository.GetGameByIdAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return OperationResult<ConfigProfile>.Fail("Game not found.");
        }

        var existing = await _repository.GetProfilesForGameAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (existing.Any(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return OperationResult<ConfigProfile>.Fail($"A profile named '{name.Trim()}' already exists for '{game.Name}'.");
        }

        var now = DateTimeOffset.UtcNow;
        var profile = new ConfigProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            GameId = gameId,
            Name = name.Trim(),
            Description = (description ?? string.Empty).Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? "Custom" : category.Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var warnings = new List<string>();
        foreach (var cfgFile in game.ConfigFiles)
        {
            if (!File.Exists(cfgFile.FilePath))
            {
                warnings.Add($"Skipped '{cfgFile.Label}' because the file does not exist on disk.");
                continue;
            }

            try
            {
                var content = await Sha256Hashing.ReadAllTextSharedAsync(cfgFile.FilePath, cancellationToken).ConfigureAwait(false);
                var format = cfgFile.Format == ConfigFormat.Auto
                    ? _parserRegistry.DetectFormat(content, cfgFile.FilePath)
                    : cfgFile.Format;

                profile.Snapshots.Add(new ProfileFileSnapshot
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ProfileId = profile.Id,
                    ConfigFileId = cfgFile.Id,
                    Format = format,
                    Content = content,
                    ContentHash = Sha256Hashing.ComputeStringHash(content),
                    UpdatedAtUtc = now
                });
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                warnings.Add($"Could not read '{cfgFile.Label}': {ex.Message}");
            }
        }

        if (createInitialBackup && existing.Count == 0 && game.ConfigFiles.Any(f => File.Exists(f.FilePath)))
        {
            await _backupManager.CreateBackupAsync(
                game.Id,
                BackupTrigger.InitialImport,
                profile.Id,
                profile.Name,
                "Initial backup captured when importing the first profile.",
                cancellationToken).ConfigureAwait(false);
        }

        await _repository.UpsertProfileAsync(profile, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrEmpty(game.ActiveProfileId))
        {
            game.ActiveProfileId = profile.Id;
            game.UpdatedAtUtc = now;
            await _repository.UpsertGameAsync(game, cancellationToken).ConfigureAwait(false);
        }

        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = game.Id,
            GameName = game.Name,
            ProfileName = profile.Name,
            Action = "Profile Created",
            Details = $"Captured live files ({profile.Snapshots.Count} snapshot(s)).",
            Severity = ActivitySeverity.Success
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult<ConfigProfile>.Ok(profile, $"Created profile '{profile.Name}' from live files.", warnings);
    }

    public async Task<OperationResult<ConfigProfile>> CreateBlankOrClonedProfileAsync(
        string gameId,
        string name,
        string description,
        string category,
        string? sourceProfileId = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return OperationResult<ConfigProfile>.Fail("Profile name is required.");
        }

        var game = await _repository.GetGameByIdAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return OperationResult<ConfigProfile>.Fail("Game not found.");
        }

        var existing = await _repository.GetProfilesForGameAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (existing.Any(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return OperationResult<ConfigProfile>.Fail($"A profile named '{name.Trim()}' already exists for '{game.Name}'.");
        }

        ConfigProfile? source = null;
        if (!string.IsNullOrWhiteSpace(sourceProfileId))
        {
            source = await _repository.GetProfileByIdAsync(sourceProfileId, cancellationToken).ConfigureAwait(false);
        }

        var now = DateTimeOffset.UtcNow;
        var profile = new ConfigProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            GameId = gameId,
            Name = name.Trim(),
            Description = (description ?? string.Empty).Trim(),
            Category = string.IsNullOrWhiteSpace(category) ? "Custom" : category.Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        if (source is not null)
        {
            foreach (var snap in source.Snapshots)
            {
                profile.Snapshots.Add(new ProfileFileSnapshot
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ProfileId = profile.Id,
                    ConfigFileId = snap.ConfigFileId,
                    Format = snap.Format,
                    Content = snap.Content,
                    ContentHash = snap.ContentHash,
                    UpdatedAtUtc = now
                });
            }
        }
        else
        {
            foreach (var cfgFile in game.ConfigFiles)
            {
                profile.Snapshots.Add(new ProfileFileSnapshot
                {
                    Id = Guid.NewGuid().ToString("N"),
                    ProfileId = profile.Id,
                    ConfigFileId = cfgFile.Id,
                    Format = cfgFile.Format == ConfigFormat.Auto ? ConfigFormat.Raw : cfgFile.Format,
                    Content = string.Empty,
                    ContentHash = Sha256Hashing.ComputeStringHash(string.Empty),
                    UpdatedAtUtc = now
                });
            }
        }

        await _repository.UpsertProfileAsync(profile, cancellationToken).ConfigureAwait(false);
        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = game.Id,
            GameName = game.Name,
            ProfileName = profile.Name,
            Action = "Profile Created",
            Details = source is not null ? $"Cloned from '{source.Name}'." : "Created empty profile.",
            Severity = ActivitySeverity.Success
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult<ConfigProfile>.Ok(profile, $"Created profile '{profile.Name}'.");
    }

    public async Task<OperationResult<ConfigProfile>> DuplicateProfileAsync(
        string sourceProfileId,
        string newName,
        CancellationToken cancellationToken = default)
    {
        var source = await _repository.GetProfileByIdAsync(sourceProfileId, cancellationToken).ConfigureAwait(false);
        if (source is null)
        {
            return OperationResult<ConfigProfile>.Fail("Source profile not found.");
        }

        return await CreateBlankOrClonedProfileAsync(
            source.GameId,
            newName,
            source.Description,
            source.Category,
            source.Id,
            cancellationToken).ConfigureAwait(false);
    }

    public async Task<OperationResult<ConfigProfile>> RenameProfileAsync(
        string profileId,
        string newName,
        string? description = null,
        string? category = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            return OperationResult<ConfigProfile>.Fail("Profile name is required.");
        }

        var profile = await _repository.GetProfileByIdAsync(profileId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return OperationResult<ConfigProfile>.Fail("Profile not found.");
        }

        var siblings = await _repository.GetProfilesForGameAsync(profile.GameId, cancellationToken).ConfigureAwait(false);
        if (siblings.Any(p => p.Id != profile.Id && string.Equals(p.Name, newName.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            return OperationResult<ConfigProfile>.Fail($"Another profile named '{newName.Trim()}' already exists.");
        }

        var oldName = profile.Name;
        profile.Name = newName.Trim();
        if (description is not null) profile.Description = description.Trim();
        if (!string.IsNullOrWhiteSpace(category)) profile.Category = category.Trim();
        profile.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _repository.UpsertProfileAsync(profile, cancellationToken).ConfigureAwait(false);
        var game = await _repository.GetGameByIdAsync(profile.GameId, cancellationToken).ConfigureAwait(false);
        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = profile.GameId,
            GameName = game?.Name ?? string.Empty,
            ProfileName = profile.Name,
            Action = "Profile Renamed",
            Details = $"Renamed '{oldName}' to '{profile.Name}'.",
            Severity = ActivitySeverity.Info
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult<ConfigProfile>.Ok(profile, $"Renamed profile to '{profile.Name}'.");
    }

    public async Task<OperationResult<ProfileFileSnapshot>> UpdateSnapshotContentAsync(
        string profileId,
        string configFileId,
        string newContent,
        ConfigFormat? formatOverride = null,
        CancellationToken cancellationToken = default)
    {
        var profile = await _repository.GetProfileByIdAsync(profileId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return OperationResult<ProfileFileSnapshot>.Fail("Profile not found.");
        }

        var game = await _repository.GetGameByIdAsync(profile.GameId, cancellationToken).ConfigureAwait(false);
        var cfgFile = game?.ConfigFiles.FirstOrDefault(f => f.Id == configFileId);
        if (cfgFile is null)
        {
            return OperationResult<ProfileFileSnapshot>.Fail("Tracked configuration file not found.");
        }

        var content = newContent ?? string.Empty;
        var existing = profile.Snapshots.FirstOrDefault(s => s.ConfigFileId == configFileId);
        var format = formatOverride ?? existing?.Format ??
                     (cfgFile.Format == ConfigFormat.Auto
                         ? _parserRegistry.DetectFormat(content, cfgFile.FilePath)
                         : cfgFile.Format);

        var snapshot = existing ?? new ProfileFileSnapshot
        {
            Id = Guid.NewGuid().ToString("N"),
            ProfileId = profileId,
            ConfigFileId = configFileId
        };

        snapshot.Format = format;
        snapshot.Content = content;
        snapshot.ContentHash = Sha256Hashing.ComputeStringHash(content);
        snapshot.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await _repository.UpsertSnapshotAsync(snapshot, cancellationToken).ConfigureAwait(false);
        profile.UpdatedAtUtc = snapshot.UpdatedAtUtc;
        await _repository.UpsertProfileAsync(profile, cancellationToken).ConfigureAwait(false);

        return OperationResult<ProfileFileSnapshot>.Ok(snapshot, $"Saved '{cfgFile.Label}' in profile '{profile.Name}'.");
    }

    public async Task<OperationResult> DeleteProfileAsync(string profileId, CancellationToken cancellationToken = default)
    {
        var profile = await _repository.GetProfileByIdAsync(profileId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return OperationResult.Fail("Profile not found.");
        }

        var game = await _repository.GetGameByIdAsync(profile.GameId, cancellationToken).ConfigureAwait(false);
        await _repository.DeleteProfileAsync(profileId, cancellationToken).ConfigureAwait(false);
        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = profile.GameId,
            GameName = game?.Name ?? string.Empty,
            ProfileName = profile.Name,
            Action = "Profile Deleted",
            Details = "Removed profile from ConfigDeck. Disk files and backups were preserved.",
            Severity = ActivitySeverity.Info
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult.Ok($"Deleted profile '{profile.Name}'.");
    }

    public async Task<OperationResult<ProfileFileSnapshot>> ImportConfigFileIntoProfileAsync(
        string profileId,
        string configFileId,
        string sourceFilePath,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(sourceFilePath))
        {
            return OperationResult<ProfileFileSnapshot>.Fail("Source file does not exist.");
        }

        try
        {
            var content = await Sha256Hashing.ReadAllTextSharedAsync(sourceFilePath, cancellationToken).ConfigureAwait(false);
            var detected = _parserRegistry.DetectFormat(content, sourceFilePath);
            return await UpdateSnapshotContentAsync(profileId, configFileId, content, detected, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return OperationResult<ProfileFileSnapshot>.Fail($"Failed to read file: {ex.Message}");
        }
    }

    public async Task<OperationResult> ExportSnapshotToFileAsync(
        string profileId,
        string configFileId,
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        var profile = await _repository.GetProfileByIdAsync(profileId, cancellationToken).ConfigureAwait(false);
        var snapshot = profile?.Snapshots.FirstOrDefault(s => s.ConfigFileId == configFileId);
        if (snapshot is null)
        {
            return OperationResult.Fail("Snapshot not found.");
        }

        try
        {
            await AtomicFileWriter.WriteAllTextAsync(destinationFilePath, snapshot.Content, true, cancellationToken)
                .ConfigureAwait(false);
            return OperationResult.Ok($"Exported configuration file to '{Path.GetFileName(destinationFilePath)}'.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return OperationResult.Fail($"Export failed: {ex.Message}");
        }
    }

    public async Task<OperationResult> ExportProfileBundleAsync(
        string profileId,
        string destinationFilePath,
        CancellationToken cancellationToken = default)
    {
        var profile = await _repository.GetProfileByIdAsync(profileId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return OperationResult.Fail("Profile not found.");
        }

        var game = await _repository.GetGameByIdAsync(profile.GameId, cancellationToken).ConfigureAwait(false);
        var fileMap = game?.ConfigFiles.ToDictionary(f => f.Id, StringComparer.Ordinal)
                      ?? new Dictionary<string, GameConfigFile>(StringComparer.Ordinal);

        // Intentionally excludes machine-specific absolute paths.
        var bundle = new ProfileExportBundle
        {
            ProfileName = profile.Name,
            Description = profile.Description,
            Category = profile.Category,
            ExportedAtUtc = DateTimeOffset.UtcNow,
            Files = profile.Snapshots.Select(s =>
            {
                fileMap.TryGetValue(s.ConfigFileId, out var cfg);
                return new ProfileExportFileItem
                {
                    Label = cfg?.Label ?? "Config",
                    RelativeFileName = cfg is not null ? Path.GetFileName(cfg.FilePath) : "config.txt",
                    Format = s.Format,
                    Content = s.Content
                };
            }).ToList()
        };

        try
        {
            var json = JsonSerializer.Serialize(bundle, BundleJsonOptions);
            await AtomicFileWriter.WriteAllTextAsync(destinationFilePath, json, true, cancellationToken)
                .ConfigureAwait(false);
            return OperationResult.Ok($"Exported profile bundle '{profile.Name}'.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return OperationResult.Fail($"Failed to export bundle: {ex.Message}");
        }
    }

    public async Task<OperationResult<ConfigProfile>> ImportProfileBundleAsync(
        string gameId,
        string bundleFilePath,
        string? overrideName = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(bundleFilePath))
        {
            return OperationResult<ConfigProfile>.Fail("Bundle file not found.");
        }

        var game = await _repository.GetGameByIdAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return OperationResult<ConfigProfile>.Fail("Game not found.");
        }

        ProfileExportBundle? bundle;
        try
        {
            var json = await Sha256Hashing.ReadAllTextSharedAsync(bundleFilePath, cancellationToken).ConfigureAwait(false);
            bundle = JsonSerializer.Deserialize<ProfileExportBundle>(json, BundleJsonOptions);
        }
        catch (Exception ex)
        {
            return OperationResult<ConfigProfile>.Fail($"Invalid profile bundle file: {ex.Message}");
        }

        if (bundle is null || string.IsNullOrWhiteSpace(bundle.ProfileName))
        {
            return OperationResult<ConfigProfile>.Fail("Profile bundle is missing required metadata.");
        }

        var targetName = !string.IsNullOrWhiteSpace(overrideName) ? overrideName.Trim() : bundle.ProfileName.Trim();
        var existing = await _repository.GetProfilesForGameAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (existing.Any(p => string.Equals(p.Name, targetName, StringComparison.OrdinalIgnoreCase)))
        {
            targetName = $"{targetName} (Imported {DateTime.Now:HHmm})";
        }

        var now = DateTimeOffset.UtcNow;
        var profile = new ConfigProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            GameId = game.Id,
            Name = targetName,
            Description = bundle.Description ?? string.Empty,
            Category = string.IsNullOrWhiteSpace(bundle.Category) ? "Custom" : bundle.Category,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var warnings = new List<string>();
        foreach (var item in bundle.Files)
        {
            var match = game.ConfigFiles.FirstOrDefault(f =>
                            string.Equals(f.Label, item.Label, StringComparison.OrdinalIgnoreCase))
                        ?? game.ConfigFiles.FirstOrDefault(f =>
                            string.Equals(Path.GetFileName(f.FilePath), item.RelativeFileName, StringComparison.OrdinalIgnoreCase));

            if (match is null)
            {
                warnings.Add($"Unmatched bundle file '{item.Label}' ({item.RelativeFileName}) was skipped.");
                continue;
            }

            profile.Snapshots.Add(new ProfileFileSnapshot
            {
                Id = Guid.NewGuid().ToString("N"),
                ProfileId = profile.Id,
                ConfigFileId = match.Id,
                Format = item.Format,
                Content = item.Content ?? string.Empty,
                ContentHash = Sha256Hashing.ComputeStringHash(item.Content ?? string.Empty),
                UpdatedAtUtc = now
            });
        }

        await _repository.UpsertProfileAsync(profile, cancellationToken).ConfigureAwait(false);
        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = game.Id,
            GameName = game.Name,
            ProfileName = profile.Name,
            Action = "Profile Imported",
            Details = $"Imported bundle with {profile.Snapshots.Count} matching snapshot(s).",
            Severity = ActivitySeverity.Success
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult<ConfigProfile>.Ok(profile, $"Imported profile '{profile.Name}'.", warnings);
    }
}
