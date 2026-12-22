using ConfigDeck.Core.Models;
using ConfigDeck.Core.Parsing;

namespace ConfigDeck.Core.Services;

public interface IConfigValidationService
{
    ValidationResult ValidateContent(string content, ConfigFormat format, string? fileName = null);
    ValidationResult ValidateProfileForApply(Game game, ConfigProfile profile);
}

public sealed class ConfigValidationService : IConfigValidationService
{
    private readonly IConfigParserRegistry _parserRegistry;

    public ConfigValidationService(IConfigParserRegistry parserRegistry)
    {
        _parserRegistry = parserRegistry;
    }

    public ValidationResult ValidateContent(string content, ConfigFormat format, string? fileName = null)
    {
        var parser = _parserRegistry.ResolveParser(format, content, fileName);
        return parser.Validate(content);
    }

    public ValidationResult ValidateProfileForApply(Game game, ConfigProfile profile)
    {
        var result = new ValidationResult();

        if (game.ConfigFiles.Count == 0)
        {
            result.AddError($"Game '{game.Name}' has no tracked configuration files.");
            return result;
        }

        var snapshotMap = profile.Snapshots.ToDictionary(s => s.ConfigFileId, StringComparer.Ordinal);
        var validSnapshotCount = 0;

        foreach (var file in game.ConfigFiles)
        {
            if (string.IsNullOrWhiteSpace(file.FilePath))
            {
                result.AddError("Target configuration file path is empty.", fileLabel: file.Label);
                continue;
            }

            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(file.FilePath);
            }
            catch (Exception ex)
            {
                result.AddError($"Target file path is invalid: {ex.Message}", fileLabel: file.Label);
                continue;
            }

            if (!snapshotMap.TryGetValue(file.Id, out var snapshot))
            {
                if (file.IsRequired)
                {
                    result.AddError(
                        $"Profile '{profile.Name}' is missing a snapshot for required file '{file.Label}'.",
                        fileLabel: file.Label);
                }
                else
                {
                    result.AddWarning(
                        $"Optional file '{file.Label}' has no snapshot in this profile and will be skipped.",
                        fileLabel: file.Label);
                }
                continue;
            }

            validSnapshotCount++;

            // Syntax / structural validation.
            var effectiveFormat = snapshot.Format == ConfigFormat.Auto ? file.Format : snapshot.Format;
            var contentValidation = ValidateContent(snapshot.Content, effectiveFormat, fullPath);
            result.Merge(contentValidation, file.Label);

            // Empty overwrite guard.
            if (string.IsNullOrWhiteSpace(snapshot.Content) && File.Exists(fullPath))
            {
                try
                {
                    var info = new FileInfo(fullPath);
                    if (info.Length > 0)
                    {
                        result.AddWarning(
                            $"Snapshot for '{file.Label}' is empty while the existing file on disk is {info.Length} bytes.",
                            fileLabel: file.Label);
                    }
                }
                catch
                {
                    // Handled during write/access checks below.
                }
            }

            // Read-only / directory check.
            try
            {
                if (File.Exists(fullPath))
                {
                    var attrs = File.GetAttributes(fullPath);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                    {
                        result.AddError(
                            $"Target file '{file.Label}' is marked read-only and cannot be modified.",
                            fileLabel: file.Label);
                    }
                }
                else
                {
                    var parentDir = Path.GetDirectoryName(fullPath);
                    if (string.IsNullOrEmpty(parentDir))
                    {
                        result.AddError($"Cannot determine parent directory for '{file.Label}'.", fileLabel: file.Label);
                    }
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                result.AddError($"Cannot access target file '{file.Label}': {ex.Message}", fileLabel: file.Label);
            }
        }

        if (validSnapshotCount == 0 && result.IsValid)
        {
            result.AddError($"Profile '{profile.Name}' contains no snapshots matching any tracked configuration file.");
        }

        return result;
    }
}
