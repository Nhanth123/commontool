using System;
using System.Threading.Tasks;
using CommonTool.Options;
using CommonTool.Services;
using CommonTool.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Options;

namespace CommonTool.ViewModels.Screens;

public sealed partial class UploadMessageScreenViewModel : ScreenViewModelBase
{
    private readonly IMqUploadService _mqUploadService;
    private readonly IFilePickerService _filePickerService;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BrowseFileCommand))]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    private bool _isBusy;

    [ObservableProperty]
    private string _hostDisplay;

    [ObservableProperty]
    private string _queueManagerName;

    [ObservableProperty]
    private string _queueName;

    [ObservableProperty]
    private string _filePath = string.Empty;

    [ObservableProperty]
    private string _statusMessage = "Select a message file and verify target queue settings.";

    public UploadMessageScreenViewModel(
        IMqUploadService mqUploadService,
        IOptions<IbmMqOptions> options,
        IFilePickerService filePickerService)
    {
        _mqUploadService = mqUploadService ?? throw new ArgumentNullException(nameof(mqUploadService));
        _filePickerService = filePickerService ?? throw new ArgumentNullException(nameof(filePickerService));
        ArgumentNullException.ThrowIfNull(options);

        var mq = options.Value;
        _queueManagerName = mq.QueueManagerName ?? string.Empty;
        _queueName = mq.QueueName ?? string.Empty;
        _hostDisplay = FormatHostDisplay(mq);
    }

    private bool CanInteract() => !IsBusy && !IsShuttingDownOrCancelled;

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private Task BrowseFileAsync()
    {
        return RunTrackedOperationAsync(async token =>
        {
            try
            {
                var picked = await _filePickerService.PickSingleFileAsync("Select MQ Message File", token);
                if (!string.IsNullOrWhiteSpace(picked))
                {
                    FilePath = picked;
                    StatusMessage = $"Selected file: {picked}";
                }
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "File selection cancelled.";
            }
        });
    }

    [RelayCommand(CanExecute = nameof(CanInteract))]
    private Task UploadAsync()
    {
        return RunTrackedOperationAsync(async token =>
        {
            IsBusy = true;
            StatusMessage = $"Uploading messages to '{QueueName}'...";

            try
            {
                var request = new MqUploadRequest(FilePath, QueueManagerName, QueueName);
                var result = await _mqUploadService.UploadFileAsync(request, token);
                StatusMessage = result.Message;
            }
            catch (MqUploadCancelledException ex)
            {
                StatusMessage = ex.SentCount > 0
                    ? $"MQ upload cancelled after {ex.SentCount} message(s) sent."
                    : "MQ upload cancelled.";
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "MQ upload cancelled.";
            }
            finally
            {
                IsBusy = false;
            }
        });
    }

    private static string FormatHostDisplay(IbmMqOptions options)
    {
        var host = options.HostName?.Trim();
        var channel = options.Channel?.Trim();

        if (string.IsNullOrWhiteSpace(host))
            return "Not configured (check IbmMq in appsettings.json)";

        var channelPart = string.IsNullOrWhiteSpace(channel) ? "(no channel)" : channel;
        var authPart = string.IsNullOrWhiteSpace(options.UserId) ? "no auth" : $"user: {options.UserId.Trim()}";
        return $"{host}:{options.Port} / {channelPart} ({authPart})";
    }
}
