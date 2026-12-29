using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;

namespace CommonTool.Services;

public sealed class AvaloniaFilePickerService : IFilePickerService
{
    public async Task<string?> PickSingleFileAsync(string title, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;

        var storageProvider = desktop.MainWindow?.StorageProvider;
        if (storageProvider is null || !storageProvider.CanOpen)
            return null;

        var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = string.IsNullOrWhiteSpace(title) ? "Select File" : title,
            AllowMultiple = false
        });

        cancellationToken.ThrowIfCancellationRequested();
        return files.FirstOrDefault()?.TryGetLocalPath();
    }
}
