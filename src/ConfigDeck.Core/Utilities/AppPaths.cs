namespace ConfigDeck.Core.Utilities;

public interface IAppPaths
{
    string DataDirectory { get; }
    string DatabasePath { get; }
    string DefaultBackupDirectory { get; }
    string IconsDirectory { get; }
    void EnsureDirectoriesExist();
}

public sealed class DefaultAppPaths : IAppPaths
{
    public string DataDirectory { get; }
    public string DatabasePath => Path.Combine(DataDirectory, "configdeck.db");
    public string DefaultBackupDirectory => Path.Combine(DataDirectory, "backups");
    public string IconsDirectory => Path.Combine(DataDirectory, "icons");

    public DefaultAppPaths(string? customDataDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(customDataDirectory))
        {
            DataDirectory = customDataDirectory;
        }
        else if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            DataDirectory = Path.Combine(localAppData, "ConfigDeck");
        }
        else if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            DataDirectory = Path.Combine(home, "Library", "Application Support", "ConfigDeck");
        }
        else
        {
            var xdgData = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            if (!string.IsNullOrWhiteSpace(xdgData))
            {
                DataDirectory = Path.Combine(xdgData, "ConfigDeck");
            }
            else
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                DataDirectory = Path.Combine(home, ".local", "share", "ConfigDeck");
            }
        }
    }

    public void EnsureDirectoriesExist()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(DefaultBackupDirectory);
        Directory.CreateDirectory(IconsDirectory);
    }
}
