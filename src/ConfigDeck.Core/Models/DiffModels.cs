namespace ConfigDeck.Core.Models;

public enum DiffKind
{
    Identical = 0,
    Changed = 1,
    Added = 2,
    Removed = 3
}

public sealed class DiffEntry
{
    public string Section { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public int OccurrenceIndex { get; set; }
    public string? LeftValue { get; set; }
    public string? RightValue { get; set; }
    public DiffKind Kind { get; set; }

    public string DisplayKey =>
        string.IsNullOrEmpty(Section) ? Key : $"{Section} > {Key}";
}

public sealed class LineDiffEntry
{
    public int? LeftLineNumber { get; set; }
    public int? RightLineNumber { get; set; }
    public string? LeftText { get; set; }
    public string? RightText { get; set; }
    public DiffKind Kind { get; set; }
}

public sealed class DiffResult
{
    public ConfigFormat Format { get; set; }
    public bool IsStructured { get; set; }
    public List<DiffEntry> Entries { get; set; } = [];
    public List<LineDiffEntry> LineEntries { get; set; } = [];
    public int IdenticalCount { get; set; }
    public int ChangedCount { get; set; }
    public int AddedCount { get; set; }
    public int RemovedCount { get; set; }
}
