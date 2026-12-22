using ConfigDeck.Core.Abstractions;
using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Services;

public interface IGameManager
{
    Task<IReadOnlyList<Game>> GetAllGamesAsync(CancellationToken cancellationToken = default);
    Task<Game?> GetGameByIdAsync(string gameId, CancellationToken cancellationToken = default);
    Task<OperationResult<Game>> AddGameAsync(
        string name,
        string installDirectory,
        string? iconPath,
        string notes,
        IReadOnlyList<GameConfigFile> configFiles,
        CancellationToken cancellationToken = default);
    Task<OperationResult<Game>> UpdateGameAsync(Game game, CancellationToken cancellationToken = default);
    Task<OperationResult> RemoveGameAsync(string gameId, CancellationToken cancellationToken = default);
}

public sealed class GameManager : IGameManager
{
    private readonly IConfigRepository _repository;

    public GameManager(IConfigRepository repository)
    {
        _repository = repository;
    }

    public Task<IReadOnlyList<Game>> GetAllGamesAsync(CancellationToken cancellationToken = default) =>
        _repository.GetAllGamesAsync(cancellationToken);

    public Task<Game?> GetGameByIdAsync(string gameId, CancellationToken cancellationToken = default) =>
        _repository.GetGameByIdAsync(gameId, cancellationToken);

    public async Task<OperationResult<Game>> AddGameAsync(
        string name,
        string installDirectory,
        string? iconPath,
        string notes,
        IReadOnlyList<GameConfigFile> configFiles,
        CancellationToken cancellationToken = default)
    {
        var validationError = ValidateGameInput(name, configFiles);
        if (validationError is not null)
        {
            return OperationResult<Game>.Fail(validationError);
        }

        var now = DateTimeOffset.UtcNow;
        var game = new Game
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name.Trim(),
            InstallDirectory = (installDirectory ?? string.Empty).Trim(),
            IconPath = string.IsNullOrWhiteSpace(iconPath) ? null : iconPath.Trim(),
            Notes = (notes ?? string.Empty).Trim(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            ConfigFiles = configFiles.Select(f => new GameConfigFile
            {
                Id = string.IsNullOrWhiteSpace(f.Id) ? Guid.NewGuid().ToString("N") : f.Id,
                Label = string.IsNullOrWhiteSpace(f.Label) ? Path.GetFileName(f.FilePath) : f.Label.Trim(),
                FilePath = f.FilePath.Trim(),
                Format = f.Format,
                IsRequired = f.IsRequired,
                CreatedAtUtc = now
            }).ToList()
        };

        await _repository.UpsertGameAsync(game, cancellationToken).ConfigureAwait(false);
        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = game.Id,
            GameName = game.Name,
            Action = "Game Added",
            Details = $"Registered with {game.ConfigFiles.Count} configuration file(s).",
            Severity = ActivitySeverity.Success
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult<Game>.Ok(game, $"Added '{game.Name}' to ConfigDeck.");
    }

    public async Task<OperationResult<Game>> UpdateGameAsync(Game game, CancellationToken cancellationToken = default)
    {
        var validationError = ValidateGameInput(game.Name, game.ConfigFiles);
        if (validationError is not null)
        {
            return OperationResult<Game>.Fail(validationError);
        }

        game.Name = game.Name.Trim();
        game.InstallDirectory = (game.InstallDirectory ?? string.Empty).Trim();
        game.IconPath = string.IsNullOrWhiteSpace(game.IconPath) ? null : game.IconPath.Trim();
        game.Notes = (game.Notes ?? string.Empty).Trim();
        game.UpdatedAtUtc = DateTimeOffset.UtcNow;

        foreach (var file in game.ConfigFiles)
        {
            file.GameId = game.Id;
            if (string.IsNullOrWhiteSpace(file.Id))
            {
                file.Id = Guid.NewGuid().ToString("N");
            }
            file.FilePath = file.FilePath.Trim();
            file.Label = string.IsNullOrWhiteSpace(file.Label) ? Path.GetFileName(file.FilePath) : file.Label.Trim();
        }

        await _repository.UpsertGameAsync(game, cancellationToken).ConfigureAwait(false);
        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = game.Id,
            GameName = game.Name,
            Action = "Game Updated",
            Details = $"Updated details and {game.ConfigFiles.Count} configuration file path(s).",
            Severity = ActivitySeverity.Info
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult<Game>.Ok(game, $"Updated '{game.Name}'.");
    }

    public async Task<OperationResult> RemoveGameAsync(string gameId, CancellationToken cancellationToken = default)
    {
        var game = await _repository.GetGameByIdAsync(gameId, cancellationToken).ConfigureAwait(false);
        if (game is null)
        {
            return OperationResult.Fail("Game not found.");
        }

        // Only removes ConfigDeck metadata and profiles; never touches actual game files or backups.
        await _repository.DeleteGameAsync(gameId, cancellationToken).ConfigureAwait(false);
        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameId = null,
            GameName = game.Name,
            Action = "Game Removed",
            Details = "Removed from ConfigDeck. Actual game files and backups were preserved.",
            Severity = ActivitySeverity.Info
        }, cancellationToken).ConfigureAwait(false);

        return OperationResult.Ok($"Removed '{game.Name}' from ConfigDeck. Actual game files and backups were not deleted.");
    }

    private static string? ValidateGameInput(string name, IReadOnlyList<GameConfigFile> configFiles)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "Game name is required.";
        }

        var pathComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;
        var seenPaths = new HashSet<string>(pathComparer);

        foreach (var file in configFiles)
        {
            if (string.IsNullOrWhiteSpace(file.FilePath))
            {
                return "All configuration file entries must have a valid file path.";
            }

            string normalized;
            try
            {
                normalized = Path.GetFullPath(file.FilePath.Trim());
            }
            catch (Exception ex)
            {
                return $"Invalid configuration file path '{file.FilePath}': {ex.Message}";
            }

            if (!seenPaths.Add(normalized))
            {
                return $"Duplicate configuration file path detected: '{file.FilePath}'.";
            }
        }

        return null;
    }
}
