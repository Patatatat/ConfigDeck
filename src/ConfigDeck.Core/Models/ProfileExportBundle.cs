namespace ConfigDeck.Core.Models;

/// <summary>
/// Portable, privacy-safe export bundle for a configuration profile.
/// Intentionally omits machine-specific absolute paths and user identifiers.
/// </summary>
public sealed class ProfileExportBundle
{
    public string SchemaVersion { get; set; } = "1.0";
    public string Application { get; set; } = "ConfigDeck";
    public string ProfileName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Category { get; set; } = "Custom";
    public DateTimeOffset ExportedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public List<ProfileExportFileItem> Files { get; set; } = [];
}

public sealed class ProfileExportFileItem
{
    public string Label { get; set; } = string.Empty;
    public string RelativeFileName { get; set; } = string.Empty;
    public ConfigFormat Format { get; set; } = ConfigFormat.Raw;
    public string Content { get; set; } = string.Empty;
}
