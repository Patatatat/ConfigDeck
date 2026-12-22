using Avalonia;
using ConfigDeck.Core.Models;

namespace ConfigDeck.App;

internal static class Program
{
    public static string? CustomDataDirectory { get; private set; }
    public static bool VerifyUiMode { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        CustomDataDirectory = GetArgValue(args, "--data-dir");
        var gameDir = GetArgValue(args, "--game-dir");

        if (args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase))
        {
            return RunHeadlessSmokeTest(CustomDataDirectory);
        }

        if (args.Contains("--self-test-write", StringComparer.OrdinalIgnoreCase))
        {
            return RunSelfTestWrite(CustomDataDirectory, gameDir);
        }

        if (args.Contains("--self-test-verify", StringComparer.OrdinalIgnoreCase))
        {
            return RunSelfTestVerify(CustomDataDirectory, gameDir);
        }

        VerifyUiMode = args.Contains("--verify-ui", StringComparer.OrdinalIgnoreCase);

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ConfigDeck failed to start: {ex}");
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static string? GetArgValue(string[] args, string flag)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
            {
                return args[i + 1];
            }
        }
        return null;
    }

    private static int RunHeadlessSmokeTest(string? dataDir)
    {
        var ownsTemp = string.IsNullOrWhiteSpace(dataDir);
        var targetDir = ownsTemp
            ? Path.Combine(Path.GetTempPath(), $"configdeck-smoke-{Guid.NewGuid():N}")
            : dataDir!;
        try
        {
            using var services = Services.AppServices.CreateAndInitializeAsync(targetDir).GetAwaiter().GetResult();
            var vm = new ViewModels.MainWindowViewModel(services);
            vm.InitializeAsync().GetAwaiter().GetResult();
            Console.WriteLine("ConfigDeck smoke test passed: DI, SQLite schema, services, and ViewModels initialized cleanly.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ConfigDeck smoke test failed: {ex}");
            return 1;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (ownsTemp && Directory.Exists(targetDir))
            {
                try { Directory.Delete(targetDir, recursive: true); } catch { }
            }
        }
    }

    private static int RunSelfTestWrite(string? dataDir, string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(dataDir) || string.IsNullOrWhiteSpace(gameDir))
        {
            Console.Error.WriteLine("--self-test-write requires both --data-dir and --game-dir.");
            return 2;
        }

        try
        {
            Directory.CreateDirectory(gameDir);
            var cfgPath = Path.Combine(gameDir, "player_settings.ini");
            File.WriteAllText(cfgPath, "[Graphics]\nResolutionWidth=1920\nQuality=High\n");

            using var services = Services.AppServices.CreateAndInitializeAsync(dataDir).GetAwaiter().GetResult();

            var addGame = services.GameManager.AddGameAsync(
                "ExampleGame",
                gameDir,
                null,
                "Executable verification fixture",
                [new GameConfigFile { Label = "Settings", FilePath = cfgPath, Format = ConfigFormat.Ini }]).GetAwaiter().GetResult();
            if (!addGame.Success || addGame.Value is null)
                throw new InvalidOperationException($"AddGame failed: {addGame.Message}");

            var game = addGame.Value;
            var cfgId = game.ConfigFiles[0].Id;

            var pHigh = services.ProfileManager.CreateProfileFromLiveFilesAsync(
                game.Id, "High Graphics", "Original baseline", "High Graphics").GetAwaiter().GetResult();
            if (!pHigh.Success || pHigh.Value is null)
                throw new InvalidOperationException($"CreateProfile failed: {pHigh.Message}");

            var pComp = services.ProfileManager.CreateBlankOrClonedProfileAsync(
                game.Id, "Competitive", "Max FPS preset", "Competitive").GetAwaiter().GetResult();
            if (!pComp.Success || pComp.Value is null)
                throw new InvalidOperationException($"CreateBlankProfile failed: {pComp.Message}");

            var upd = services.ProfileManager.UpdateSnapshotContentAsync(
                pComp.Value.Id, cfgId, "[Graphics]\nResolutionWidth=1920\nQuality=Low\n", ConfigFormat.Ini).GetAwaiter().GetResult();
            if (!upd.Success)
                throw new InvalidOperationException($"UpdateSnapshot failed: {upd.Message}");

            var apply = services.ConfigApplier.ApplyProfileAsync(game.Id, pComp.Value.Id).GetAwaiter().GetResult();
            if (!apply.Success || apply.BackupRecord is null)
                throw new InvalidOperationException($"ApplyProfile failed: {apply.Message}");

            var afterText = File.ReadAllText(cfgPath);
            if (!afterText.Contains("Quality=Low", StringComparison.Ordinal))
                throw new InvalidOperationException("Live config file was not updated to Competitive profile.");

            // Simulate external modification after switching.
            File.WriteAllText(cfgPath, "[Graphics]\nResolutionWidth=2560\nQuality=CustomExternal\n");
            var changes = services.ChangeDetectionService.DetectChangesForGameAsync(game.Id).GetAwaiter().GetResult();
            if (!changes.Any(c => c.Status == FileSyncStatus.ModifiedExternally))
                throw new InvalidOperationException("External change detection did not flag modified file.");

            Console.WriteLine("SELF_TEST_WRITE_OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SELF_TEST_WRITE_FAILED: {ex}");
            return 1;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
    }

    private static int RunSelfTestVerify(string? dataDir, string? gameDir)
    {
        if (string.IsNullOrWhiteSpace(dataDir) || string.IsNullOrWhiteSpace(gameDir))
        {
            Console.Error.WriteLine("--self-test-verify requires both --data-dir and --game-dir.");
            return 2;
        }

        try
        {
            var cfgPath = Path.Combine(gameDir, "player_settings.ini");
            using var services = Services.AppServices.CreateAndInitializeAsync(dataDir).GetAwaiter().GetResult();

            var games = services.GameManager.GetAllGamesAsync().GetAwaiter().GetResult();
            if (games.Count != 1 || games[0].Name != "ExampleGame")
                throw new InvalidOperationException($"Expected persisted game 'ExampleGame', found {games.Count}.");

            var game = games[0];
            var profiles = services.ProfileManager.GetProfilesForGameAsync(game.Id).GetAwaiter().GetResult();
            if (profiles.Count != 2)
                throw new InvalidOperationException($"Expected 2 persisted profiles, found {profiles.Count}.");

            var activeProfile = profiles.FirstOrDefault(p => p.Id == game.ActiveProfileId);
            if (activeProfile?.Name != "Competitive")
                throw new InvalidOperationException($"Expected active profile 'Competitive', found '{activeProfile?.Name}'.");

            var backups = services.BackupManager.GetBackupsAsync(game.Id).GetAwaiter().GetResult();
            var preApply = backups.FirstOrDefault(b => b.Trigger == BackupTrigger.PreApply);
            if (preApply is null)
                throw new InvalidOperationException("Expected persisted PreApply backup.");

            var integrity = services.BackupManager.VerifyBackupIntegrityAsync(preApply.Id).GetAwaiter().GetResult();
            if (!integrity.IsValid)
                throw new InvalidOperationException($"Backup integrity check failed: {integrity.Message}");

            var restore = services.BackupManager.RestoreBackupAsync(preApply.Id).GetAwaiter().GetResult();
            if (!restore.Success)
                throw new InvalidOperationException($"Backup restore failed: {restore.Message}");

            var restoredContent = File.ReadAllText(cfgPath);
            if (!restoredContent.Contains("Quality=High", StringComparison.Ordinal))
                throw new InvalidOperationException("Restored config file did not match original 'Quality=High' content.");

            Console.WriteLine("SELF_TEST_VERIFY_OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SELF_TEST_VERIFY_FAILED: {ex}");
            return 1;
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
    }
}
