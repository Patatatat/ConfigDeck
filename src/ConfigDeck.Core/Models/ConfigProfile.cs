namespace ConfigDeck.Core.Models;

public sealed class ConfigProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GameId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "Custom";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<ProfileFileSnapshot> Snapshots { get; set; } = [];
}

public sealed class ProfileFileSnapshot
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProfileId { get; set; } = string.Empty;
    public string ConfigFileId { get; set; } = string.Empty;
    public ConfigFormat Format { get; set; } = ConfigFormat.Raw;
    public string Content { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public static class ProfileCategories
{
    public static readonly IReadOnlyList<string> Presets =
    [
        "Competitive",
        "High Graphics",
        "Low Graphics",
        "Performance",
        "Custom"
    ];
}
