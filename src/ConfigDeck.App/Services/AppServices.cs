using ConfigDeck.Core.Abstractions;
using ConfigDeck.Core.Parsing;
using ConfigDeck.Core.Services;
using ConfigDeck.Core.Utilities;
using ConfigDeck.Data;

namespace ConfigDeck.App.Services;

/// <summary>
/// Lightweight composition root avoiding unnecessary DI framework bloat.
/// </summary>
public sealed class AppServices : IDisposable
{
    public IAppPaths AppPaths { get; }
    public IConfigRepository Repository { get; }
    public IConfigParserRegistry ParserRegistry { get; }
    public IConfigValidationService ValidationService { get; }
    public IConfigComparisonService ComparisonService { get; }
    public IChangeDetectionService ChangeDetectionService { get; }
    public IGameManager GameManager { get; }
    public IBackupManager BackupManager { get; }
    public IProfileManager ProfileManager { get; }
    public IConfigApplier ConfigApplier { get; }
    public NotificationService Notifications { get; }
    public DialogService Dialogs { get; }

    private AppServices(string? customDataDirectory)
    {
        AppPaths = new DefaultAppPaths(customDataDirectory);
        AppPaths.EnsureDirectoriesExist();

        var connectionFactory = new SqliteConnectionFactory(AppPaths.DatabasePath);
        Repository = new SqliteConfigRepository(connectionFactory);
        ParserRegistry = new ConfigParserRegistry();
        ValidationService = new ConfigValidationService(ParserRegistry);
        ComparisonService = new ConfigComparisonService(ParserRegistry);
        ChangeDetectionService = new ChangeDetectionService(Repository);
        GameManager = new GameManager(Repository);
        BackupManager = new BackupManager(Repository, AppPaths);
        ProfileManager = new ProfileManager(Repository, ParserRegistry, BackupManager);
        ConfigApplier = new ConfigApplier(Repository, ValidationService, ChangeDetectionService, BackupManager);
        Notifications = new NotificationService();
        Dialogs = new DialogService();
    }

    public static async Task<AppServices> CreateAndInitializeAsync(string? customDataDirectory = null)
    {
        var services = new AppServices(customDataDirectory);
        var initializer = new DatabaseInitializer(new SqliteConnectionFactory(services.AppPaths.DatabasePath));
        await initializer.InitializeAsync().ConfigureAwait(false);
        return services;
    }

    public void Dispose()
    {
        ChangeDetectionService.Dispose();
    }
}
