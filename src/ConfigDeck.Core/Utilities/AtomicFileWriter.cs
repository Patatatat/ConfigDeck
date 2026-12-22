using System.Text;

namespace ConfigDeck.Core.Utilities;

/// <summary>
/// Writes files atomically by flushing a temporary sibling file and replacing
/// the destination via File.Move, preventing half-written configs on failure.
/// </summary>
public static class AtomicFileWriter
{
    public static async Task WriteAllTextAsync(
        string targetPath,
        string content,
        bool createDirectoryIfMissing = true,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(targetPath);
        var directory = Path.GetDirectoryName(fullPath);

        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            if (!createDirectoryIfMissing)
            {
                throw new DirectoryNotFoundException($"Directory does not exist: {directory}");
            }

            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{fullPath}.configdeck.tmp.{Guid.NewGuid():N}";
        try
        {
            var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content ?? string.Empty);

            await using (var fs = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                await fs.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await fs.FlushAsync(cancellationToken).ConfigureAwait(false);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tempPath);
            throw;
        }
    }

    public static async Task CopyFileAtomicAsync(
        string sourcePath,
        string targetPath,
        bool createDirectoryIfMissing = true,
        CancellationToken cancellationToken = default)
    {
        var fullTarget = Path.GetFullPath(targetPath);
        var directory = Path.GetDirectoryName(fullTarget);

        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            if (!createDirectoryIfMissing)
            {
                throw new DirectoryNotFoundException($"Directory does not exist: {directory}");
            }

            Directory.CreateDirectory(directory);
        }

        var tempPath = $"{fullTarget}.configdeck.tmp.{Guid.NewGuid():N}";
        try
        {
            await using (var src = new FileStream(
                sourcePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 81920,
                useAsync: true))
            await using (var dst = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                await src.CopyToAsync(dst, cancellationToken).ConfigureAwait(false);
                await dst.FlushAsync(cancellationToken).ConfigureAwait(false);
                dst.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullTarget, overwrite: true);
        }
        catch
        {
            TryDeleteTempFile(tempPath);
            throw;
        }
    }

    private static void TryDeleteTempFile(string tempPath)
    {
        try
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }
        }
        catch
        {
            // Ignore cleanup failure when surfacing the primary I/O error.
        }
    }
}
