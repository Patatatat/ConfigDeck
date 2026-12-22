using ConfigDeck.Core.Models;
using ConfigDeck.Core.Parsing;
using ConfigDeck.Core.Services;
using ConfigDeck.Core.Utilities;
using ConfigDeck.Data;
using Xunit;

namespace ConfigDeck.Tests;

public sealed class SafetyAndReliabilityTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"configdeck-safe-{Guid.NewGuid():N}");
    private readonly IAppPaths _appPaths;
    private readonly SqliteConfigRepository _repository;
    private readonly GameManager _gameManager;
    private readonly BackupManager _backupManager;
    private readonly ChangeDetectionService _changeDetector;
    private readonly ProfileManager _profileManager;
    private readonly ConfigApplier _applier;

    public SafetyAndReliabilityTests()
    {
        _appPaths = new DefaultAppPaths(_tempDir);
        _appPaths.EnsureDirectoriesExist();

        var factory = new SqliteConnectionFactory(_appPaths.DatabasePath);
        new DatabaseInitializer(factory).InitializeAsync().GetAwaiter().GetResult();

        var registry = new ConfigParserRegistry();
        _repository = new SqliteConfigRepository(factory);
        _gameManager = new GameManager(_repository);
        _backupManager = new BackupManager(_repository, _appPaths);
        _changeDetector = new ChangeDetectionService(_repository);
        _profileManager = new ProfileManager(_repository, registry, _backupManager);
        _applier = new ConfigApplier(_repository, new ConfigValidationService(registry), _changeDetector, _backupManager);
    }

    public void Dispose()
    {
        _changeDetector.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task BackupManager_VerifiesIntegrityDetectsTamperingAndRestoresSafely()
    {
        var gameDir = Path.Combine(_tempDir, "GameA");
        Directory.CreateDirectory(gameDir);
        var cfgPath = Path.Combine(gameDir, "config.ini");
        await File.WriteAllTextAsync(cfgPath, "[Graphics]\nPreset=High\n");

        var game = (await _gameManager.AddGameAsync(
            "GameA", gameDir, null, "",
            [new GameConfigFile { Label = "Config", FilePath = cfgPath, Format = ConfigFormat.Ini }])).Value!;

        var backup = (await _backupManager.CreateBackupAsync(game.Id, BackupTrigger.Manual)).Value!;
        var okCheck = await _backupManager.VerifyBackupIntegrityAsync(backup.Id);
        Assert.True(okCheck.IsValid);

        // Overwrite live file and restore backup.
        await File.WriteAllTextAsync(cfgPath, "[Graphics]\nPreset=Low\n");
        var restoreRes = await _backupManager.RestoreBackupAsync(backup.Id);
        Assert.True(restoreRes.Success);
        Assert.Contains("Preset=High", await File.ReadAllTextAsync(cfgPath));

        // PreRestore safety backup must have been created automatically.
        var allBackups = await _backupManager.GetBackupsAsync(game.Id);
        Assert.Contains(allBackups, b => b.Trigger == BackupTrigger.PreRestore);

        // Tamper with backup file and verify tamper detection blocks restore.
        var backupFilePath = Path.Combine(backup.BackupDirectory, backup.Files[0].BackupRelativePath);
        await File.WriteAllTextAsync(backupFilePath, "CORRUPTED");
        var badCheck = await _backupManager.VerifyBackupIntegrityAsync(backup.Id);
        Assert.False(badCheck.IsValid);
        var blockedRestore = await _backupManager.RestoreBackupAsync(backup.Id);
        Assert.False(blockedRestore.Success);
    }

    [Fact]
    public async Task BackupManager_RetentionPrunesOnlyAutoBackupsAndPreservesManual()
    {
        var gameDir = Path.Combine(_tempDir, "GameRetain");
        Directory.CreateDirectory(gameDir);
        var cfgPath = Path.Combine(gameDir, "cfg.ini");
        await File.WriteAllTextAsync(cfgPath, "[Main]\nMode=1\n");

        var game = (await _gameManager.AddGameAsync(
            "GameRetain", gameDir, null, "",
            [new GameConfigFile { Label = "Cfg", FilePath = cfgPath, Format = ConfigFormat.Ini }])).Value!;

        await _repository.SaveSettingsAsync(new AppSettings { MaxAutoBackupsPerGame = 2 });

        await _backupManager.CreateBackupAsync(game.Id, BackupTrigger.Manual, notes: "Keep me");
        await _backupManager.CreateBackupAsync(game.Id, BackupTrigger.PreApply);
        await Task.Delay(15);
        await _backupManager.CreateBackupAsync(game.Id, BackupTrigger.PreApply);
        await Task.Delay(15);
        await _backupManager.CreateBackupAsync(game.Id, BackupTrigger.PreApply);

        var backups = await _backupManager.GetBackupsAsync(game.Id);
        Assert.Single(backups, b => b.Trigger == BackupTrigger.Manual);
        Assert.Equal(2, backups.Count(b => b.Trigger == BackupTrigger.PreApply));
    }

    [Fact]
    public async Task ConfigApplier_RefusesSilentOverwriteOfExternalChangesAndCreatesPreApplyBackup()
    {
        var gameDir = Path.Combine(_tempDir, "GameSwitch");
        Directory.CreateDirectory(gameDir);
        var cfgPath = Path.Combine(gameDir, "settings.ini");
        await File.WriteAllTextAsync(cfgPath, "[Video]\nQuality=High\n");

        var game = (await _gameManager.AddGameAsync(
            "GameSwitch", gameDir, null, "",
            [new GameConfigFile { Label = "Settings", FilePath = cfgPath, Format = ConfigFormat.Ini }])).Value!;
        var cfgId = game.ConfigFiles[0].Id;

        var pHigh = (await _profileManager.CreateProfileFromLiveFilesAsync(game.Id, "High", "", "High Graphics")).Value!;
        var pLow = (await _profileManager.CreateBlankOrClonedProfileAsync(game.Id, "Low", "", "Low Graphics")).Value!;
        await _profileManager.UpdateSnapshotContentAsync(pLow.Id, cfgId, "[Video]\nQuality=Low\n", ConfigFormat.Ini);

        // Simulate external modification outside ConfigDeck.
        await File.WriteAllTextAsync(cfgPath, "[Video]\nQuality=CustomExternal\n");

        // Applying without force MUST pause and ask confirmation.
        var paused = await _applier.ApplyProfileAsync(game.Id, pLow.Id, forceOverwriteExternalChanges: false);
        Assert.False(paused.Success);
        Assert.True(paused.RequiresExternalChangeConfirmation);
        Assert.Contains("CustomExternal", await File.ReadAllTextAsync(cfgPath));

        // Applying with force creates a verified PreApply backup and updates the file.
        var applied = await _applier.ApplyProfileAsync(game.Id, pLow.Id, forceOverwriteExternalChanges: true);
        Assert.True(applied.Success);
        Assert.NotNull(applied.BackupRecord);
        Assert.Contains("Quality=Low", await File.ReadAllTextAsync(cfgPath));

        // Check backup captured the external modification!
        var backupFilePath = Path.Combine(applied.BackupRecord!.BackupDirectory, applied.BackupRecord.Files[0].BackupRelativePath);
        Assert.Contains("CustomExternal", await File.ReadAllTextAsync(backupFilePath));

        // Switching back to High should now succeed cleanly (file matches active Low profile).
        var backToHigh = await _applier.ApplyProfileAsync(game.Id, pHigh.Id);
        Assert.True(backToHigh.Success);
        Assert.Contains("Quality=High", await File.ReadAllTextAsync(cfgPath));
    }

    [Fact]
    public async Task ChangeDetectionService_DetectsAllSyncStates()
    {
        var gameDir = Path.Combine(_tempDir, "GameDetect");
        Directory.CreateDirectory(gameDir);
        var cfgPath = Path.Combine(gameDir, "app.ini");
        await File.WriteAllTextAsync(cfgPath, "[A]\nK=1\n");

        var game = (await _gameManager.AddGameAsync(
            "GameDetect", gameDir, null, "",
            [new GameConfigFile { Label = "App", FilePath = cfgPath, Format = ConfigFormat.Ini }])).Value!;

        // 1. No active profile
        var state1 = await _changeDetector.DetectChangesForGameAsync(game.Id);
        Assert.Equal(FileSyncStatus.NoActiveProfile, state1[0].Status);

        // 2. In sync after creating first profile
        await _profileManager.CreateProfileFromLiveFilesAsync(game.Id, "Default", "", "Custom");
        var state2 = await _changeDetector.DetectChangesForGameAsync(game.Id);
        Assert.Equal(FileSyncStatus.InSync, state2[0].Status);

        // 3. Modified externally
        await File.WriteAllTextAsync(cfgPath, "[A]\nK=2\n");
        var state3 = await _changeDetector.DetectChangesForGameAsync(game.Id);
        Assert.Equal(FileSyncStatus.ModifiedExternally, state3[0].Status);

        // 4. Missing
        File.Delete(cfgPath);
        var state4 = await _changeDetector.DetectChangesForGameAsync(game.Id);
        Assert.Equal(FileSyncStatus.Missing, state4[0].Status);
    }
}
