using ConfigDeck.Core.Models;

namespace ConfigDeck.Core.Parsing;

public interface IConfigParserRegistry
{
    IReadOnlyList<IConfigParser> Parsers { get; }
    IConfigParser GetParser(ConfigFormat format);
    ConfigFormat DetectFormat(string content, string? fileName = null);
    IConfigParser ResolveParser(ConfigFormat configuredFormat, string content, string? fileName = null);
}

public sealed class ConfigParserRegistry : IConfigParserRegistry
{
    private readonly Dictionary<ConfigFormat, IConfigParser> _byFormat;
    private readonly List<IConfigParser> _detectionOrder;

    public IReadOnlyList<IConfigParser> Parsers { get; }

    public ConfigParserRegistry(IEnumerable<IConfigParser>? customParsers = null)
    {
        var defaults = new IConfigParser[]
        {
            new JsonConfigParser(),
            new XmlConfigParser(),
            new TomlConfigParser(),
            new IniConfigParser(),
            new PlainTextConfigParser(),
            new RawConfigParser()
        };

        _detectionOrder = customParsers?.ToList() ?? defaults.ToList();
        if (!_detectionOrder.Any(p => p.Format == ConfigFormat.Raw))
        {
            _detectionOrder.Add(new RawConfigParser());
        }

        Parsers = _detectionOrder.AsReadOnly();
        _byFormat = _detectionOrder.ToDictionary(p => p.Format);
    }

    public IConfigParser GetParser(ConfigFormat format)
    {
        if (format == ConfigFormat.Auto)
        {
            return _byFormat[ConfigFormat.Raw];
        }

        return _byFormat.TryGetValue(format, out var parser)
            ? parser
            : _byFormat[ConfigFormat.Raw];
    }

    public ConfigFormat DetectFormat(string content, string? fileName = null)
    {
        // First try strong extension matching for structured formats.
        if (!string.IsNullOrWhiteSpace(fileName))
        {
            var ext = Path.GetExtension(fileName);
            foreach (var parser in _detectionOrder)
            {
                if (parser.Format is ConfigFormat.Raw or ConfigFormat.PlainText)
                {
                    continue;
                }

                if (parser.Extensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
                {
                    return parser.Format;
                }
            }
        }

        // Next try content heuristics (JSON -> XML -> TOML -> INI -> PlainText).
        foreach (var parser in _detectionOrder)
        {
            if (parser.Format is ConfigFormat.Raw or ConfigFormat.PlainText)
            {
                continue;
            }

            if (parser.CanParse(content, null))
            {
                return parser.Format;
            }
        }

        // Check plain-text extensions or key-value heuristic.
        if (_byFormat.TryGetValue(ConfigFormat.PlainText, out var plainParser) &&
            plainParser.CanParse(content, fileName))
        {
            var parsed = plainParser.Parse(content);
            return parsed.IsStructured ? ConfigFormat.PlainText : ConfigFormat.Raw;
        }

        return ConfigFormat.Raw;
    }

    public IConfigParser ResolveParser(ConfigFormat configuredFormat, string content, string? fileName = null)
    {
        var effectiveFormat = configuredFormat == ConfigFormat.Auto
            ? DetectFormat(content, fileName)
            : configuredFormat;

        return GetParser(effectiveFormat);
    }
}
