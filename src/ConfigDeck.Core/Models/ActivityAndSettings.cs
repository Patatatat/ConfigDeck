namespace ConfigDeck.Core.Models;

public enum ActivitySeverity
{
    Info = 0,
    Success = 1,
    Warning = 2,
    Error = 3
}

public sealed class ActivityLogEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string? GameId { get; set; }
    public string GameName { get; set; } = string.Empty;
    public string? ProfileName { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public ActivitySeverity Severity { get; set; } = ActivitySeverity.Info;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AppSettings
{
    public int MaxAutoBackupsPerGame { get; set; } = 20;
    public bool EnableExternalChangeMonitoring { get; set; } = true;
    public int ChangeScanIntervalSeconds { get; set; } = 10;
    public bool ConfirmBeforeDelete { get; set; } = true;
    public string? BackupDirectoryOverride { get; set; }
}
