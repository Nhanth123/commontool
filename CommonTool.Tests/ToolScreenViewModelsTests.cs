using CommonTool.Options;
using CommonTool.Services;
using CommonTool.ViewModels.Screens;
using CommonTool.Workspace;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace CommonTool.Tests;

internal sealed class ToolScreenViewModelsTests
{
    private sealed class FakeCleanupService : ICleanupService
    {
        public int DesktopCalls { get; private set; }
        public int DeployCalls { get; private set; }
        public CancellationToken LastDesktopToken { get; private set; }
        public CancellationToken LastDeployToken { get; private set; }
        public CleanupResult NextDesktopResult { get; set; } = new(true, "Removed 4 shortcut(s).", 4);
        public CleanupResult NextDeployResult { get; set; } = new(true, "Removed deploy folder.", 1);

        public Task<CleanupResult> RemoveDesktopShortcutsAsync(CancellationToken cancellationToken = default)
        {
            DesktopCalls++;
            LastDesktopToken = cancellationToken;
            return Task.FromResult(NextDesktopResult);
        }

        public Task<CleanupResult> RemoveDeployFolderAsync(CancellationToken cancellationToken = default)
        {
            DeployCalls++;
            LastDeployToken = cancellationToken;
            return Task.FromResult(NextDeployResult);
        }
    }

    private sealed class FakeFilePickerService(string? nextPath) : IFilePickerService
    {
        public Task<string?> PickSingleFileAsync(string title, CancellationToken cancellationToken = default)
            => Task.FromResult(nextPath);
    }

    private sealed class FakeMqUploadService(Func<MqUploadRequest, CancellationToken, Task<MqUploadResult>> handler)
        : IMqUploadService
    {
        public MqUploadRequest? LastRequest { get; private set; }
        public CancellationToken LastToken { get; private set; }

        public Task<MqUploadResult> UploadFileAsync(MqUploadRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            LastToken = cancellationToken;
            return handler(request, cancellationToken);
        }
    }

    [Test]
    public async Task CleanDesktopScreenViewModel_StartsIdleWithoutCallingService_AndRunsOnCommandWithLifetimeToken()
    {
        var fakeCleanup = new FakeCleanupService();
        var options = MsOptions.Create(new CleanupOptions { DesktopPath = @"C:\TestDesktop" });
        using var cts = new CancellationTokenSource();
        await using var vm = new CleanDesktopScreenViewModel(fakeCleanup, options);
        vm.AttachLifetimeToken(cts.Token);

        await vm.InitializeAsync(new ScreenOpenContext(Guid.NewGuid(), ScreenKeys.CleanDesktop, "CLEAN,DESKTOP", "CLEAN,DESKTOP"), cts.Token);

        Assert.Equal(0, fakeCleanup.DesktopCalls);
        Assert.Equal(@"C:\TestDesktop", vm.DesktopPath);
        Assert.False(vm.IsBusy);

        await vm.RunCleanupCommand.ExecuteAsync(null);

        Assert.Equal(1, fakeCleanup.DesktopCalls);
        Assert.Equal(cts.Token, fakeCleanup.LastDesktopToken);
        Assert.False(vm.IsBusy);
        Assert.Equal("Removed 4 shortcut(s).", vm.StatusMessage);
    }

    [Test]
    public async Task RemoveDeployScreenViewModel_RequiresConfirmation_CancelResets_ConfirmInvokesServiceWithLifetimeToken()
    {
        var fakeCleanup = new FakeCleanupService();
        var options = MsOptions.Create(new CleanupOptions { DeployFolderPath = @"C:\Deploy" });
        using var cts = new CancellationTokenSource();
        await using var vm = new RemoveDeployScreenViewModel(fakeCleanup, options);
        vm.AttachLifetimeToken(cts.Token);

        await vm.InitializeAsync(new ScreenOpenContext(Guid.NewGuid(), ScreenKeys.RemoveDeploy, "DEPLOY,DEL", "DEPLOY,DEL"), cts.Token);

        Assert.Equal(@"C:\Deploy", vm.DeployFolderPath);
        Assert.False(vm.IsConfirmingDeployDelete);

        vm.RequestRemoveDeployFolderCommand.Execute(null);
        Assert.True(vm.IsConfirmingDeployDelete);

        vm.CancelRemoveDeployFolderCommand.Execute(null);
        Assert.False(vm.IsConfirmingDeployDelete);
        Assert.Equal(0, fakeCleanup.DeployCalls);

        vm.RequestRemoveDeployFolderCommand.Execute(null);
        await vm.ConfirmRemoveDeployFolderCommand.ExecuteAsync(null);

        Assert.Equal(1, fakeCleanup.DeployCalls);
        Assert.Equal(cts.Token, fakeCleanup.LastDeployToken);
        Assert.False(vm.IsConfirmingDeployDelete);
        Assert.False(vm.IsBusy);
        Assert.Equal("Removed deploy folder.", vm.StatusMessage);
    }

    [Test]
    public async Task UploadMessageScreenViewModel_PreFillsQueueSettingsFromOptions_AllowsPerTabOverride_AndUploadsSelectedFile()
    {
        var options = MsOptions.Create(new IbmMqOptions
        {
            HostName = "mq.local",
            Port = 1414,
            Channel = "DEV.SVRCONN",
            QueueManagerName = "QM_DEFAULT",
            QueueName = "Q_DEFAULT",
            UserId = "u1",
            Password = "secret-password"
        });

        var fakeMq = new FakeMqUploadService((req, _) =>
            Task.FromResult(new MqUploadResult(true, $"Sent 2 messages to {req.QueueName}.", 2)));
        var fakePicker = new FakeFilePickerService(@"C:\tmp\messages.txt");
        using var cts = new CancellationTokenSource();
        await using var vm = new UploadMessageScreenViewModel(fakeMq, options, fakePicker);
        vm.AttachLifetimeToken(cts.Token);

        await vm.InitializeAsync(new ScreenOpenContext(Guid.NewGuid(), ScreenKeys.UploadMessage, "MQ,UP", "MQ,UP"), cts.Token);

        Assert.Equal("QM_DEFAULT", vm.QueueManagerName);
        Assert.Equal("Q_DEFAULT", vm.QueueName);
        Assert.Contains("mq.local", vm.HostDisplay);
        Assert.False(vm.HostDisplay.Contains("secret-password", StringComparison.Ordinal));

        vm.QueueManagerName = "QM_TAB2";
        vm.QueueName = "Q_TAB2";

        await vm.BrowseFileCommand.ExecuteAsync(null);
        Assert.Equal(@"C:\tmp\messages.txt", vm.FilePath);

        await vm.UploadCommand.ExecuteAsync(null);

        Assert.NotNull(fakeMq.LastRequest);
        Assert.Equal(@"C:\tmp\messages.txt", fakeMq.LastRequest!.FilePath);
        Assert.Equal("QM_TAB2", fakeMq.LastRequest.QueueManagerName);
        Assert.Equal("Q_TAB2", fakeMq.LastRequest.QueueName);
        Assert.Equal(cts.Token, fakeMq.LastToken);
        Assert.False(vm.IsBusy);
        Assert.Contains("Q_TAB2", vm.StatusMessage);
    }

    [Test]
    public async Task UploadMessageScreenViewModel_HandlesCancellationCleanlyWithoutUnhandledException()
    {
        var options = MsOptions.Create(new IbmMqOptions
        {
            HostName = "mq.local",
            Port = 1414,
            Channel = "DEV.SVRCONN",
            QueueManagerName = "QM1",
            QueueName = "Q1"
        });

        using var cts = new CancellationTokenSource();
        var fakeMq = new FakeMqUploadService(async (_, token) =>
        {
            cts.Cancel();
            token.ThrowIfCancellationRequested();
            await Task.CompletedTask;
            return new MqUploadResult(true, "Never", 0);
        });

        await using var vm = new UploadMessageScreenViewModel(fakeMq, options, new FakeFilePickerService(null));
        vm.AttachLifetimeToken(cts.Token);
        vm.FilePath = @"C:\tmp\messages.txt";

        await vm.UploadCommand.ExecuteAsync(null);

        Assert.False(vm.IsBusy);
        Assert.Contains("cancelled", vm.StatusMessage.ToLowerInvariant());
    }

    [Test]
    public async Task UploadMessageScreenViewModel_ShutdownAsync_AwaitsInFlightUploadCleanupBeforeReturning()
    {
        var options = MsOptions.Create(new IbmMqOptions
        {
            HostName = "mq.local",
            Port = 1414,
            Channel = "DEV.SVRCONN",
            QueueManagerName = "QM1",
            QueueName = "Q1"
        });

        using var cts = new CancellationTokenSource();
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupCompleted = false;

        var fakeMq = new FakeMqUploadService(async (_, token) =>
        {
            started.TrySetResult(true);
            try
            {
                await Task.Delay(Timeout.Infinite, token);
            }
            finally
            {
                await Task.Delay(50);
                cleanupCompleted = true;
            }

            return new MqUploadResult(true, "Done", 0);
        });

        await using var vm = new UploadMessageScreenViewModel(fakeMq, options, new FakeFilePickerService(null));
        vm.AttachLifetimeToken(cts.Token);
        vm.FilePath = @"C:\tmp\messages.txt";

        var uploadTask = vm.UploadCommand.ExecuteAsync(null);
        await started.Task;

        cts.Cancel();
        await vm.ShutdownAsync();

        Assert.True(cleanupCompleted, "ShutdownAsync must await in-flight operation cleanup before returning.");
        await uploadTask;
    }

    [Test]
    public async Task UploadMessageScreenViewModel_CancelledMidUpload_DisplaysPartialSentCount()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"commontool-mq-cancel-{Guid.NewGuid():N}.txt");
        File.WriteAllText(tempFile, "msg-1\nmsg-2\nmsg-3\n");

        try
        {
            var options = MsOptions.Create(new IbmMqOptions
            {
                HostName = "mq.local",
                Port = 1414,
                Channel = "DEV.SVRCONN",
                QueueManagerName = "QM1",
                QueueName = "Q1"
            });

            using var cts = new CancellationTokenSource();
            var mqService = new MqUploadService(
                options,
                (_, _, _) => new CancellingFakeSession(() => cts.Cancel()));

            await using var vm = new UploadMessageScreenViewModel(mqService, options, new FakeFilePickerService(null));
            vm.AttachLifetimeToken(cts.Token);
            vm.FilePath = tempFile;

            await vm.UploadCommand.ExecuteAsync(null);

            Assert.False(vm.IsBusy);
            Assert.Contains("1 message(s)", vm.StatusMessage);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    private sealed class CancellingFakeSession(Action onPut) : IMqQueueSession
    {
        public void PutString(string message) => onPut();
        public void Close() { }
        public void Disconnect() { }
    }
}
