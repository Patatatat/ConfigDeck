using System.Text.RegularExpressions;
using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Parsing;

/// <summary>
/// Parses common plain-text PC game configuration files (.cfg, .conf, .txt) supporting:
///   key=value
///   key: value
///   set key "value"
///   cvar "value"
/// Falls back cleanly to unstructured Raw mode if >50% of meaningful lines are ambiguous.
/// </summary>
public sealed partial class PlainTextConfigParser : IConfigParser
{
    public ConfigFormat Format => ConfigFormat.PlainText;
    public IReadOnlyList<string> Extensions { get; } = [".cfg", ".conf", ".txt", ".properties"];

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

        return Parse(content ?? string.Empty).IsStructured;
    }

    public ParsedConfig Parse(string content)
    {
        var parsed = new ParsedConfig
        {
            Format = ConfigFormat.PlainText,
            RawContent = content ?? string.Empty,
            IsStructured = true
        };

        if (string.IsNullOrEmpty(content))
        {
            return parsed;
        }

        if (content.Contains('\0'))
        {
            parsed.IsStructured = false;
            parsed.Issues.Add(new ValidationIssue
            {
                Severity = ValidationSeverity.Error,
                Message = "File appears to contain binary data (NUL byte detected). Manage as Raw or exclude from text editing."
            });
            return parsed;
        }

        var lines = SplitLines(content);
        var meaningfulLines = 0;
        var unrecognizedLines = 0;

        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (string.IsNullOrEmpty(trimmed) || IsComment(trimmed))
            {
                continue;
            }

            meaningfulLines++;
            if (TryMatchLine(trimmed, out var key, out var value, out var style))
            {
                parsed.Entries.Add(new ConfigEntry
                {
                    Section = string.Empty,
                    Key = key,
                    Value = value,
                    ValueType = style,
                    LineNumber = i + 1
                });
            }
            else
            {
                unrecognizedLines++;
            }
        }

        if (meaningfulLines > 0 && (double)unrecognizedLines / meaningfulLines > 0.5)
        {
            parsed.IsStructured = false;
            parsed.Entries.Clear();
            parsed.Issues.Add(new ValidationIssue
            {
                Severity = ValidationSeverity.Warning,
                Message = "Most lines do not match a recognizable key-value format. Raw editing mode is recommended to preserve file integrity."
            });
        }

        return parsed;
    }

    public ValidationResult Validate(string content)
    {
        var validation = new ValidationResult();
        var parsed = Parse(content);
        validation.Issues.AddRange(parsed.Issues);
        return validation;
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
            var matchedIndex = -1;
            var matchedStyle = "equals";

            for (var i = 0; i < lines.Count; i++)
            {
                var trimmed = lines[i].Trim();
                if (string.IsNullOrEmpty(trimmed) || IsComment(trimmed))
                {
                    continue;
                }

                if (TryMatchLine(trimmed, out var key, out _, out var style) &&
                    string.Equals(key, edit.Key, StringComparison.OrdinalIgnoreCase))
                {
                    matchedIndex = i;
                    matchedStyle = style;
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

            var newVal = edit.NewValue ?? string.Empty;
            var formatted = matchedStyle switch
            {
                "colon" => $"{edit.Key}: {newVal}",
                "set" => $"set {edit.Key} \"{newVal}\"",
                "cvar" => $"{edit.Key} \"{newVal}\"",
                _ => $"{edit.Key}={newVal}"
            };

            if (matchedIndex >= 0)
            {
                lines[matchedIndex] = formatted;
            }
            else
            {
                lines.Add(formatted);
            }
        }

        return string.Join(newline, lines);
    }

    private static bool IsComment(string trimmed) =>
        trimmed.StartsWith('#') || trimmed.StartsWith(';') || trimmed.StartsWith("//", StringComparison.Ordinal);

    private static bool TryMatchLine(string trimmed, out string key, out string value, out string style)
    {
        key = string.Empty;
        value = string.Empty;
        style = "equals";

        var setMatch = SetCommandRegex().Match(trimmed);
        if (setMatch.Success)
        {
            key = setMatch.Groups[1].Value;
            value = setMatch.Groups[2].Value;
            style = "set";
            return true;
        }

        var cvarMatch = CvarRegex().Match(trimmed);
        if (cvarMatch.Success)
        {
            key = cvarMatch.Groups[1].Value;
            value = cvarMatch.Groups[2].Value;
            style = "cvar";
            return true;
        }

        var eqIdx = trimmed.IndexOf('=');
        if (eqIdx > 0)
        {
            var candidateKey = trimmed[..eqIdx].Trim();
            if (IsValidKeyToken(candidateKey))
            {
                key = candidateKey;
                value = trimmed[(eqIdx + 1)..].Trim();
                style = "equals";
                return true;
            }
        }

        var colonIdx = trimmed.IndexOf(':');
        if (colonIdx > 0)
        {
            var candidateKey = trimmed[..colonIdx].Trim();
            if (IsValidKeyToken(candidateKey))
            {
                key = candidateKey;
                value = trimmed[(colonIdx + 1)..].Trim();
                style = "colon";
                return true;
            }
        }

        return false;
    }

    private static bool IsValidKeyToken(string token) =>
        !string.IsNullOrWhiteSpace(token) && !token.Any(char.IsWhiteSpace);

    private static List<string> SplitLines(string content)
    {
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }
        return content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
    }

    [GeneratedRegex(@"^set\s+([A-Za-z0-9_.\-+]+)\s+""([^""]*)""\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex SetCommandRegex();

    [GeneratedRegex(@"^([A-Za-z0-9_.\-+]+)\s+""([^""]*)""\s*$")]
    private static partial Regex CvarRegex();
}
