namespace ConfigDeck.Core.Models;

public enum ValidationSeverity
{
    Warning = 0,
    Error = 1
}

public sealed class ValidationIssue
{
    public ValidationSeverity Severity { get; set; } = ValidationSeverity.Error;
    public string Message { get; set; } = string.Empty;
    public int? LineNumber { get; set; }
    public string? Key { get; set; }
    public string? FileLabel { get; set; }

    public override string ToString()
    {
        var prefix = Severity == ValidationSeverity.Error ? "Error" : "Warning";
        var location = !string.IsNullOrEmpty(FileLabel) ? $"[{FileLabel}] " : string.Empty;
        var line = LineNumber.HasValue ? $" (line {LineNumber.Value})" : string.Empty;
        var key = !string.IsNullOrEmpty(Key) ? $" [{Key}]" : string.Empty;
        return $"{prefix}: {location}{Message}{key}{line}";
    }
}

public sealed class ValidationResult
{
    public List<ValidationIssue> Issues { get; set; } = [];
    public bool IsValid => Issues.All(i => i.Severity != ValidationSeverity.Error);
    public bool HasWarnings => Issues.Any(i => i.Severity == ValidationSeverity.Warning);

    public static ValidationResult Ok() => new();

    public static ValidationResult Error(string message, int? lineNumber = null, string? key = null, string? fileLabel = null)
    {
        var result = new ValidationResult();
        result.Issues.Add(new ValidationIssue
        {
            Severity = ValidationSeverity.Error,
            Message = message,
            LineNumber = lineNumber,
            Key = key,
            FileLabel = fileLabel
        });
        return result;
    }

    public void AddError(string message, int? lineNumber = null, string? key = null, string? fileLabel = null)
    {
        Issues.Add(new ValidationIssue
        {
            Severity = ValidationSeverity.Error,
            Message = message,
            LineNumber = lineNumber,
            Key = key,
            FileLabel = fileLabel
        });
    }

    public void AddWarning(string message, int? lineNumber = null, string? key = null, string? fileLabel = null)
    {
        Issues.Add(new ValidationIssue
        {
            Severity = ValidationSeverity.Warning,
            Message = message,
            LineNumber = lineNumber,
            Key = key,
            FileLabel = fileLabel
        });
    }

    public void Merge(ValidationResult other, string? fileLabel = null)
    {
        foreach (var issue in other.Issues)
        {
            Issues.Add(new ValidationIssue
            {
                Severity = issue.Severity,
                Message = issue.Message,
                LineNumber = issue.LineNumber,
                Key = issue.Key,
                FileLabel = issue.FileLabel ?? fileLabel
            });
        }
    }
}
