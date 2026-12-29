using CommonTool.DependencyInjection;
using CommonTool.Options;
using CommonTool.Services;
using CommonTool.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using MsOptions = Microsoft.Extensions.Options.Options;

namespace CommonTool.Tests;

internal sealed class MainWindowViewModelTests
{
    private sealed class FakeCleanupService : ICleanupService
    {
        public int DesktopCalls { get; private set; }
        public int DeployCalls { get; private set; }
        public CleanupResult NextDesktopResult { get; set; } = new(true, "Removed 3 shortcut(s).", 3);
        public CleanupResult NextDeployResult { get; set; } = new(true, "Removed deploy folder.", 1);

        public Task<CleanupResult> RemoveDesktopShortcutsAsync(CancellationToken cancellationToken = default)
        {
            DesktopCalls++;
            return Task.FromResult(NextDesktopResult);
        }

        public Task<CleanupResult> RemoveDeployFolderAsync(CancellationToken cancellationToken = default)
        {
            DeployCalls++;
            return Task.FromResult(NextDeployResult);
        }
    }

    [Test]
    public async Task CleanupDesktopCommand_UpdatesStatusMessageAndResetsBusyState()
    {
        var fakeService = new FakeCleanupService();
        var options = MsOptions.Create(new CleanupOptions { DeployFolderPath = @"C:\SacomDeploy" });
        var vm = new MainWindowViewModel(fakeService, options);

        await vm.CleanupDesktopCommand.ExecuteAsync(null);

        Assert.Equal(1, fakeService.DesktopCalls);
        Assert.False(vm.IsBusy);
        Assert.Equal("Removed 3 shortcut(s).", vm.StatusMessage);
    }

    [Test]
    public void RequestRemoveDeployFolder_EnablesConfirmationAndCancelClearsIt()
    {
        var fakeService = new FakeCleanupService();
        var options = MsOptions.Create(new CleanupOptions { DeployFolderPath = @"C:\SacomDeploy" });
        var vm = new MainWindowViewModel(fakeService, options);

        vm.RequestRemoveDeployFolderCommand.Execute(null);
        Assert.True(vm.IsConfirmingDeployDelete);
        Assert.Equal(@"C:\SacomDeploy", vm.DeployFolderPath);

        vm.CancelRemoveDeployFolderCommand.Execute(null);
        Assert.False(vm.IsConfirmingDeployDelete);
        Assert.Equal(0, fakeService.DeployCalls);
    }

    [Test]
    public async Task ConfirmRemoveDeployFolderCommand_InvokesServiceAndClearsConfirmation()
    {
        var fakeService = new FakeCleanupService();
        var options = MsOptions.Create(new CleanupOptions { DeployFolderPath = @"C:\SacomDeploy" });
        var vm = new MainWindowViewModel(fakeService, options);

        vm.RequestRemoveDeployFolderCommand.Execute(null);
        await vm.ConfirmRemoveDeployFolderCommand.ExecuteAsync(null);

        Assert.Equal(1, fakeService.DeployCalls);
        Assert.False(vm.IsConfirmingDeployDelete);
        Assert.False(vm.IsBusy);
        Assert.Equal("Removed deploy folder.", vm.StatusMessage);
    }

    [Test]
    public void AddCommonToolServices_ResolvesCleanupServiceAndMainWindowViewModel()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-vm-di-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);

        try
        {
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, Path.Combine(tempDir, "test.db"));

            using var provider = services.BuildServiceProvider();
            Assert.NotNull(provider.GetRequiredService<ICleanupService>());
            Assert.NotNull(provider.GetRequiredService<MainWindowViewModel>());
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
