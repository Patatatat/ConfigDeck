namespace ConfigDeck.Core.Models;

public enum FileSyncStatus
{
    InSync = 0,
    ModifiedExternally = 1,
    Missing = 2,
    Inaccessible = 3,
    NoActiveProfile = 4
}

public sealed class ChangeDetectionItem
{
    public string GameId { get; set; } = string.Empty;
    public string GameName { get; set; } = string.Empty;
    public string ConfigFileId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public FileSyncStatus Status { get; set; }
    public string? ExpectedHash { get; set; }
    public string? CurrentHash { get; set; }
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset CheckedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class OperationResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Warnings { get; set; } = [];

    public static OperationResult Ok(string message = "", IEnumerable<string>? warnings = null) => new()
    {
        Success = true,
        Message = message,
        Warnings = warnings?.ToList() ?? []
    };

    public static OperationResult Fail(string message) => new()
    {
        Success = false,
        Message = message
    };
}

public sealed class OperationResult<T>
{
    public bool Success { get; set; }
    public T? Value { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> Warnings { get; set; } = [];

    public static OperationResult<T> Ok(T value, string message = "", IEnumerable<string>? warnings = null) => new()
    {
        Success = true,
        Value = value,
        Message = message,
        Warnings = warnings?.ToList() ?? []
    };

    public static OperationResult<T> Fail(string message) => new()
    {
        Success = false,
        Message = message
    };
}

public sealed class ApplyProfileResult
{
    public bool Success { get; set; }
    public bool RequiresExternalChangeConfirmation { get; set; }
    public string Message { get; set; } = string.Empty;
    public ValidationResult? ValidationResult { get; set; }
    public BackupRecord? BackupRecord { get; set; }
    public List<ChangeDetectionItem> ExternalChanges { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
}

public sealed class BackupIntegrityResult
{
    public bool IsValid { get; set; }
    public string Message { get; set; } = string.Empty;
    public List<string> CorruptedOrMissingFiles { get; set; } = [];
}
