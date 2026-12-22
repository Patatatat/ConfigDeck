using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Parsing;

public interface IConfigParser
{
    ConfigFormat Format { get; }
    IReadOnlyList<string> Extensions { get; }
    bool CanParse(string content, string? fileName = null);
    ParsedConfig Parse(string content);
    ValidationResult Validate(string content);
    string ApplyEdits(string originalContent, IReadOnlyList<ConfigEditOperation> edits);
}
