namespace ConfigDeck.Core.Models;

public enum BackupTrigger
{
    PreApply = 0,
    Manual = 1,
    PreRestore = 2,
    InitialImport = 3
}

public sealed class BackupRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string GameId { get; set; } = string.Empty;
    public string GameName { get; set; } = string.Empty;
    public string? ProfileId { get; set; }
    public string? ProfileName { get; set; }
    public BackupTrigger Trigger { get; set; } = BackupTrigger.Manual;
    public string BackupDirectory { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public int FileCount { get; set; }
    public long TotalSizeBytes { get; set; }
    public List<BackupFileEntry> Files { get; set; } = [];
}

public sealed class BackupFileEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string BackupId { get; set; } = string.Empty;
    public string ConfigFileId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string OriginalFilePath { get; set; } = string.Empty;
    public string BackupRelativePath { get; set; } = string.Empty;
    public string Sha256Hash { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public bool ExistedOnDisk { get; set; }
}
