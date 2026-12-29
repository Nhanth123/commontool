using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.Options;
using Microsoft.Extensions.Options;
using Serilog;

namespace CommonTool.Services;

public sealed class CleanupService(IOptions<CleanupOptions> options) : ICleanupService
{
    private readonly CleanupOptions _options = options?.Value ?? throw new ArgumentNullException(nameof(options));

    public Task<CleanupResult> RemoveDesktopShortcutsAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            var desktopPath = _options.GetEffectiveDesktopPath();
            Log.Information("Desktop path: {Path}", desktopPath);

            if (string.IsNullOrWhiteSpace(desktopPath) || !Directory.Exists(desktopPath))
            {
                Log.Warning("Desktop path is invalid or does not exist: {Path}", desktopPath);
                return new CleanupResult(false, $"Desktop path does not exist: {desktopPath}");
            }

            int removedCount = 0;
            int failedCount = 0;

            foreach (var file in Directory.GetFiles(desktopPath, "*.url"))
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    File.Delete(file);
                    removedCount++;
                    Log.Information("Removed desktop shortcut: {File}", Path.GetFileName(file));
                }
                catch (IOException ex)
                {
                    failedCount++;
                    Log.Error(ex, "Error removing file: {File}", file);
                }
                catch (UnauthorizedAccessException ex)
                {
                    failedCount++;
                    Log.Error(ex, "Unauthorized access removing file: {File}", file);
                }
            }

            if (failedCount > 0)
            {
                return new CleanupResult(
                    false,
                    $"Removed {removedCount} shortcut(s), but {failedCount} failed. Check logs for details.",
                    removedCount);
            }

            var message = removedCount == 0
                ? $"No .url shortcuts found in {desktopPath}."
                : $"Removed {removedCount} desktop shortcut(s).";

            return new CleanupResult(true, message, removedCount);
        }, cancellationToken);
    }

    public Task<CleanupResult> RemoveDeployFolderAsync(CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var deployFolderPath = _options.DeployFolderPath?.Trim();
            Log.Information("Deploy folder path: {Path}", deployFolderPath);

            if (string.IsNullOrWhiteSpace(deployFolderPath))
            {
                Log.Warning("Deploy folder path is not configured.");
                return new CleanupResult(false, "Deploy folder path is not configured in appsettings.json.");
            }

            var fullPath = Path.GetFullPath(deployFolderPath);
            var rootPath = Path.GetPathRoot(fullPath);
            if (!string.IsNullOrEmpty(rootPath) &&
                string.Equals(
                    fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
            {
                Log.Error("Refusing to delete root directory: {Path}", fullPath);
                return new CleanupResult(false, $"Refusing to delete root directory: {fullPath}");
            }

            try
            {
                if (!Directory.Exists(fullPath))
                {
                    Log.Warning("Deploy folder does not exist: {Path}", fullPath);
                    return new CleanupResult(false, $"Folder does not exist: {fullPath}");
                }

                Directory.Delete(fullPath, recursive: true);
                Log.Information("Removed deploy folder: {Path}", fullPath);
                return new CleanupResult(true, $"Removed folder: {fullPath}", 1);
            }
            catch (IOException ex)
            {
                Log.Error(ex, "IO error removing deploy folder: {Path}", fullPath);
                return new CleanupResult(false, $"IO error removing folder: {ex.Message}");
            }
            catch (UnauthorizedAccessException ex)
            {
                Log.Error(ex, "Access denied removing deploy folder: {Path}", fullPath);
                return new CleanupResult(false, $"Access error removing folder: {ex.Message}");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Unexpected error removing deploy folder: {Path}", fullPath);
                return new CleanupResult(false, $"Unexpected error: {ex.Message}");
            }
        }, cancellationToken);
    }
}
