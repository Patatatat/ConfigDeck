using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Parsing;

/// <summary>
/// Safe fallback parser that never attempts automatic structured parsing or re-serialization.
/// </summary>
public sealed class RawConfigParser : IConfigParser
{
    public ConfigFormat Format => ConfigFormat.Raw;
    public IReadOnlyList<string> Extensions { get; } = [];

    public bool CanParse(string content, string? fileName = null) => true;

    public ParsedConfig Parse(string content)
    {
        var parsed = new ParsedConfig
        {
            Format = ConfigFormat.Raw,
            RawContent = content ?? string.Empty,
            IsStructured = false
        };

        if (content is not null && content.Contains('\0'))
        {
            parsed.Issues.Add(new ValidationIssue
            {
                Severity = ValidationSeverity.Error,
                Message = "Binary content detected (contains NUL bytes). Text editing may corrupt this file."
            });
        }

        return parsed;
    }

    public ValidationResult Validate(string content)
    {
        var result = new ValidationResult();
        if (content is not null && content.Contains('\0'))
        {
            result.AddError("Binary content detected (contains NUL bytes). Text editing is unsafe for this file.");
        }
        return result;
    }

    public string ApplyEdits(string originalContent, IReadOnlyList<ConfigEditOperation> edits) =>
        originalContent ?? string.Empty;
}
