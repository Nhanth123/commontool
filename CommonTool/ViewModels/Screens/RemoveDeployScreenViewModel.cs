using System;
using System.Threading.Tasks;
using CommonTool.Options;
using CommonTool.Services;
using CommonTool.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;

namespace CommonTool.ViewModels.Screens;

public sealed partial class RemoveDeployScreenViewModel : ScreenViewModelBase
{
    private readonly ICleanupService _cleanupService;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestRemoveDeployFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmRemoveDeployFolderCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmRemoveDeployFolderCommand))]
    private bool _isConfirmingDeployDelete;

    [ObservableProperty]
    private string _deployFolderPath;

    [ObservableProperty]
    private string _statusMessage = "Ready.";

    public RemoveDeployScreenViewModel(ICleanupService cleanupService, IOptions<CleanupOptions> options)
    {
        _cleanupService = cleanupService ?? throw new ArgumentNullException(nameof(cleanupService));
        ArgumentNullException.ThrowIfNull(options);
        _deployFolderPath = options.Value.DeployFolderPath;
    }

    private bool CanRequestDelete() => !IsBusy && !IsShuttingDownOrCancelled;

    private bool CanConfirmDelete() => !IsBusy && IsConfirmingDeployDelete && !IsShuttingDownOrCancelled;

    [RelayCommand(CanExecute = nameof(CanRequestDelete))]
    private void RequestRemoveDeployFolder()
    {
        IsConfirmingDeployDelete = true;
        StatusMessage = string.IsNullOrWhiteSpace(DeployFolderPath)
            ? "Deploy folder path is not configured in appsettings.json."
            : $"Confirm permanent recursive deletion of '{DeployFolderPath}'?";
    }

    [RelayCommand(CanExecute = nameof(CanConfirmDelete))]
    private Task ConfirmRemoveDeployFolderAsync()
    {
        return RunTrackedOperationAsync(async token =>
        {
            IsConfirmingDeployDelete = false;
            IsBusy = true;
            StatusMessage = $"Removing folder '{DeployFolderPath}'...";

            try
            {
                var result = await _cleanupService.RemoveDeployFolderAsync(token);
                StatusMessage = result.Message;
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Deploy folder deletion cancelled.";
            }
            finally
            {
                IsBusy = false;
            }
        });
    }

    [RelayCommand]
    private void CancelRemoveDeployFolder()
    {
        IsConfirmingDeployDelete = false;
        StatusMessage = "Deploy folder deletion canceled.";
    }
}
