using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ConfigDeck.App.Services;
using ConfigDeck.App.ViewModels;
using ConfigDeck.App.Views;

namespace ConfigDeck.App;

public sealed class App : Application
{
    private AppServices? _services;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var isSmokeTest = desktop.Args?.Contains("--smoke-test", StringComparer.OrdinalIgnoreCase) == true;
            string? customDataDir = isSmokeTest
                ? Path.Combine(Path.GetTempPath(), $"configdeck-smoke-{Guid.NewGuid():N}")
                : null;

            _services = AppServices.CreateAndInitializeAsync(customDataDir).GetAwaiter().GetResult();
            var vm = new MainWindowViewModel(_services);

            var mainWindow = new MainWindow
            {
                DataContext = vm
            };
            desktop.MainWindow = mainWindow;

            desktop.Exit += (_, _) =>
            {
                _services?.Dispose();
                if (isSmokeTest && customDataDir is not null && Directory.Exists(customDataDir))
                {
                    try { Directory.Delete(customDataDir, recursive: true); } catch { }
                }
            };

            if (isSmokeTest)
            {
                vm.InitializeAsync().GetAwaiter().GetResult();
                desktop.Shutdown(0);
                return;
            }

            mainWindow.Opened += async (_, _) => await vm.InitializeAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
