using System;
using System.Threading.Tasks;
using CommonTool.Options;
using CommonTool.Services;
using CommonTool.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;

namespace CommonTool.ViewModels.Screens;

public sealed partial class CleanDesktopScreenViewModel : ScreenViewModelBase
{
    private readonly ICleanupService _cleanupService;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCleanupCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _desktopPath;

    [ObservableProperty]
    private string _statusMessage = "Ready to clean desktop .url shortcuts.";

    public CleanDesktopScreenViewModel(ICleanupService cleanupService, IOptions<CleanupOptions> options)
    {
        _cleanupService = cleanupService ?? throw new ArgumentNullException(nameof(cleanupService));
        ArgumentNullException.ThrowIfNull(options);
        _desktopPath = options.Value.GetEffectiveDesktopPath();
    }

    private bool CanRunCleanup() => !IsBusy && !IsShuttingDownOrCancelled;

    [RelayCommand(CanExecute = nameof(CanRunCleanup))]
    private Task RunCleanupAsync()
    {
        return RunTrackedOperationAsync(async token =>
        {
            IsBusy = true;
            StatusMessage = "Cleaning up desktop shortcuts...";

            try
            {
                var result = await _cleanupService.RemoveDesktopShortcutsAsync(token);
                StatusMessage = result.Message;
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Desktop shortcut cleanup cancelled.";
            }
            finally
            {
                IsBusy = false;
            }
        });
    }
}
