using ConfigDeck.Core.Models;
using ConfigDeck.Core.Parsing;
using ConfigDeck.Core.Services;
using ConfigDeck.Core.Utilities;
using ConfigDeck.Data;
using Xunit;

namespace ConfigDeck.Tests;

public sealed class PersistenceAndManagersTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"configdeck-db-{Guid.NewGuid():N}");
    private readonly IAppPaths _appPaths;
    private readonly SqliteConfigRepository _repository;
    private readonly GameManager _gameManager;
    private readonly BackupManager _backupManager;
    private readonly ProfileManager _profileManager;

    public PersistenceAndManagersTests()
    {
        _appPaths = new DefaultAppPaths(_tempDir);
        _appPaths.EnsureDirectoriesExist();

        var factory = new SqliteConnectionFactory(_appPaths.DatabasePath);
        new DatabaseInitializer(factory).InitializeAsync().GetAwaiter().GetResult();

        _repository = new SqliteConfigRepository(factory);
        _gameManager = new GameManager(_repository);
        _backupManager = new BackupManager(_repository, _appPaths);
        _profileManager = new ProfileManager(_repository, new ConfigParserRegistry(), _backupManager);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task GameManager_RemovingGamePreservesActualFilesAndBackups()
    {
        var gameDir = Path.Combine(_tempDir, "ExampleGame");
        Directory.CreateDirectory(gameDir);
        var cfgPath = Path.Combine(gameDir, "player_settings.ini");
        await File.WriteAllTextAsync(cfgPath, "[Video]\nWidth=1920\n");

        var addRes = await _gameManager.AddGameAsync(
            "ExampleGame",
            gameDir,
            null,
            "Test notes",
            [new GameConfigFile { Label = "Video", FilePath = cfgPath, Format = ConfigFormat.Ini }]);

        Assert.True(addRes.Success);
        var game = addRes.Value!;

        var backupRes = await _backupManager.CreateBackupAsync(game.Id, BackupTrigger.Manual);
        Assert.True(backupRes.Success);

        var removeRes = await _gameManager.RemoveGameAsync(game.Id);
        Assert.True(removeRes.Success);

        // Actual game file on disk MUST remain untouched.
        Assert.True(File.Exists(cfgPath));
        // Backup history MUST remain intact after game removal.
        var backups = await _backupManager.GetBackupsAsync();
        Assert.Single(backups);
        Assert.Equal("ExampleGame", backups[0].GameName);
    }

    [Fact]
    public async Task ProfileManager_LifecycleAndPortableExportBundleContainsNoLocalPaths()
    {
        var gameDir = Path.Combine(_tempDir, "SampleShooter");
        Directory.CreateDirectory(gameDir);
        var cfgPath = Path.Combine(gameDir, "video.ini");
        await File.WriteAllTextAsync(cfgPath, "[Display]\nFpsLimit=240\n");

        var game = (await _gameManager.AddGameAsync(
            "SampleShooter",
            gameDir,
            null,
            "",
            [new GameConfigFile { Label = "Display", FilePath = cfgPath, Format = ConfigFormat.Ini }])).Value!;

        var created = await _profileManager.CreateProfileFromLiveFilesAsync(
            game.Id, "Competitive", "Low latency", "Competitive");
        Assert.True(created.Success);

        var duplicated = await _profileManager.DuplicateProfileAsync(created.Value!.Id, "High Graphics");
        Assert.True(duplicated.Success);

        var renamed = await _profileManager.RenameProfileAsync(duplicated.Value!.Id, "Ultra Quality");
        Assert.True(renamed.Success);
        Assert.Equal("Ultra Quality", renamed.Value!.Name);

        var bundlePath = Path.Combine(_tempDir, "competitive.configdeck.json");
        var exportRes = await _profileManager.ExportProfileBundleAsync(created.Value.Id, bundlePath);
        Assert.True(exportRes.Success);

        var bundleJson = await File.ReadAllTextAsync(bundlePath);
        // Export bundles must NEVER leak machine-specific absolute paths.
        Assert.DoesNotContain(gameDir, bundleJson);
        Assert.DoesNotContain(cfgPath, bundleJson);
        Assert.Contains("video.ini", bundleJson);

        var imported = await _profileManager.ImportProfileBundleAsync(game.Id, bundlePath, "Imported Comp");
        Assert.True(imported.Success);
        Assert.Single(imported.Value!.Snapshots);
    }

    [Fact]
    public async Task Repository_PersistsAndLoadsSettingsAndActivityLogs()
    {
        var settings = new AppSettings
        {
            MaxAutoBackupsPerGame = 35,
            EnableExternalChangeMonitoring = false,
            ChangeScanIntervalSeconds = 25,
            ConfirmBeforeDelete = true
        };

        await _repository.SaveSettingsAsync(settings);
        var loaded = await _repository.GetSettingsAsync();

        Assert.Equal(35, loaded.MaxAutoBackupsPerGame);
        Assert.False(loaded.EnableExternalChangeMonitoring);
        Assert.Equal(25, loaded.ChangeScanIntervalSeconds);

        await _repository.InsertActivityAsync(new ActivityLogEntry
        {
            GameName = "ExampleGame",
            Action = "Test Action",
            Details = "Logged cleanly",
            Severity = ActivitySeverity.Success
        });

        var recent = await _repository.GetRecentActivityAsync(10);
        Assert.Single(recent);
        Assert.Equal("Test Action", recent[0].Action);
    }
}
