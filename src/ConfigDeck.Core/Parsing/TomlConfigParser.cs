using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Parsing;

/// <summary>
/// Clean, comment-preserving TOML parser supporting tables, nested tables,
/// array tables, quoted/bare keys, multiline strings, inline arrays/tables,
/// and duplicate-key / syntax validation with line numbers.
/// </summary>
public sealed class TomlConfigParser : IConfigParser
{
    public ConfigFormat Format => ConfigFormat.Toml;
    public IReadOnlyList<string> Extensions { get; } = [".toml"];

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
        var hasTomlArrayTable = false;
        var hasQuotedValue = false;
        var hasSection = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
            if (line.StartsWith("[[") && line.EndsWith("]]")) hasTomlArrayTable = true;
            else if (line.StartsWith('[') && line.EndsWith(']')) hasSection = true;
            else if (line.Contains('=') && (line.Contains('"') || line.Contains('\''))) hasQuotedValue = true;
        }

        return hasTomlArrayTable || (hasSection && hasQuotedValue && Validate(content ?? string.Empty).IsValid);
    }

    public ParsedConfig Parse(string content)
    {
        var parsed = new ParsedConfig
        {
            Format = ConfigFormat.Toml,
            RawContent = content ?? string.Empty,
            IsStructured = true
        };

        var lines = SplitLines(content ?? string.Empty);
        var currentTable = string.Empty;
        var tableArrayCounters = new Dictionary<string, int>(StringComparer.Ordinal);
        var definedKeys = new HashSet<(string Table, string Key)>();

        var inMultilineBasic = false;
        var inMultilineLiteral = false;
        var multiKey = string.Empty;
        var multiStartLine = 0;
        var multiBuffer = new List<string>();

        for (var i = 0; i < lines.Count; i++)
        {
            var lineNum = i + 1;
            var rawLine = lines[i];

            if (inMultilineBasic || inMultilineLiteral)
            {
                var terminator = inMultilineBasic ? "\"\"\"" : "'''";
                var endIdx = rawLine.IndexOf(terminator, StringComparison.Ordinal);
                if (endIdx >= 0)
                {
                    multiBuffer.Add(rawLine[..endIdx]);
                    parsed.Entries.Add(new ConfigEntry
                    {
                        Section = currentTable,
                        Key = multiKey,
                        Value = string.Join("\n", multiBuffer),
                        ValueType = "string",
                        LineNumber = multiStartLine
                    });
                    inMultilineBasic = false;
                    inMultilineLiteral = false;
                    multiBuffer.Clear();
                }
                else
                {
                    multiBuffer.Add(rawLine);
                }
                continue;
            }

            var lineWithoutComment = StripInlineComment(rawLine).Trim();
            if (string.IsNullOrEmpty(lineWithoutComment))
            {
                continue;
            }

            if (lineWithoutComment.StartsWith("[[", StringComparison.Ordinal))
            {
                if (!lineWithoutComment.EndsWith("]]", StringComparison.Ordinal))
                {
                    parsed.Issues.Add(new ValidationIssue
                    {
                        Severity = ValidationSeverity.Error,
                        Message = "Unclosed TOML array-of-tables header.",
                        LineNumber = lineNum
                    });
                    continue;
                }

                var baseName = lineWithoutComment[2..^2].Trim();
                if (string.IsNullOrWhiteSpace(baseName))
                {
                    parsed.Issues.Add(new ValidationIssue
                    {
                        Severity = ValidationSeverity.Error,
                        Message = "Empty TOML array-of-tables name.",
                        LineNumber = lineNum
                    });
                    continue;
                }

                var nextIdx = tableArrayCounters.GetValueOrDefault(baseName, 0);
                tableArrayCounters[baseName] = nextIdx + 1;
                currentTable = $"{baseName}[{nextIdx}]";
                continue;
            }

            if (lineWithoutComment.StartsWith('['))
            {
                if (!lineWithoutComment.EndsWith(']'))
                {
                    parsed.Issues.Add(new ValidationIssue
                    {
                        Severity = ValidationSeverity.Error,
                        Message = "Unclosed TOML table header.",
                        LineNumber = lineNum
                    });
                    continue;
                }

                var tableName = lineWithoutComment[1..^1].Trim();
                if (string.IsNullOrWhiteSpace(tableName))
                {
                    parsed.Issues.Add(new ValidationIssue
                    {
                        Severity = ValidationSeverity.Error,
                        Message = "Empty TOML table name.",
                        LineNumber = lineNum
                    });
                    continue;
                }

                currentTable = tableName;
                continue;
            }

            var eqIdx = FindAssignmentEquals(lineWithoutComment);
            if (eqIdx < 0)
            {
                parsed.Issues.Add(new ValidationIssue
                {
                    Severity = ValidationSeverity.Error,
                    Message = "Expected 'key = value' assignment in TOML.",
                    LineNumber = lineNum
                });
                continue;
            }

            var key = UnquoteKey(lineWithoutComment[..eqIdx].Trim());
            var rawValue = lineWithoutComment[(eqIdx + 1)..].Trim();

            if (string.IsNullOrWhiteSpace(key))
            {
                parsed.Issues.Add(new ValidationIssue
                {
                    Severity = ValidationSeverity.Error,
                    Message = "Empty TOML key.",
                    LineNumber = lineNum
                });
                continue;
            }

            if (!definedKeys.Add((currentTable, key)))
            {
                parsed.Issues.Add(new ValidationIssue
                {
                    Severity = ValidationSeverity.Error,
                    Message = $"Duplicate key '{key}' in table '{(string.IsNullOrEmpty(currentTable) ? "<root>" : currentTable)}'.",
                    LineNumber = lineNum,
                    Key = key
                });
                continue;
            }

            if (rawValue.StartsWith("\"\"\"", StringComparison.Ordinal))
            {
                var afterOpen = rawValue[3..];
                var close = afterOpen.IndexOf("\"\"\"", StringComparison.Ordinal);
                if (close >= 0)
                {
                    parsed.Entries.Add(new ConfigEntry
                    {
                        Section = currentTable,
                        Key = key,
                        Value = afterOpen[..close],
                        ValueType = "string",
                        LineNumber = lineNum
                    });
                }
                else
                {
                    inMultilineBasic = true;
                    multiKey = key;
                    multiStartLine = lineNum;
                    multiBuffer.Clear();
                    if (!string.IsNullOrEmpty(afterOpen)) multiBuffer.Add(afterOpen);
                }
                continue;
            }

            if (rawValue.StartsWith("'''", StringComparison.Ordinal))
            {
                var afterOpen = rawValue[3..];
                var close = afterOpen.IndexOf("'''", StringComparison.Ordinal);
                if (close >= 0)
                {
                    parsed.Entries.Add(new ConfigEntry
                    {
                        Section = currentTable,
                        Key = key,
                        Value = afterOpen[..close],
                        ValueType = "string",
                        LineNumber = lineNum
                    });
                }
                else
                {
                    inMultilineLiteral = true;
                    multiKey = key;
                    multiStartLine = lineNum;
                    multiBuffer.Clear();
                    if (!string.IsNullOrEmpty(afterOpen)) multiBuffer.Add(afterOpen);
                }
                continue;
            }

            if (!ValidateTomlValue(rawValue, out var displayValue, out var valueType, out var valError))
            {
                parsed.Issues.Add(new ValidationIssue
                {
                    Severity = ValidationSeverity.Error,
                    Message = valError ?? "Invalid TOML value.",
                    LineNumber = lineNum,
                    Key = key
                });
                continue;
            }

            parsed.Entries.Add(new ConfigEntry
            {
                Section = currentTable,
                Key = key,
                Value = displayValue,
                ValueType = valueType,
                LineNumber = lineNum
            });
        }

        if (inMultilineBasic || inMultilineLiteral)
        {
            parsed.Issues.Add(new ValidationIssue
            {
                Severity = ValidationSeverity.Error,
                Message = "Unclosed multiline string.",
                LineNumber = multiStartLine,
                Key = multiKey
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

        var newline = originalContent is not null && originalContent.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = SplitLines(originalContent ?? string.Empty);

        foreach (var edit in edits)
        {
            var currentTable = string.Empty;
            var tableArrayCounters = new Dictionary<string, int>(StringComparer.Ordinal);
            var matchedIndex = -1;
            var tableHeaderIndex = -1;
            var lastTableLineIndex = -1;

            for (var i = 0; i < lines.Count; i++)
            {
                var stripped = StripInlineComment(lines[i]).Trim();
                if (string.IsNullOrEmpty(stripped))
                {
                    continue;
                }

                if (stripped.StartsWith("[[", StringComparison.Ordinal) && stripped.EndsWith("]]", StringComparison.Ordinal))
                {
                    var baseName = stripped[2..^2].Trim();
                    var nextIdx = tableArrayCounters.GetValueOrDefault(baseName, 0);
                    tableArrayCounters[baseName] = nextIdx + 1;
                    currentTable = $"{baseName}[{nextIdx}]";
                    if (string.Equals(currentTable, edit.Section, StringComparison.Ordinal))
                    {
                        tableHeaderIndex = i;
                        lastTableLineIndex = i;
                    }
                    continue;
                }

                if (stripped.StartsWith('[') && stripped.EndsWith(']'))
                {
                    currentTable = stripped[1..^1].Trim();
                    if (string.Equals(currentTable, edit.Section, StringComparison.Ordinal))
                    {
                        tableHeaderIndex = i;
                        lastTableLineIndex = i;
                    }
                    continue;
                }

                if (string.Equals(currentTable, edit.Section, StringComparison.Ordinal))
                {
                    lastTableLineIndex = i;
                }

                var eqIdx = FindAssignmentEquals(stripped);
                if (eqIdx < 0) continue;

                var key = UnquoteKey(stripped[..eqIdx].Trim());
                if (string.Equals(currentTable, edit.Section, StringComparison.Ordinal) &&
                    string.Equals(key, edit.Key, StringComparison.Ordinal))
                {
                    matchedIndex = i;
                    break;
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

            var formattedValue = FormatTomlValue(edit.NewValue ?? string.Empty);

            if (matchedIndex >= 0)
            {
                var raw = lines[matchedIndex];
                var eq = FindAssignmentEquals(raw);
                var commentSuffix = ExtractTrailingComment(raw);
                var keyPart = eq >= 0 ? raw[..eq].TrimEnd() : edit.Key;
                lines[matchedIndex] = string.IsNullOrEmpty(commentSuffix)
                    ? $"{keyPart} = {formattedValue}"
                    : $"{keyPart} = {formattedValue} {commentSuffix}";
            }
            else if (tableHeaderIndex >= 0)
            {
                var insertAt = Math.Min(lastTableLineIndex + 1, lines.Count);
                lines.Insert(insertAt, $"{FormatKey(edit.Key)} = {formattedValue}");
            }
            else if (string.IsNullOrEmpty(edit.Section))
            {
                lines.Insert(0, $"{FormatKey(edit.Key)} = {formattedValue}");
            }
            else
            {
                if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
                {
                    lines.Add(string.Empty);
                }
                lines.Add($"[{edit.Section}]");
                lines.Add($"{FormatKey(edit.Key)} = {formattedValue}");
            }
        }

        return string.Join(newline, lines);
    }

    private static bool ValidateTomlValue(string rawValue, out string displayValue, out string valueType, out string? error)
    {
        displayValue = rawValue;
        valueType = "string";
        error = null;

        if (string.IsNullOrEmpty(rawValue))
        {
            error = "Missing value after '='.";
            return false;
        }

        if (rawValue.StartsWith('"'))
        {
            if (rawValue.Length < 2 || !rawValue.EndsWith('"') || IsEscapedQuote(rawValue, rawValue.Length - 1))
            {
                error = "Unclosed basic string.";
                return false;
            }
            displayValue = UnescapeBasicString(rawValue[1..^1]);
            valueType = "string";
            return true;
        }

        if (rawValue.StartsWith('\''))
        {
            if (rawValue.Length < 2 || !rawValue.EndsWith('\''))
            {
                error = "Unclosed literal string.";
                return false;
            }
            displayValue = rawValue[1..^1];
            valueType = "string";
            return true;
        }

        if (rawValue is "true" or "false")
        {
            valueType = "boolean";
            return true;
        }

        if (rawValue.StartsWith('['))
        {
            if (!AreDelimitersBalanced(rawValue, '[', ']'))
            {
                error = "Unclosed array bracket.";
                return false;
            }
            valueType = "array";
            return true;
        }

        if (rawValue.StartsWith('{'))
        {
            if (!AreDelimitersBalanced(rawValue, '{', '}'))
            {
                error = "Unclosed inline table brace.";
                return false;
            }
            valueType = "table";
            return true;
        }

        var numericCandidate = rawValue.Replace("_", string.Empty);
        if (long.TryParse(numericCandidate, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            valueType = "integer";
            return true;
        }

        if (double.TryParse(numericCandidate, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            valueType = "float";
            return true;
        }

        // Reject bare unquoted strings with spaces or missing quotes.
        error = $"Invalid TOML value '{rawValue}'. Strings must be quoted.";
        return false;
    }

    private static string FormatTomlValue(string value)
    {
        var trimmed = value.Trim();
        if (trimmed is "true" or "false")
        {
            return trimmed;
        }

        var numericCandidate = trimmed.Replace("_", string.Empty);
        if (long.TryParse(numericCandidate, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            return trimmed;
        }

        if (double.TryParse(numericCandidate, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            return trimmed;
        }

        if ((trimmed.StartsWith('[') && AreDelimitersBalanced(trimmed, '[', ']')) ||
            (trimmed.StartsWith('{') && AreDelimitersBalanced(trimmed, '{', '}')))
        {
            return trimmed;
        }

        var escaped = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"\"{escaped}\"";
    }

    private static string FormatKey(string key)
    {
        if (key.All(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.'))
        {
            return key;
        }
        return $"\"{key.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
    }

    private static string UnquoteKey(string key)
    {
        if (key.Length >= 2 && ((key[0] == '"' && key[^1] == '"') || (key[0] == '\'' && key[^1] == '\'')))
        {
            return key[1..^1];
        }
        return key;
    }

    private static string UnescapeBasicString(string inner) =>
        inner.Replace("\\\"", "\"").Replace("\\\\", "\\").Replace("\\n", "\n").Replace("\\t", "\t");

    private static bool IsEscapedQuote(string text, int index)
    {
        var backslashes = 0;
        for (var i = index - 1; i >= 0 && text[i] == '\\'; i--)
        {
            backslashes++;
        }
        return backslashes % 2 == 1;
    }

    private static bool AreDelimitersBalanced(string text, char open, char close)
    {
        var depth = 0;
        var inDouble = false;
        var inSingle = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inDouble)
            {
                if (c == '"' && !IsEscapedQuote(text, i)) inDouble = false;
                continue;
            }
            if (inSingle)
            {
                if (c == '\'') inSingle = false;
                continue;
            }
            if (c == '"') inDouble = true;
            else if (c == '\'') inSingle = true;
            else if (c == open) depth++;
            else if (c == close) depth--;
            if (depth < 0) return false;
        }
        return depth == 0 && !inDouble && !inSingle;
    }

    private static int FindAssignmentEquals(string line)
    {
        var inDouble = false;
        var inSingle = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inDouble)
            {
                if (c == '"' && !IsEscapedQuote(line, i)) inDouble = false;
                continue;
            }
            if (inSingle)
            {
                if (c == '\'') inSingle = false;
                continue;
            }
            if (c == '"') inDouble = true;
            else if (c == '\'') inSingle = true;
            else if (c == '=') return i;
        }
        return -1;
    }

    private static string StripInlineComment(string line)
    {
        var idx = FindCommentStart(line);
        return idx >= 0 ? line[..idx] : line;
    }

    private static string ExtractTrailingComment(string line)
    {
        var idx = FindCommentStart(line);
        return idx >= 0 ? line[idx..].TrimEnd() : string.Empty;
    }

    private static int FindCommentStart(string line)
    {
        var inDouble = false;
        var inSingle = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inDouble)
            {
                if (c == '"' && !IsEscapedQuote(line, i)) inDouble = false;
                continue;
            }
            if (inSingle)
            {
                if (c == '\'') inSingle = false;
                continue;
            }
            if (c == '"') inDouble = true;
            else if (c == '\'') inSingle = true;
            else if (c == '#') return i;
        }
        return -1;
    }

    private static List<string> SplitLines(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }
        return content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
    }
}
