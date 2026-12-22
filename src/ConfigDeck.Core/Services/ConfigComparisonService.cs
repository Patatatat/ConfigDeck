using ConfigDeck.Core.Models;
using ConfigDeck.Core.Parsing;

namespace ConfigDeck.Core.Services;

public interface IConfigComparisonService
{
    DiffResult Compare(string leftContent, string rightContent, ConfigFormat format, string? fileName = null);
}

public sealed class ConfigComparisonService : IConfigComparisonService
{
    private readonly IConfigParserRegistry _parserRegistry;

    public ConfigComparisonService(IConfigParserRegistry parserRegistry)
    {
        _parserRegistry = parserRegistry;
    }

    public DiffResult Compare(string leftContent, string rightContent, ConfigFormat format, string? fileName = null)
    {
        leftContent ??= string.Empty;
        rightContent ??= string.Empty;

        var sample = !string.IsNullOrWhiteSpace(leftContent) ? leftContent : rightContent;
        var parser = _parserRegistry.ResolveParser(format, sample, fileName);

        var leftParsed = parser.Parse(leftContent);
        var rightParsed = parser.Parse(rightContent);

        var result = new DiffResult
        {
            Format = parser.Format,
            IsStructured = leftParsed.IsStructured && rightParsed.IsStructured
        };

        if (result.IsStructured)
        {
            CompareStructured(leftParsed, rightParsed, result);
        }
        else
        {
            CompareLines(leftContent, rightContent, result);
        }

        return result;
    }

    private static void CompareStructured(ParsedConfig left, ParsedConfig right, DiffResult result)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var keyComparer = new EntryKeyComparer(comparer);

        var leftMap = new Dictionary<(string Section, string Key, int Occ), ConfigEntry>(keyComparer);
        foreach (var entry in left.Entries)
        {
            leftMap[(entry.Section, entry.Key, entry.OccurrenceIndex)] = entry;
        }

        var rightMap = new Dictionary<(string Section, string Key, int Occ), ConfigEntry>(keyComparer);
        foreach (var entry in right.Entries)
        {
            rightMap[(entry.Section, entry.Key, entry.OccurrenceIndex)] = entry;
        }

        var allKeys = leftMap.Keys
            .Union(rightMap.Keys, keyComparer)
            .OrderBy(k => k.Section, StringComparer.OrdinalIgnoreCase)
            .ThenBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .ThenBy(k => k.Occ)
            .ToList();

        foreach (var key in allKeys)
        {
            var hasLeft = leftMap.TryGetValue(key, out var lEntry);
            var hasRight = rightMap.TryGetValue(key, out var rEntry);

            DiffKind kind;
            if (hasLeft && !hasRight)
            {
                kind = DiffKind.Removed;
                result.RemovedCount++;
            }
            else if (!hasLeft && hasRight)
            {
                kind = DiffKind.Added;
                result.AddedCount++;
            }
            else if (!string.Equals(lEntry!.Value, rEntry!.Value, StringComparison.Ordinal))
            {
                kind = DiffKind.Changed;
                result.ChangedCount++;
            }
            else
            {
                kind = DiffKind.Identical;
                result.IdenticalCount++;
            }

            result.Entries.Add(new DiffEntry
            {
                Section = lEntry?.Section ?? rEntry?.Section ?? string.Empty,
                Key = lEntry?.Key ?? rEntry?.Key ?? string.Empty,
                OccurrenceIndex = key.Occ,
                LeftValue = lEntry?.Value,
                RightValue = rEntry?.Value,
                Kind = kind
            });
        }
    }

    private static void CompareLines(string leftContent, string rightContent, DiffResult result)
    {
        var leftLines = leftContent.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var rightLines = rightContent.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        // Guard against extreme memory usage on huge raw files.
        if (leftLines.Length * (long)rightLines.Length > 2_500_000)
        {
            CompareLinesSimple(leftLines, rightLines, result);
            return;
        }

        var m = leftLines.Length;
        var n = rightLines.Length;
        var dp = new int[m + 1, n + 1];

        for (var i = m - 1; i >= 0; i--)
        {
            for (var j = n - 1; j >= 0; j--)
            {
                if (string.Equals(leftLines[i], rightLines[j], StringComparison.Ordinal))
                {
                    dp[i, j] = dp[i + 1, j + 1] + 1;
                }
                else
                {
                    dp[i, j] = Math.Max(dp[i + 1, j], dp[i, j + 1]);
                }
            }
        }

        int li = 0, rj = 0;
        while (li < m && rj < n)
        {
            if (string.Equals(leftLines[li], rightLines[rj], StringComparison.Ordinal))
            {
                result.LineEntries.Add(new LineDiffEntry
                {
                    LeftLineNumber = li + 1,
                    RightLineNumber = rj + 1,
                    LeftText = leftLines[li],
                    RightText = rightLines[rj],
                    Kind = DiffKind.Identical
                });
                result.IdenticalCount++;
                li++;
                rj++;
            }
            else if (dp[li + 1, rj] >= dp[li, rj + 1])
            {
                result.LineEntries.Add(new LineDiffEntry
                {
                    LeftLineNumber = li + 1,
                    RightLineNumber = null,
                    LeftText = leftLines[li],
                    RightText = null,
                    Kind = DiffKind.Removed
                });
                result.RemovedCount++;
                li++;
            }
            else
            {
                result.LineEntries.Add(new LineDiffEntry
                {
                    LeftLineNumber = null,
                    RightLineNumber = rj + 1,
                    LeftText = null,
                    RightText = rightLines[rj],
                    Kind = DiffKind.Added
                });
                result.AddedCount++;
                rj++;
            }
        }

        while (li < m)
        {
            result.LineEntries.Add(new LineDiffEntry
            {
                LeftLineNumber = li + 1,
                LeftText = leftLines[li],
                Kind = DiffKind.Removed
            });
            result.RemovedCount++;
            li++;
        }

        while (rj < n)
        {
            result.LineEntries.Add(new LineDiffEntry
            {
                RightLineNumber = rj + 1,
                RightText = rightLines[rj],
                Kind = DiffKind.Added
            });
            result.AddedCount++;
            rj++;
        }
    }

    private static void CompareLinesSimple(string[] leftLines, string[] rightLines, DiffResult result)
    {
        var max = Math.Max(leftLines.Length, rightLines.Length);
        for (var i = 0; i < max; i++)
        {
            var hasL = i < leftLines.Length;
            var hasR = i < rightLines.Length;
            if (hasL && hasR && string.Equals(leftLines[i], rightLines[i], StringComparison.Ordinal))
            {
                result.LineEntries.Add(new LineDiffEntry
                {
                    LeftLineNumber = i + 1,
                    RightLineNumber = i + 1,
                    LeftText = leftLines[i],
                    RightText = rightLines[i],
                    Kind = DiffKind.Identical
                });
                result.IdenticalCount++;
            }
            else if (hasL && hasR)
            {
                result.LineEntries.Add(new LineDiffEntry
                {
                    LeftLineNumber = i + 1,
                    RightLineNumber = i + 1,
                    LeftText = leftLines[i],
                    RightText = rightLines[i],
                    Kind = DiffKind.Changed
                });
                result.ChangedCount++;
            }
            else if (hasL)
            {
                result.LineEntries.Add(new LineDiffEntry
                {
                    LeftLineNumber = i + 1,
                    LeftText = leftLines[i],
                    Kind = DiffKind.Removed
                });
                result.RemovedCount++;
            }
            else
            {
                result.LineEntries.Add(new LineDiffEntry
                {
                    RightLineNumber = i + 1,
                    RightText = rightLines[i],
                    Kind = DiffKind.Added
                });
                result.AddedCount++;
            }
        }
    }

    private sealed class EntryKeyComparer : IEqualityComparer<(string Section, string Key, int Occ)>
    {
        private readonly StringComparer _comparer;

        public EntryKeyComparer(StringComparer comparer)
        {
            _comparer = comparer;
        }

        public bool Equals((string Section, string Key, int Occ) x, (string Section, string Key, int Occ) y) =>
            _comparer.Equals(x.Section, y.Section) &&
            _comparer.Equals(x.Key, y.Key) &&
            x.Occ == y.Occ;

        public int GetHashCode((string Section, string Key, int Occ) obj) =>
            HashCode.Combine(
                _comparer.GetHashCode(obj.Section),
                _comparer.GetHashCode(obj.Key),
                obj.Occ);
    }
}
