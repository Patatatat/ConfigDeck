using Avalonia;

namespace ConfigDeck.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase))
        {
            return RunHeadlessSmokeTest();
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static int RunHeadlessSmokeTest()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"configdeck-smoke-{Guid.NewGuid():N}");
        try
        {
            using var services = Services.AppServices.CreateAndInitializeAsync(tempDir).GetAwaiter().GetResult();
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
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
