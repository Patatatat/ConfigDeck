using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using Microsoft.Win32;

namespace ConfigDeck.Installer;

internal sealed class InstallManifest
{
    public string AppName { get; set; } = "ConfigDeck";
    public string Version { get; set; } = InstallerEngine.AppVersion;
    public string InstallDirectory { get; set; } = string.Empty;
    public List<string> InstalledFiles { get; set; } = [];
    public List<string> Shortcuts { get; set; } = [];
    public bool RegisteredInHkcu { get; set; }
    public DateTimeOffset InstalledAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

internal sealed class InstallOptions
{
    public string InstallDirectory { get; set; } = InstallerEngine.DefaultInstallDirectory;
    public bool CreateStartMenuShortcut { get; set; } = true;
    public bool CreateDesktopShortcut { get; set; } = true;
    public bool RegisterInWindows { get; set; } = true;
}

internal sealed class UninstallOptions
{
    public string InstallDirectory { get; set; } = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    public bool RemoveRegistryEntry { get; set; } = true;
}

internal static class InstallerEngine
{
    public const string AppVersion = "0.1.0";
    public const string AppDisplayName = "ConfigDeck";
    public const string MainExeName = "ConfigDeck.exe";
    public const string UninstallerExeName = "Uninstall.exe";
    public const string ManifestFileName = "install-manifest.json";
    private const string PayloadResourceName = "ConfigDeck.Payload.zip";
    private const string UninstallRegistrySubKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ConfigDeck";

    public static string DefaultInstallDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "ConfigDeck");

    public static string UserDataDirectory =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ConfigDeck");

    public static async Task<string> InstallAsync(
        InstallOptions options,
        IProgress<(int Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.InstallDirectory))
        {
            throw new ArgumentException("Install directory cannot be empty.");
        }

        var installDir = Path.GetFullPath(options.InstallDirectory.Trim());
        Directory.CreateDirectory(installDir);

        progress?.Report((10, "Reading embedded ConfigDeck package..."));

        var assembly = Assembly.GetExecutingAssembly();
        await using var payloadStream = assembly.GetManifestResourceStream(PayloadResourceName)
            ?? throw new InvalidOperationException("Embedded payload resource 'ConfigDeck.Payload.zip' was not found. Rebuild with build-release.ps1.");

        var manifest = new InstallManifest
        {
            InstallDirectory = installDir,
            RegisteredInHkcu = options.RegisterInWindows,
            InstalledAtUtc = DateTimeOffset.UtcNow
        };

        using (var archive = new ZipArchive(payloadStream, ZipArchiveMode.Read))
        {
            var entries = archive.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
            for (var i = 0; i < entries.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var entry = entries[i];
                var destPath = Path.GetFullPath(Path.Combine(installDir, entry.FullName));

                // Guard against Zip Slip path traversal.
                var normalizedRoot = installDir.EndsWith(Path.DirectorySeparatorChar)
                    ? installDir
                    : installDir + Path.DirectorySeparatorChar;
                if (!destPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Unsafe archive entry path: {entry.FullName}");
                }

                var parent = Path.GetDirectoryName(destPath);
                if (!string.IsNullOrEmpty(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                entry.ExtractToFile(destPath, overwrite: true);
                manifest.InstalledFiles.Add(Path.GetRelativePath(installDir, destPath));

                var pct = 15 + (int)(55.0 * (i + 1) / Math.Max(1, entries.Count));
                progress?.Report((pct, $"Extracting {entry.Name}..."));
            }
        }

        var mainExePath = Path.Combine(installDir, MainExeName);
        if (!File.Exists(mainExePath))
        {
            throw new FileNotFoundException($"Expected executable '{MainExeName}' was not found in the payload.", mainExePath);
        }

        // Copy current setup executable as Uninstall.exe inside the install directory.
        progress?.Report((75, "Installing uninstaller..."));
        var uninstallerPath = Path.Combine(installDir, UninstallerExeName);
        var currentExe = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(currentExe) &&
            File.Exists(currentExe) &&
            !string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(uninstallerPath), StringComparison.OrdinalIgnoreCase))
        {
            File.Copy(currentExe, uninstallerPath, overwrite: true);
            manifest.InstalledFiles.Add(UninstallerExeName);
        }

        // Create Start Menu & Desktop shortcuts (per-user, no admin required).
        if (options.CreateStartMenuShortcut)
        {
            progress?.Report((84, "Creating Start Menu shortcut..."));
            var startMenuDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                AppDisplayName);
            Directory.CreateDirectory(startMenuDir);
            var startShortcut = Path.Combine(startMenuDir, $"{AppDisplayName}.lnk");
            CreateShortcut(startShortcut, mainExePath, installDir, mainExePath, "ConfigDeck — Desktop Game Configuration Manager");
            manifest.Shortcuts.Add(startShortcut);
        }

        if (options.CreateDesktopShortcut)
        {
            progress?.Report((90, "Creating Desktop shortcut..."));
            var desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var desktopShortcut = Path.Combine(desktopDir, $"{AppDisplayName}.lnk");
            CreateShortcut(desktopShortcut, mainExePath, installDir, mainExePath, "ConfigDeck — Desktop Game Configuration Manager");
            manifest.Shortcuts.Add(desktopShortcut);
        }

        // Register in HKCU Uninstall key so it shows up in Windows Installed Apps (no admin required).
        if (options.RegisterInWindows)
        {
            progress?.Report((94, "Registering ConfigDeck for current user..."));
            RegisterUninstallEntry(installDir, mainExePath, uninstallerPath, manifest.InstalledFiles);
        }

        // Write manifest so Uninstall removes ONLY files installed by ConfigDeck.
        manifest.InstalledFiles.Add(ManifestFileName);
        var manifestPath = Path.Combine(installDir, ManifestFileName);
        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(manifestPath, json, cancellationToken).ConfigureAwait(false);

        progress?.Report((100, "Installation complete!"));
        return mainExePath;
    }

    public static async Task UninstallAsync(
        UninstallOptions options,
        IProgress<(int Percent, string Status)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var installDir = Path.GetFullPath(options.InstallDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var manifestPath = Path.Combine(installDir, ManifestFileName);

        InstallManifest? manifest = null;
        if (File.Exists(manifestPath))
        {
            try
            {
                var json = await File.ReadAllTextAsync(manifestPath, cancellationToken).ConfigureAwait(false);
                manifest = JsonSerializer.Deserialize<InstallManifest>(json);
            }
            catch
            {
                // Fall back to known filenames only.
            }
        }

        progress?.Report((20, "Removing shortcuts..."));
        if (manifest is not null)
        {
            foreach (var shortcut in manifest.Shortcuts)
            {
                TryDeleteFile(shortcut);
                var dir = Path.GetDirectoryName(shortcut);
                if (!string.IsNullOrEmpty(dir) &&
                    dir.EndsWith(Path.DirectorySeparatorChar + AppDisplayName, StringComparison.OrdinalIgnoreCase))
                {
                    TryDeleteDirectoryIfEmpty(dir);
                }
            }
        }

        if (options.RemoveRegistryEntry)
        {
            progress?.Report((45, "Removing Windows app registration..."));
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(UninstallRegistrySubKey, throwOnMissingSubKey: false);
            }
            catch
            {
                // Non-fatal.
            }
        }

        progress?.Report((70, "Removing installed program files..."));
        var filesToRemove = manifest?.InstalledFiles
            ?? [MainExeName, "README-PORTABLE.txt", ManifestFileName, UninstallerExeName];

        var selfPath = Environment.ProcessPath is not null ? Path.GetFullPath(Environment.ProcessPath) : string.Empty;
        var deferredSelfDelete = false;

        foreach (var relative in filesToRemove.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var fullPath = Path.GetFullPath(Path.Combine(installDir, relative));
            var normalizedRoot = installDir.EndsWith(Path.DirectorySeparatorChar)
                ? installDir
                : installDir + Path.DirectorySeparatorChar;
            if (!fullPath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(fullPath, selfPath, StringComparison.OrdinalIgnoreCase))
            {
                deferredSelfDelete = true;
                continue;
            }

            TryDeleteFile(fullPath);
        }

        // Explicitly NEVER delete user game configs or %LOCALAPPDATA%\ConfigDeck data/backups!
        if (!deferredSelfDelete)
        {
            TryDeleteDirectoryIfEmpty(installDir);
        }
        else
        {
            ScheduleSelfDelete(selfPath, installDir);
        }

        progress?.Report((100, "Uninstall complete. Your game configs and backups were preserved."));
    }

    private static void RegisterUninstallEntry(
        string installDir,
        string mainExePath,
        string uninstallerPath,
        List<string> installedFiles)
    {
        long totalBytes = 0;
        foreach (var rel in installedFiles)
        {
            var p = Path.Combine(installDir, rel);
            if (File.Exists(p))
            {
                try { totalBytes += new FileInfo(p).Length; } catch { }
            }
        }

        using var key = Registry.CurrentUser.CreateSubKey(UninstallRegistrySubKey);
        key.SetValue("DisplayName", AppDisplayName);
        key.SetValue("DisplayVersion", AppVersion);
        key.SetValue("Publisher", "ConfigDeck Contributors");
        key.SetValue("DisplayIcon", mainExePath);
        key.SetValue("InstallLocation", installDir);
        key.SetValue("UninstallString", $"\"{uninstallerPath}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{uninstallerPath}\" --uninstall --silent");
        key.SetValue("EstimatedSize", (int)Math.Max(1, totalBytes / 1024), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    private static void CreateShortcut(
        string shortcutPath,
        string targetPath,
        string workingDirectory,
        string iconPath,
        string description)
    {
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null) return;

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell is null) return;

        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = targetPath;
        shortcut.WorkingDirectory = workingDirectory;
        shortcut.IconLocation = $"{iconPath},0";
        shortcut.Description = description;
        shortcut.Save();
    }

    private static void ScheduleSelfDelete(string exePath, string installDir)
    {
        try
        {
            var cmd = $"/c ping 127.0.0.1 -n 3 > nul & del /f /q \"{exePath}\" & rmdir \"{installDir}\" 2>nul";
            Process.Start(new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = cmd,
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch
        {
            // Ignore self-cleanup scheduling errors.
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Non-fatal during uninstall.
        }
    }

    private static void TryDeleteDirectoryIfEmpty(string dir)
    {
        try
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir, recursive: false);
            }
        }
        catch
        {
            // Non-fatal.
        }
    }
}
