namespace ConfigDeck.Installer;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var isSilent = args.Contains("--silent", StringComparer.OrdinalIgnoreCase);
        var isUninstall = args.Contains("--uninstall", StringComparer.OrdinalIgnoreCase)
                          || Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty)
                              .Equals("Uninstall", StringComparison.OrdinalIgnoreCase);
        var noShortcuts = args.Contains("--no-shortcuts", StringComparer.OrdinalIgnoreCase);
        var noRegistry = args.Contains("--no-registry", StringComparer.OrdinalIgnoreCase);
        var installDir = GetArgValue(args, "--install-dir");

        if (isSilent)
        {
            try
            {
                if (isUninstall)
                {
                    var targetDir = !string.IsNullOrWhiteSpace(installDir)
                        ? installDir
                        : AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
                    InstallerEngine.UninstallAsync(new UninstallOptions
                    {
                        InstallDirectory = targetDir,
                        RemoveRegistryEntry = !noRegistry
                    }).GetAwaiter().GetResult();
                    Console.WriteLine("UNINSTALL_OK");
                }
                else
                {
                    var targetDir = !string.IsNullOrWhiteSpace(installDir)
                        ? installDir
                        : InstallerEngine.DefaultInstallDirectory;
                    var exePath = InstallerEngine.InstallAsync(new InstallOptions
                    {
                        InstallDirectory = targetDir,
                        CreateStartMenuShortcut = !noShortcuts,
                        CreateDesktopShortcut = !noShortcuts,
                        RegisterInWindows = !noRegistry
                    }).GetAwaiter().GetResult();
                    Console.WriteLine($"INSTALL_OK: {exePath}");
                }
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"SETUP_FAILED: {ex}");
                return 1;
            }
        }

        ApplicationConfiguration.Initialize();
        if (isUninstall)
        {
            var targetDir = !string.IsNullOrWhiteSpace(installDir)
                ? installDir
                : AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            Application.Run(new UninstallerForm(targetDir));
        }
        else
        {
            Application.Run(new InstallerForm());
        }

        return 0;
    }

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
}
