using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using ConfigDeck.App.Views;

namespace ConfigDeck.App.Services;

public enum ExternalChangeAction
{
    Cancel,
    BackupAndOverwrite,
    CaptureAsNewProfile
}

public sealed class DialogService
{
    private static Window? GetMainWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            return desktop.MainWindow;
        }
        return null;
    }

    public async Task<bool> ConfirmAsync(string title, string message, string confirmLabel = "Confirm", bool isDanger = false)
    {
        var owner = GetMainWindow();
        if (owner is null) return false;

        var dialog = new ConfirmDialogWindow(title, message, confirmLabel, "Cancel", secondaryActionLabel: null, isDanger);
        var result = await dialog.ShowDialog<string?>(owner);
        return result == "primary";
    }

    public async Task<ExternalChangeAction> PromptExternalChangeAsync(string gameName, IReadOnlyList<string> modifiedFiles)
    {
        var owner = GetMainWindow();
        if (owner is null) return ExternalChangeAction.Cancel;

        var fileList = string.Join("\n• ", modifiedFiles);
        var message = $"External modifications were detected for '{gameName}':\n\n• {fileList}\n\n" +
                      "ConfigDeck will never silently overwrite your changes. How would you like to proceed?";

        var dialog = new ConfirmDialogWindow(
            title: "External Changes Detected",
            message: message,
            primaryLabel: "Backup & Overwrite",
            cancelLabel: "Cancel",
            secondaryActionLabel: "Capture to New Profile",
            isDanger: false);

        var result = await dialog.ShowDialog<string?>(owner);
        return result switch
        {
            "primary" => ExternalChangeAction.BackupAndOverwrite,
            "secondary" => ExternalChangeAction.CaptureAsNewProfile,
            _ => ExternalChangeAction.Cancel
        };
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var owner = GetMainWindow();
        if (owner is null) return null;

        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickOpenFileAsync(string title, IReadOnlyList<FilePickerFileType>? filters = null)
    {
        var owner = GetMainWindow();
        if (owner is null) return null;

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = filters
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedFileName, string defaultExtension)
    {
        var owner = GetMainWindow();
        if (owner is null) return null;

        var file = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedFileName,
            DefaultExtension = defaultExtension
        });
        return file?.TryGetLocalPath();
    }
}
