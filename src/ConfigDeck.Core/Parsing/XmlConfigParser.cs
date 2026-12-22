using System.Text;
using System.Xml;
using System.Xml.Linq;
using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Parsing;

public sealed class XmlConfigParser : IConfigParser
{
    public ConfigFormat Format => ConfigFormat.Xml;
    public IReadOnlyList<string> Extensions { get; } = [".xml"];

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

        var trimmed = (content ?? string.Empty).TrimStart();
        return trimmed.StartsWith('<') && Validate(content ?? string.Empty).IsValid;
    }

    public ParsedConfig Parse(string content)
    {
        var parsed = new ParsedConfig
        {
            Format = ConfigFormat.Xml,
            RawContent = content ?? string.Empty,
            IsStructured = true
        };

        if (string.IsNullOrWhiteSpace(content))
        {
            return parsed;
        }

        try
        {
            var doc = XDocument.Parse(content, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace);
            if (doc.Root is not null)
            {
                WalkElement(doc.Root, doc.Root.Name.LocalName, doc.Root.Name.LocalName, parsed.Entries);
            }
        }
        catch (XmlException ex)
        {
            parsed.IsStructured = false;
            parsed.Issues.Add(new ValidationIssue
            {
                Severity = ValidationSeverity.Error,
                Message = ex.Message,
                LineNumber = ex.LineNumber > 0 ? ex.LineNumber : null
            });
        }

        return parsed;
    }

    public ValidationResult Validate(string content)
    {
        var validation = new ValidationResult();
        if (string.IsNullOrWhiteSpace(content))
        {
            validation.AddWarning("XML content is empty.");
            return validation;
        }

        try
        {
            _ = XDocument.Parse(content, LoadOptions.SetLineInfo);
        }
        catch (XmlException ex)
        {
            validation.AddError(
                $"Invalid XML: {ex.Message}",
                lineNumber: ex.LineNumber > 0 ? ex.LineNumber : null);
        }

        return validation;
    }

    public string ApplyEdits(string originalContent, IReadOnlyList<ConfigEditOperation> edits)
    {
        if (edits.Count == 0)
        {
            return originalContent;
        }

        var doc = string.IsNullOrWhiteSpace(originalContent)
            ? new XDocument(new XElement("Configuration"))
            : XDocument.Parse(originalContent, LoadOptions.PreserveWhitespace);

        if (doc.Root is null)
        {
            doc.Add(new XElement("Configuration"));
        }

        foreach (var edit in edits)
        {
            var parts = edit.Key.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
            {
                continue;
            }

            var isAttr = parts[^1].StartsWith('@');
            var attrName = isAttr ? parts[^1][1..] : null;
            var elemParts = isAttr ? parts[..^1] : parts;

            var startIdx = elemParts.Length > 0 && elemParts[0] == doc.Root!.Name.LocalName ? 1 : 0;
            var current = doc.Root!;

            if (edit.Kind == ConfigEditKind.Delete)
            {
                var found = true;
                for (var i = startIdx; i < elemParts.Length; i++)
                {
                    var (name, idx) = ParseIndexedSegment(elemParts[i]);
                    var child = current.Elements().Where(e => e.Name.LocalName == name).ElementAtOrDefault(idx);
                    if (child is null)
                    {
                        found = false;
                        break;
                    }
                    current = child;
                }

                if (!found) continue;

                if (isAttr && attrName is not null)
                {
                    current.Attribute(attrName)?.Remove();
                }
                else if (current != doc.Root)
                {
                    current.Remove();
                }
                continue;
            }

            for (var i = startIdx; i < elemParts.Length; i++)
            {
                var (name, idx) = ParseIndexedSegment(elemParts[i]);
                var matches = current.Elements().Where(e => e.Name.LocalName == name).ToList();
                while (matches.Count <= idx)
                {
                    var created = new XElement(name);
                    current.Add(created);
                    matches.Add(created);
                }
                current = matches[idx];
            }

            if (isAttr && attrName is not null)
            {
                current.SetAttributeValue(attrName, edit.NewValue ?? string.Empty);
            }
            else
            {
                current.Value = edit.NewValue ?? string.Empty;
            }
        }

        var settings = new XmlWriterSettings
        {
            Indent = true,
            OmitXmlDeclaration = doc.Declaration is null,
            Encoding = new UTF8Encoding(false)
        };

        using var ms = new MemoryStream();
        using (var writer = XmlWriter.Create(ms, settings))
        {
            doc.Save(writer);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static void WalkElement(XElement element, string section, string path, List<ConfigEntry> entries)
    {
        var lineInfo = (IXmlLineInfo)element;
        var lineNum = lineInfo.HasLineInfo() ? lineInfo.LineNumber : 0;

        foreach (var attr in element.Attributes())
        {
            if (attr.IsNamespaceDeclaration) continue;
            var attrInfo = (IXmlLineInfo)attr;
            entries.Add(new ConfigEntry
            {
                Section = section,
                Key = $"{path}/@{attr.Name.LocalName}",
                Value = attr.Value,
                ValueType = "attribute",
                LineNumber = attrInfo.HasLineInfo() ? attrInfo.LineNumber : lineNum
            });
        }

        var childElements = element.Elements().ToList();
        if (childElements.Count == 0)
        {
            entries.Add(new ConfigEntry
            {
                Section = section,
                Key = path,
                Value = element.Value,
                ValueType = "element",
                LineNumber = lineNum
            });
            return;
        }

        var nameCounts = childElements
            .GroupBy(e => e.Name.LocalName)
            .ToDictionary(g => g.Key, g => g.Count());
        var nameIndices = new Dictionary<string, int>();

        foreach (var child in childElements)
        {
            var localName = child.Name.LocalName;
            var idx = nameIndices.GetValueOrDefault(localName, 0);
            nameIndices[localName] = idx + 1;

            var segment = nameCounts[localName] > 1 ? $"{localName}[{idx}]" : localName;
            var childSection = path == section && childElements.Count > 0 ? localName : section;
            WalkElement(child, childSection, $"{path}/{segment}", entries);
        }
    }

    private static (string Name, int Index) ParseIndexedSegment(string segment)
    {
        var open = segment.IndexOf('[');
        if (open < 0 || !segment.EndsWith(']'))
        {
            return (segment, 0);
        }

        var name = segment[..open];
        var idxText = segment[(open + 1)..^1];
        return int.TryParse(idxText, out var idx) && idx >= 0 ? (name, idx) : (name, 0);
    }
}
