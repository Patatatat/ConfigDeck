namespace ConfigDeck.Core.Models;

public sealed class ConfigEntry
{
    public string Section { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string? ValueType { get; set; }
    public int LineNumber { get; set; }
    public int OccurrenceIndex { get; set; }
    public string? Comment { get; set; }

    public string CompositeId =>
        OccurrenceIndex > 0
            ? $"{Section}::{Key}#{OccurrenceIndex}"
            : $"{Section}::{Key}";

    public string DisplayKey =>
        string.IsNullOrEmpty(Section) ? Key : $"{Section} > {Key}";
}

public sealed class ParsedConfig
{
    public ConfigFormat Format { get; set; } = ConfigFormat.Raw;
    public bool IsStructured { get; set; }
    public string RawContent { get; set; } = string.Empty;
    public List<ConfigEntry> Entries { get; set; } = [];
    public List<ValidationIssue> Issues { get; set; } = [];
}

public enum ConfigEditKind
{
    Upsert = 0,
    Delete = 1
}

public sealed class ConfigEditOperation
{
    public ConfigEditKind Kind { get; set; } = ConfigEditKind.Upsert;
    public string Section { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string? NewValue { get; set; }
    public int OccurrenceIndex { get; set; }
}
