using System.Text;
using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Parsing;

public sealed class IniConfigParser : IConfigParser
{
    public ConfigFormat Format => ConfigFormat.Ini;
    public IReadOnlyList<string> Extensions { get; } = [".ini", ".inf"];

    public bool CanParse(string content, string? fileName = null)
    {
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName);
            if (Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        var lines = SplitLines(content ?? string.Empty);
        var hasSection = false;
        var hasAssignment = false;
        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith(';') || trimmed.StartsWith('#'))
                continue;
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && !trimmed.StartsWith("[["))
                hasSection = true;
            else if (trimmed.Contains('='))
                hasAssignment = true;
        }

        return hasSection && hasAssignment;
    }

    public ParsedConfig Parse(string content)
    {
        var parsed = new ParsedConfig
        {
            Format = ConfigFormat.Ini,
            RawContent = content ?? string.Empty,
            IsStructured = true
        };

        var lines = SplitLines(content ?? string.Empty);
        var currentSection = string.Empty;
        var occurrenceTracker = new Dictionary<(string Section, string Key), int>(SectionKeyComparer.Instance);

        for (var i = 0; i < lines.Count; i++)
        {
            var lineNumber = i + 1;
            var trimmed = lines[i].Trim();

            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith(';') || trimmed.StartsWith('#'))
            {
                continue;
            }

            if (trimmed.StartsWith('['))
            {
                var closeIdx = trimmed.IndexOf(']');
                if (closeIdx < 0)
                {
                    parsed.Issues.Add(new ValidationIssue
                    {
                        Severity = ValidationSeverity.Error,
                        Message = "Unclosed section header.",
                        LineNumber = lineNumber
                    });
                    continue;
                }

                currentSection = trimmed[1..closeIdx].Trim();
                continue;
            }

            var eqIdx = lines[i].IndexOf('=');
            if (eqIdx < 0)
            {
                parsed.Issues.Add(new ValidationIssue
                {
                    Severity = ValidationSeverity.Warning,
                    Message = "Line does not contain a key=value assignment.",
                    LineNumber = lineNumber
                });
                continue;
            }

            var key = lines[i][..eqIdx].Trim();
            var value = lines[i][(eqIdx + 1)..].Trim();

            if (string.IsNullOrEmpty(key))
            {
                parsed.Issues.Add(new ValidationIssue
                {
                    Severity = ValidationSeverity.Error,
                    Message = "Empty configuration key.",
                    LineNumber = lineNumber
                });
                continue;
            }

            var trackerKey = (currentSection, key);
            var occurrence = occurrenceTracker.GetValueOrDefault(trackerKey, 0);
            occurrenceTracker[trackerKey] = occurrence + 1;

            parsed.Entries.Add(new ConfigEntry
            {
                Section = currentSection,
                Key = key,
                Value = value,
                LineNumber = lineNumber,
                OccurrenceIndex = occurrence
            });
        }

        return parsed;
    }

    public ValidationResult Validate(string content)
    {
        var result = new ValidationResult();
        var parsed = Parse(content);
        result.Issues.AddRange(parsed.Issues);
        return result;
    }

    public string ApplyEdits(string originalContent, IReadOnlyList<ConfigEditOperation> edits)
    {
        if (edits.Count == 0)
        {
            return originalContent;
        }

        var newline = DetectNewline(originalContent);
        var lines = SplitLines(originalContent ?? string.Empty);

        foreach (var edit in edits)
        {
            var currentSection = string.Empty;
            var occurrenceCount = 0;
            var matchedIndex = -1;
            var lastSectionLineIndex = -1;
            var sectionHeaderIndex = -1;

            for (var i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith(';') || trimmed.StartsWith('#'))
                {
                    continue;
                }

                if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
                {
                    currentSection = trimmed[1..^1].Trim();
                    if (string.Equals(currentSection, edit.Section, StringComparison.OrdinalIgnoreCase))
                    {
                        sectionHeaderIndex = i;
                        lastSectionLineIndex = i;
                    }
                    continue;
                }

                if (string.Equals(currentSection, edit.Section, StringComparison.OrdinalIgnoreCase))
                {
                    lastSectionLineIndex = i;
                }

                var eqIdx = lines[i].IndexOf('=');
                if (eqIdx < 0)
                {
                    continue;
                }

                var key = lines[i][..eqIdx].Trim();
                if (string.Equals(currentSection, edit.Section, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(key, edit.Key, StringComparison.OrdinalIgnoreCase))
                {
                    if (occurrenceCount == edit.OccurrenceIndex)
                    {
                        matchedIndex = i;
                        break;
                    }
                    occurrenceCount++;
                }
            }

            if (edit.Kind == ConfigEditKind.Delete)
            {
                if (matchedIndex >= 0)
                {
                    lines.RemoveAt(matchedIndex);
                }
                continue;
            }

            if (matchedIndex >= 0)
            {
                var existing = lines[matchedIndex];
                var eqIdx = existing.IndexOf('=');
                var left = existing[..eqIdx];
                var hasSpaceBeforeEq = eqIdx > 0 && char.IsWhiteSpace(existing[eqIdx - 1]);
                var hasSpaceAfterEq = eqIdx + 1 < existing.Length && char.IsWhiteSpace(existing[eqIdx + 1]);
                var sep = (hasSpaceBeforeEq || hasSpaceAfterEq) ? " = " : "=";
                var keyPart = left.TrimEnd();
                lines[matchedIndex] = $"{keyPart}{sep}{edit.NewValue ?? string.Empty}";
            }
            else if (sectionHeaderIndex >= 0)
            {
                var insertAt = Math.Min(lastSectionLineIndex + 1, lines.Count);
                lines.Insert(insertAt, $"{edit.Key}={edit.NewValue ?? string.Empty}");
            }
            else if (string.IsNullOrEmpty(edit.Section))
            {
                lines.Insert(0, $"{edit.Key}={edit.NewValue ?? string.Empty}");
            }
            else
            {
                if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                {
                    lines.Add(string.Empty);
                }
                lines.Add($"[{edit.Section}]");
                lines.Add($"{edit.Key}={edit.NewValue ?? string.Empty}");
            }
        }

        return string.Join(newline, lines);
    }

    private static List<string> SplitLines(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        return normalized.Split('\n').ToList();
    }

    private static string DetectNewline(string? content) =>
        content is not null && content.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    private sealed class SectionKeyComparer : IEqualityComparer<(string Section, string Key)>
    {
        public static readonly SectionKeyComparer Instance = new();

        public bool Equals((string Section, string Key) x, (string Section, string Key) y) =>
            StringComparer.OrdinalIgnoreCase.Equals(x.Section, y.Section) &&
            StringComparer.OrdinalIgnoreCase.Equals(x.Key, y.Key);

        public int GetHashCode((string Section, string Key) obj) =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Section),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Key));
    }
}
