using System;
using System.Threading.Tasks;
using CommonTool.Options;
using CommonTool.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace CommonTool.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly ICleanupService _cleanupService;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CleanupDesktopCommand))]
    [NotifyCanExecuteChangedFor(nameof(RequestRemoveDeployFolderCommand))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmRemoveDeployFolderCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _statusMessage = "Ready.";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmRemoveDeployFolderCommand))]
    private bool _isConfirmingDeployDelete;

    [ObservableProperty]
    private string _deployFolderPath;

    // Design-time constructor for Avalonia XAML previewer.
    public MainWindowViewModel()
        : this(new CleanupService(MsOptions.Create(new CleanupOptions())), MsOptions.Create(new CleanupOptions()))
    {
    }

    public MainWindowViewModel(ICleanupService cleanupService, IOptions<CleanupOptions> cleanupOptions)
    {
        _cleanupService = cleanupService ?? throw new ArgumentNullException(nameof(cleanupService));
        ArgumentNullException.ThrowIfNull(cleanupOptions);

        _deployFolderPath = cleanupOptions.Value.DeployFolderPath;
    }

    private bool CanRunAction() => !IsBusy;

    private bool CanConfirmDeployDelete() => !IsBusy && IsConfirmingDeployDelete;

    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private async Task CleanupDesktopAsync()
    {
        IsConfirmingDeployDelete = false;
        IsBusy = true;
        StatusMessage = "Cleaning up desktop shortcuts...";

        try
        {
            var result = await _cleanupService.RemoveDesktopShortcutsAsync();
            StatusMessage = result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRunAction))]
    private void RequestRemoveDeployFolder()
    {
        IsConfirmingDeployDelete = true;
        StatusMessage = string.IsNullOrWhiteSpace(DeployFolderPath)
            ? "Deploy folder path is not configured in appsettings.json."
            : $"Confirm permanent recursive deletion of '{DeployFolderPath}'?";
    }

    [RelayCommand(CanExecute = nameof(CanConfirmDeployDelete))]
    private async Task ConfirmRemoveDeployFolderAsync()
    {
        IsConfirmingDeployDelete = false;
        IsBusy = true;
        StatusMessage = $"Removing folder '{DeployFolderPath}'...";

        try
        {
            var result = await _cleanupService.RemoveDeployFolderAsync();
            StatusMessage = result.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelRemoveDeployFolder()
    {
        IsConfirmingDeployDelete = false;
        StatusMessage = "Deploy folder deletion canceled.";
    }
}
