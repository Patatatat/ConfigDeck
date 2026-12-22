using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Parsing;

public sealed class JsonConfigParser : IConfigParser
{
    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly JsonWriterOptions WriteOptions = new()
    {
        Indented = true
    };

    public ConfigFormat Format => ConfigFormat.Json;
    public IReadOnlyList<string> Extensions { get; } = [".json", ".jsonc"];

    public bool CanParse(string content, string? fileName = null)
    {
        var trimmed = (content ?? string.Empty).TrimStart();
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName);
            if (Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        if (trimmed.StartsWith('{') || trimmed.StartsWith('['))
        {
            return Validate(content ?? string.Empty).IsValid;
        }

        return false;
    }

    public ParsedConfig Parse(string content)
    {
        var result = new ParsedConfig
        {
            Format = ConfigFormat.Json,
            RawContent = content ?? string.Empty,
            IsStructured = true
        };

        if (string.IsNullOrWhiteSpace(content))
        {
            return result;
        }

        try
        {
            using var doc = JsonDocument.Parse(content, ReadOptions);
            FlattenElement(doc.RootElement, string.Empty, string.Empty, result.Entries);
        }
        catch (JsonException ex)
        {
            result.IsStructured = false;
            result.Issues.Add(new ValidationIssue
            {
                Severity = ValidationSeverity.Error,
                Message = ex.Message,
                LineNumber = ex.LineNumber.HasValue ? (int)ex.LineNumber.Value + 1 : null
            });
        }

        return result;
    }

    public ValidationResult Validate(string content)
    {
        var validation = new ValidationResult();
        if (string.IsNullOrWhiteSpace(content))
        {
            validation.AddWarning("JSON content is empty.");
            return validation;
        }

        try
        {
            using var _ = JsonDocument.Parse(content, ReadOptions);
        }
        catch (JsonException ex)
        {
            validation.AddError(
                $"Invalid JSON: {ex.Message}",
                lineNumber: ex.LineNumber.HasValue ? (int)ex.LineNumber.Value + 1 : null);
        }

        return validation;
    }

    public string ApplyEdits(string originalContent, IReadOnlyList<ConfigEditOperation> edits)
    {
        if (edits.Count == 0)
        {
            return originalContent;
        }

        JsonNode root;
        if (string.IsNullOrWhiteSpace(originalContent))
        {
            root = new JsonObject();
        }
        else
        {
            root = JsonNode.Parse(originalContent, new JsonNodeOptions { PropertyNameCaseInsensitive = false }, ReadOptions)
                   ?? new JsonObject();
        }

        foreach (var edit in edits)
        {
            var segments = ParseKeySegments(edit.Key);
            if (segments.Count == 0)
            {
                continue;
            }

            if (edit.Kind == ConfigEditKind.Delete)
            {
                DeleteNode(root, segments);
            }
            else
            {
                SetNodeValue(root, segments, ParseTypedJsonValue(edit.NewValue ?? string.Empty));
            }
        }

        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, WriteOptions))
        {
            root.WriteTo(writer);
        }

        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void FlattenElement(JsonElement element, string section, string path, List<ConfigEntry> entries)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in element.EnumerateObject())
                {
                    var childSection = string.IsNullOrEmpty(section) ? prop.Name : section;
                    var childPath = string.IsNullOrEmpty(path) ? prop.Name : $"{path}.{prop.Name}";
                    if (prop.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        var hasChildren = prop.Value.ValueKind == JsonValueKind.Object
                            ? prop.Value.EnumerateObject().Any()
                            : prop.Value.GetArrayLength() > 0;
                        if (hasChildren)
                        {
                            FlattenElement(prop.Value, childSection, childPath, entries);
                        }
                        else
                        {
                            entries.Add(new ConfigEntry
                            {
                                Section = childSection,
                                Key = childPath,
                                Value = prop.Value.GetRawText(),
                                ValueType = prop.Value.ValueKind == JsonValueKind.Object ? "object" : "array"
                            });
                        }
                    }
                    else
                    {
                        entries.Add(CreateEntry(childSection, childPath, prop.Value));
                    }
                }
                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    var itemPath = $"{path}[{index}]";
                    if (item.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    {
                        FlattenElement(item, section, itemPath, entries);
                    }
                    else
                    {
                        entries.Add(CreateEntry(section, itemPath, item));
                    }
                    index++;
                }
                break;

            default:
                entries.Add(CreateEntry(section, string.IsNullOrEmpty(path) ? "$root" : path, element));
                break;
        }
    }

    private static ConfigEntry CreateEntry(string section, string path, JsonElement value)
    {
        var (text, valueType) = value.ValueKind switch
        {
            JsonValueKind.String => (value.GetString() ?? string.Empty, "string"),
            JsonValueKind.Number => (value.GetRawText(), "number"),
            JsonValueKind.True => ("true", "boolean"),
            JsonValueKind.False => ("false", "boolean"),
            JsonValueKind.Null => ("null", "null"),
            _ => (value.GetRawText(), "json")
        };

        return new ConfigEntry
        {
            Section = section,
            Key = path,
            Value = text,
            ValueType = valueType
        };
    }

    private sealed record PathSegment(string? PropertyName, int? ArrayIndex);

    private static List<PathSegment> ParseKeySegments(string key)
    {
        var segments = new List<PathSegment>();
        var i = 0;
        while (i < key.Length)
        {
            if (key[i] == '.')
            {
                i++;
                continue;
            }

            if (key[i] == '[')
            {
                var close = key.IndexOf(']', i + 1);
                if (close < 0)
                {
                    break;
                }
                if (int.TryParse(key.AsSpan(i + 1, close - i - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
                {
                    segments.Add(new PathSegment(null, idx));
                }
                i = close + 1;
            }
            else
            {
                var start = i;
                while (i < key.Length && key[i] != '.' && key[i] != '[')
                {
                    i++;
                }
                segments.Add(new PathSegment(key[start..i], null));
            }
        }
        return segments;
    }

    private static void SetNodeValue(JsonNode root, List<PathSegment> segments, JsonNode? value)
    {
        var current = root;
        for (var i = 0; i < segments.Count - 1; i++)
        {
            var seg = segments[i];
            var nextSeg = segments[i + 1];

            if (seg.PropertyName is not null && current is JsonObject obj)
            {
                if (obj[seg.PropertyName] is null)
                {
                    obj[seg.PropertyName] = nextSeg.ArrayIndex.HasValue ? new JsonArray() : new JsonObject();
                }
                current = obj[seg.PropertyName]!;
            }
            else if (seg.ArrayIndex.HasValue && current is JsonArray arr && seg.ArrayIndex.Value >= 0)
            {
                while (arr.Count <= seg.ArrayIndex.Value)
                {
                    arr.Add(null);
                }
                if (arr[seg.ArrayIndex.Value] is null)
                {
                    arr[seg.ArrayIndex.Value] = nextSeg.ArrayIndex.HasValue ? new JsonArray() : new JsonObject();
                }
                current = arr[seg.ArrayIndex.Value]!;
            }
        }

        var last = segments[^1];
        if (last.PropertyName is not null && current is JsonObject finalObj)
        {
            finalObj[last.PropertyName] = value;
        }
        else if (last.ArrayIndex.HasValue && current is JsonArray finalArr && last.ArrayIndex.Value >= 0)
        {
            while (finalArr.Count <= last.ArrayIndex.Value)
            {
                finalArr.Add(null);
            }
            finalArr[last.ArrayIndex.Value] = value;
        }
    }

    private static void DeleteNode(JsonNode root, List<PathSegment> segments)
    {
        var current = root;
        for (var i = 0; i < segments.Count - 1; i++)
        {
            var seg = segments[i];
            if (seg.PropertyName is not null && current is JsonObject obj)
            {
                if (obj[seg.PropertyName] is null) return;
                current = obj[seg.PropertyName]!;
            }
            else if (seg.ArrayIndex.HasValue && current is JsonArray arr)
            {
                if (seg.ArrayIndex.Value < 0 || seg.ArrayIndex.Value >= arr.Count || arr[seg.ArrayIndex.Value] is null) return;
                current = arr[seg.ArrayIndex.Value]!;
            }
        }

        var last = segments[^1];
        if (last.PropertyName is not null && current is JsonObject finalObj)
        {
            finalObj.Remove(last.PropertyName);
        }
        else if (last.ArrayIndex.HasValue && current is JsonArray finalArr && last.ArrayIndex.Value >= 0 && last.ArrayIndex.Value < finalArr.Count)
        {
            finalArr.RemoveAt(last.ArrayIndex.Value);
        }
    }

    private static JsonNode? ParseTypedJsonValue(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Equals("null", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (bool.TryParse(trimmed, out var boolVal))
        {
            return JsonValue.Create(boolVal);
        }

        if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var longVal))
        {
            return JsonValue.Create(longVal);
        }

        if (double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var doubleVal) &&
            !double.IsNaN(doubleVal) && !double.IsInfinity(doubleVal))
        {
            return JsonValue.Create(doubleVal);
        }

        if ((trimmed.StartsWith('{') && trimmed.EndsWith('}')) || (trimmed.StartsWith('[') && trimmed.EndsWith(']')))
        {
            try
            {
                return JsonNode.Parse(trimmed);
            }
            catch
            {
                // Fall back to string if not valid JSON literal.
            }
        }

        return JsonValue.Create(raw);
    }
}
