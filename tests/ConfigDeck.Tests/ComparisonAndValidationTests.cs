using ConfigDeck.Core.Models;
using ConfigDeck.Core.Parsing;
using ConfigDeck.Core.Services;
using Xunit;

namespace ConfigDeck.Tests;

public sealed class ComparisonAndValidationTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"configdeck-test-{Guid.NewGuid():N}");
    private readonly ConfigParserRegistry _registry = new();

    public ComparisonAndValidationTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void ComparisonService_ClassifiesStructuredDiffsAccurately()
    {
        var left = "[Video]\nWidth=1920\nHeight=1080\nShadows=High\nBloom=true\n";
        var right = "[Video]\nWidth=1920\nHeight=1080\nShadows=Low\nVsync=false\n";

        var service = new ConfigComparisonService(_registry);
        var diff = service.Compare(left, right, ConfigFormat.Ini);

        Assert.True(diff.IsStructured);
        Assert.Equal(2, diff.IdenticalCount);
        Assert.Equal(1, diff.ChangedCount);
        Assert.Equal(1, diff.AddedCount);
        Assert.Equal(1, diff.RemovedCount);

        Assert.Contains(diff.Entries, e => e.Key == "Shadows" && e.Kind == DiffKind.Changed && e.LeftValue == "High" && e.RightValue == "Low");
        Assert.Contains(diff.Entries, e => e.Key == "Vsync" && e.Kind == DiffKind.Added);
        Assert.Contains(diff.Entries, e => e.Key == "Bloom" && e.Kind == DiffKind.Removed);
    }

    [Fact]
    public void ComparisonService_ComputesLineDiffForRawConfigs()
    {
        var left = "alpha\nbeta\ngamma";
        var right = "alpha\ndelta\ngamma\nepsilon";

        var service = new ConfigComparisonService(_registry);
        var diff = service.Compare(left, right, ConfigFormat.Raw);

        Assert.False(diff.IsStructured);
        Assert.Equal(2, diff.IdenticalCount);
        Assert.True(diff.AddedCount >= 1);
        Assert.True(diff.RemovedCount >= 1);
    }

    [Fact]
    public void ValidationService_BlocksInvalidSyntaxAndWarnsOnEmptyOverwrite()
    {
        var targetPath = Path.Combine(_tempDir, "settings.json");
        File.WriteAllText(targetPath, "{\"fps\": 60}");

        var cfgFile = new GameConfigFile
        {
            Id = "f1",
            GameId = "g1",
            Label = "Settings",
            FilePath = targetPath,
            Format = ConfigFormat.Json,
            IsRequired = true
        };

        var game = new Game
        {
            Id = "g1",
            Name = "ExampleGame",
            ConfigFiles = [cfgFile]
        };

        var validator = new ConfigValidationService(_registry);

        var invalidProfile = new ConfigProfile
        {
            GameId = "g1",
            Name = "Broken",
            Snapshots = [new ProfileFileSnapshot { ConfigFileId = "f1", Format = ConfigFormat.Json, Content = "{bad json" }]
        };
        Assert.False(validator.ValidateProfileForApply(game, invalidProfile).IsValid);

        var emptyProfile = new ConfigProfile
        {
            GameId = "g1",
            Name = "Empty",
            Snapshots = [new ProfileFileSnapshot { ConfigFileId = "f1", Format = ConfigFormat.Json, Content = "" }]
        };
        var emptyResult = validator.ValidateProfileForApply(game, emptyProfile);
        Assert.True(emptyResult.HasWarnings);

        var validProfile = new ConfigProfile
        {
            GameId = "g1",
            Name = "Valid",
            Snapshots = [new ProfileFileSnapshot { ConfigFileId = "f1", Format = ConfigFormat.Json, Content = "{\"fps\": 144}" }]
        };
        Assert.True(validator.ValidateProfileForApply(game, validProfile).IsValid);
    }
}
