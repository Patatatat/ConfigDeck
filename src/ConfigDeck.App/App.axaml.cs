using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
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
            var isVerifyUi = Program.VerifyUiMode;
            var ownsTemp = isVerifyUi && string.IsNullOrWhiteSpace(Program.CustomDataDirectory);
            var customDataDir = ownsTemp
                ? Path.Combine(Path.GetTempPath(), $"configdeck-ui-{Guid.NewGuid():N}")
                : Program.CustomDataDirectory;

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
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (ownsTemp && customDataDir is not null && Directory.Exists(customDataDir))
                {
                    try { Directory.Delete(customDataDir, recursive: true); } catch { }
                }
            };

            mainWindow.Opened += async (_, _) =>
            {
                try
                {
                    await vm.InitializeAsync();

                    if (isVerifyUi)
                    {
                        var pages = new[] { "dashboard", "games", "profiles", "editor", "backups", "settings" };
                        foreach (var page in pages)
                        {
                            vm.Navigate(page);
                            await Task.Delay(120);
                            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
                        }
                        Console.WriteLine("VERIFY_UI_OK");
                        desktop.Shutdown(0);
                    }
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"VERIFY_UI_FAILED: {ex}");
                    if (isVerifyUi)
                    {
                        desktop.Shutdown(1);
                    }
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
