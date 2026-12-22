using ConfigDeck.Core.Models;
using ConfigDeck.Core.Parsing;
using Xunit;

namespace ConfigDeck.Tests;

public sealed class ParserTests
{
    private readonly ConfigParserRegistry _registry = new();

    [Fact]
    public void JsonParser_FlattensNestedObjectsAndPreservesTypesOnEdit()
    {
        var json = """
            {
              // comment tolerance
              "Graphics": {
                "ResolutionWidth": 1920,
                "Fullscreen": true,
                "Quality": "High"
              },
              "Bindings": ["W", "A"]
            }
            """;

        var parser = new JsonConfigParser();
        var parsed = parser.Parse(json);

        Assert.True(parsed.IsStructured);
        Assert.Contains(parsed.Entries, e => e.Key == "Graphics.ResolutionWidth" && e.Value == "1920");
        Assert.Contains(parsed.Entries, e => e.Key == "Graphics.Fullscreen" && e.Value == "true");
        Assert.Contains(parsed.Entries, e => e.Key == "Bindings[0]" && e.Value == "W");

        var edited = parser.ApplyEdits(json,
        [
            new ConfigEditOperation { Key = "Graphics.ResolutionWidth", NewValue = "2560" },
            new ConfigEditOperation { Key = "Graphics.Fullscreen", NewValue = "false" },
            new ConfigEditOperation { Key = "Audio.MasterVolume", NewValue = "0.75" }
        ]);

        var reparsed = parser.Parse(edited);
        Assert.Empty(reparsed.Issues);
        Assert.Equal("2560", reparsed.Entries.First(e => e.Key == "Graphics.ResolutionWidth").Value);
        Assert.Equal("number", reparsed.Entries.First(e => e.Key == "Graphics.ResolutionWidth").ValueType);
        Assert.Equal("false", reparsed.Entries.First(e => e.Key == "Graphics.Fullscreen").Value);
        Assert.Equal("boolean", reparsed.Entries.First(e => e.Key == "Graphics.Fullscreen").ValueType);
        Assert.Equal("0.75", reparsed.Entries.First(e => e.Key == "Audio.MasterVolume").Value);
    }

    [Fact]
    public void JsonParser_ReportsLineNumberForInvalidSyntax()
    {
        var invalid = "{\n  \"Graphics\": {\n    \"Width\": 1920,\n  ";
        var validation = new JsonConfigParser().Validate(invalid);

        Assert.False(validation.IsValid);
        Assert.Contains(validation.Issues, i => i.Severity == ValidationSeverity.Error && i.LineNumber.HasValue);
    }

    [Fact]
    public void IniParser_PreservesCommentsAndHandlesDuplicateKeys()
    {
        var ini = """
            ; Primary video config
            [Video]
            Width=1920
            Height=1080
            CustomFlag=Alpha
            CustomFlag=Beta

            # Audio section
            [Audio]
            Volume = 80
            """;

        var parser = new IniConfigParser();
        var parsed = parser.Parse(ini);

        Assert.True(parsed.IsStructured);
        var flags = parsed.Entries.Where(e => e.Section == "Video" && e.Key == "CustomFlag").ToList();
        Assert.Equal(2, flags.Count);
        Assert.Equal(0, flags[0].OccurrenceIndex);
        Assert.Equal(1, flags[1].OccurrenceIndex);

        var updated = parser.ApplyEdits(ini,
        [
            new ConfigEditOperation { Section = "Video", Key = "CustomFlag", OccurrenceIndex = 1, NewValue = "Gamma" },
            new ConfigEditOperation { Section = "Audio", Key = "Volume", NewValue = "50" },
            new ConfigEditOperation { Section = "Input", Key = "Sensitivity", NewValue = "1.2" }
        ]);

        Assert.Contains("; Primary video config", updated);
        Assert.Contains("# Audio section", updated);
        Assert.Contains("CustomFlag=Alpha", updated);
        Assert.Contains("CustomFlag=Gamma", updated);
        Assert.Contains("Volume = 50", updated);
        Assert.Contains("[Input]", updated);
        Assert.Contains("Sensitivity=1.2", updated);
    }

    [Fact]
    public void IniParser_DetectsUnclosedSectionHeader()
    {
        var badIni = "[Video\nWidth=1920";
        var result = new IniConfigParser().Validate(badIni);

        Assert.False(result.IsValid);
        Assert.Equal(1, result.Issues[0].LineNumber);
    }

    [Fact]
    public void XmlParser_ParsesAndEditsElementsAndAttributes()
    {
        var xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <Config version="2">
              <Video>
                <Width>1920</Width>
                <Vsync>true</Vsync>
              </Video>
            </Config>
            """;

        var parser = new XmlConfigParser();
        var parsed = parser.Parse(xml);

        Assert.True(parsed.IsStructured);
        Assert.Contains(parsed.Entries, e => e.Key == "Config/@version" && e.Value == "2");
        Assert.Contains(parsed.Entries, e => e.Key == "Config/Video/Width" && e.Value == "1920");

        var edited = parser.ApplyEdits(xml,
        [
            new ConfigEditOperation { Key = "Config/Video/Width", NewValue = "3440" },
            new ConfigEditOperation { Key = "Config/@version", NewValue = "3" }
        ]);

        var reparsed = parser.Parse(edited);
        Assert.Equal("3440", reparsed.Entries.First(e => e.Key == "Config/Video/Width").Value);
        Assert.Equal("3", reparsed.Entries.First(e => e.Key == "Config/@version").Value);
    }

    [Fact]
    public void XmlParser_DetectsMalformedXml()
    {
        var badXml = "<Config><Video><Width>1920</Config>";
        var validation = new XmlConfigParser().Validate(badXml);

        Assert.False(validation.IsValid);
        Assert.NotNull(validation.Issues[0].LineNumber);
    }

    [Fact]
    public void TomlParser_ParsesTablesCommentsAndValidatesDuplicates()
    {
        var toml = """
            # Example TOML config
            title = "ExampleGame"

            [video]
            width = 1920 # keep this comment
            fullscreen = true
            modes = ["1080p", "1440p"]

            [audio.output]
            volume = 0.85
            """;

        var parser = new TomlConfigParser();
        var parsed = parser.Parse(toml);

        Assert.True(parsed.IsStructured);
        Assert.Empty(parsed.Issues);
        Assert.Contains(parsed.Entries, e => e.Section == "" && e.Key == "title" && e.Value == "ExampleGame");
        Assert.Contains(parsed.Entries, e => e.Section == "video" && e.Key == "width" && e.Value == "1920");
        Assert.Contains(parsed.Entries, e => e.Section == "audio.output" && e.Key == "volume" && e.Value == "0.85");

        var edited = parser.ApplyEdits(toml,
        [
            new ConfigEditOperation { Section = "video", Key = "width", NewValue = "2560" },
            new ConfigEditOperation { Section = "video", Key = "fullscreen", NewValue = "false" }
        ]);

        Assert.Contains("# keep this comment", edited);
        Assert.Contains("width = 2560", edited);
        Assert.Contains("fullscreen = false", edited);

        var duplicateToml = "[video]\nwidth = 1920\nwidth = 1280";
        var dupResult = parser.Validate(duplicateToml);
        Assert.False(dupResult.IsValid);
    }

    [Fact]
    public void PlainTextAndRawParsers_HandleCvArsAmbiguousFilesAndBinaryDetection()
    {
        var cfg = """
            // Engine cvars
            fps_max "240"
            set r_shadows "0"
            sensitivity=1.5
            fov: 103
            """;

        var plain = new PlainTextConfigParser();
        var parsed = plain.Parse(cfg);

        Assert.True(parsed.IsStructured);
        Assert.Equal(4, parsed.Entries.Count);

        var edited = plain.ApplyEdits(cfg, [new ConfigEditOperation { Key = "fps_max", NewValue = "144" }]);
        Assert.Contains("fps_max \"144\"", edited);

        var ambiguous = "This is just random prose\nAnother line without separator\nYet another freeform note\nkey=value";
        var ambParsed = plain.Parse(ambiguous);
        Assert.False(ambParsed.IsStructured);
        Assert.NotEmpty(ambParsed.Issues);

        var binaryResult = new RawConfigParser().Validate("abc\0def");
        Assert.False(binaryResult.IsValid);
    }

    [Fact]
    public void ParserRegistry_DetectsFormatsByExtensionAndContent()
    {
        Assert.Equal(ConfigFormat.Json, _registry.DetectFormat("{\"a\":1}", "settings.unknown"));
        Assert.Equal(ConfigFormat.Xml, _registry.DetectFormat("<root><k>v</k></root>", null));
        Assert.Equal(ConfigFormat.Ini, _registry.DetectFormat("[Video]\nWidth=1920\n", "video.ini"));
        Assert.Equal(ConfigFormat.Toml, _registry.DetectFormat("[video]\ntitle = \"test\"\n", "game.toml"));
        Assert.Equal(ConfigFormat.Raw, _registry.DetectFormat("unstructured text line one\nunstructured two\nunstructured three", "notes.dat"));
    }
}
