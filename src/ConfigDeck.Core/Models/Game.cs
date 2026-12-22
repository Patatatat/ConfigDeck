namespace ConfigDeck.Core.Models;

public sealed class Game
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string InstallDirectory { get; set; } = string.Empty;
    public string? IconPath { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string? ActiveProfileId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<GameConfigFile> ConfigFiles { get; set; } = [];
}

public sealed class GameConfigFile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GameId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public ConfigFormat Format { get; set; } = ConfigFormat.Auto;
    public bool IsRequired { get; set; } = true;
    public string? LastAppliedHash { get; set; }
    public string? LastSeenHash { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
