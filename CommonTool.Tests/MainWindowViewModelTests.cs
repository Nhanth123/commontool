using Avalonia.Controls;
using CommonTool.Database;
using CommonTool.DependencyInjection;
using CommonTool.Services;
using CommonTool.ViewModels;
using CommonTool.ViewModels.Screens;
using CommonTool.Views.Controls;
using CommonTool.Workspace;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace CommonTool.Tests;

internal sealed class MainWindowViewModelTests
{
    private sealed class WorkspaceFixture : IAsyncDisposable
    {
        private readonly string _tempDir;
        public ServiceProvider Provider { get; }
        public ICommandCatalogService Catalog { get; }
        public ICommandResolver Resolver { get; }
        public IWorkspaceTabManager TabManager { get; }
        public MainWindowViewModel ViewModel { get; }

        private WorkspaceFixture(string tempDir, ServiceProvider provider)
        {
            _tempDir = tempDir;
            Provider = provider;
            Catalog = provider.GetRequiredService<ICommandCatalogService>();
            Resolver = provider.GetRequiredService<ICommandResolver>();
            TabManager = provider.GetRequiredService<IWorkspaceTabManager>();
            ViewModel = provider.GetRequiredService<MainWindowViewModel>();
        }

        public static async Task<WorkspaceFixture> CreateAsync()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-mainvm-{Guid.NewGuid():N}");
            var dbPath = Path.Combine(tempDir, "test.db");

            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            var provider = services.BuildServiceProvider();
            await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

            var fixture = new WorkspaceFixture(tempDir, provider);
            await fixture.ViewModel.InitializeAsync();
            return fixture;
        }

        public async ValueTask DisposeAsync()
        {
            await ViewModel.ShutdownAsync();
            Provider.Dispose();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Test]
    public async Task ExecuteCommandAsync_ValidDbCommand_OpensTabClearsInputAndLogsHistory()
    {
        await using var fixture = await WorkspaceFixture.CreateAsync();
        await fixture.Catalog.CreateAsync(new CommandCatalogRequest("CLEAN,DESKTOP", ScreenKeys.CleanDesktop, null, "Clean desk", true));

        fixture.ViewModel.CommandInput = "clean,desktop";
        await fixture.ViewModel.ExecuteCommandCommand.ExecuteAsync(null);

        Assert.False(fixture.ViewModel.IsCommandError);
        Assert.Equal(string.Empty, fixture.ViewModel.CommandInput);
        Assert.Equal(1, fixture.ViewModel.OpenTabs.Count);
        Assert.True(fixture.ViewModel.HasOpenTabs);
        Assert.NotNull(fixture.ViewModel.ActiveTab);
        Assert.Equal("CLEAN,DESKTOP", fixture.ViewModel.ActiveTab!.Title);
        Assert.True(fixture.ViewModel.ActiveTab.ViewModel is CleanDesktopScreenViewModel);

        var history = await fixture.Resolver.GetRecentInputsAsync(10);
        Assert.Equal(1, history.Count);
        Assert.Equal("clean,desktop", history[0]);
    }

    [Test]
    public async Task ExecuteCommandAsync_DuplicateDbCommand_OpensSecondIndependentTab()
    {
        await using var fixture = await WorkspaceFixture.CreateAsync();
        await fixture.Catalog.CreateAsync(new CommandCatalogRequest("MQ,UPLOAD", ScreenKeys.UploadMessage, null, null, true));

        fixture.ViewModel.CommandInput = "MQ,UPLOAD";
        await fixture.ViewModel.ExecuteCommandCommand.ExecuteAsync(null);

        fixture.ViewModel.CommandInput = "MQ,UPLOAD";
        await fixture.ViewModel.ExecuteCommandCommand.ExecuteAsync(null);

        Assert.Equal(2, fixture.ViewModel.OpenTabs.Count);
        Assert.Equal("MQ,UPLOAD", fixture.ViewModel.OpenTabs[0].Title);
        Assert.Equal("MQ,UPLOAD (2)", fixture.ViewModel.OpenTabs[1].Title);
        Assert.False(ReferenceEquals(fixture.ViewModel.OpenTabs[0].ViewModel, fixture.ViewModel.OpenTabs[1].ViewModel));
    }

    [Test]
    public async Task ExecuteCommandAsync_UnknownCommand_DisplaysErrorMessageAndOpensNoTab()
    {
        await using var fixture = await WorkspaceFixture.CreateAsync();

        fixture.ViewModel.CommandInput = "NO,SUCH,SCREEN";
        await fixture.ViewModel.ExecuteCommandCommand.ExecuteAsync(null);

        Assert.True(fixture.ViewModel.IsCommandError);
        Assert.Contains("Unknown command", fixture.ViewModel.CommandFeedbackMessage);
        Assert.Equal(0, fixture.ViewModel.OpenTabs.Count);
        Assert.False(fixture.ViewModel.HasOpenTabs);
        Assert.Null(fixture.ViewModel.ActiveTab);
    }

    [Test]
    public async Task OpenScreenByKeyCommand_OpensSidebarScreenDirectlyEvenWhenDbTableIsEmpty()
    {
        await using var fixture = await WorkspaceFixture.CreateAsync();

        await fixture.ViewModel.OpenScreenByKeyCommand.ExecuteAsync(ScreenKeys.CommandCatalog);

        Assert.False(fixture.ViewModel.IsCommandError);
        Assert.Equal(1, fixture.ViewModel.OpenTabs.Count);
        Assert.Equal(ScreenKeys.CommandCatalog, fixture.ViewModel.ActiveTab!.ScreenKey);
        Assert.True(fixture.ViewModel.ActiveTab.ViewModel is CommandCatalogScreenViewModel);
    }

    [Test]
    public async Task HistoryUpAndDown_CyclesRecentCommandInputs()
    {
        await using var fixture = await WorkspaceFixture.CreateAsync();
        await fixture.Catalog.CreateAsync(new CommandCatalogRequest("CLEAN,DESKTOP", ScreenKeys.CleanDesktop, null, null, true));

        fixture.ViewModel.CommandInput = "FIRST,BAD";
        await fixture.ViewModel.ExecuteCommandCommand.ExecuteAsync(null);

        fixture.ViewModel.CommandInput = "CLEAN,DESKTOP";
        await fixture.ViewModel.ExecuteCommandCommand.ExecuteAsync(null);

        fixture.ViewModel.HistoryUpCommand.Execute(null);
        Assert.Equal("CLEAN,DESKTOP", fixture.ViewModel.CommandInput);

        fixture.ViewModel.HistoryUpCommand.Execute(null);
        Assert.Equal("FIRST,BAD", fixture.ViewModel.CommandInput);

        fixture.ViewModel.HistoryDownCommand.Execute(null);
        Assert.Equal("CLEAN,DESKTOP", fixture.ViewModel.CommandInput);

        fixture.ViewModel.HistoryDownCommand.Execute(null);
        Assert.Equal(string.Empty, fixture.ViewModel.CommandInput);
    }

    [Test]
    public async Task ShutdownAsync_ClosesAndDisposesAllOpenTabs()
    {
        await using var fixture = await WorkspaceFixture.CreateAsync();

        await fixture.ViewModel.OpenScreenByKeyCommand.ExecuteAsync(ScreenKeys.CleanDesktop);
        await fixture.ViewModel.OpenScreenByKeyCommand.ExecuteAsync(ScreenKeys.RemoveDeploy);

        var vm1 = fixture.ViewModel.OpenTabs[0].ViewModel;
        var vm2 = fixture.ViewModel.OpenTabs[1].ViewModel;

        await fixture.ViewModel.ShutdownAsync();

        Assert.Equal(0, fixture.ViewModel.OpenTabs.Count);
        Assert.False(fixture.ViewModel.HasOpenTabs);
        Assert.Null(fixture.ViewModel.ActiveTab);
        Assert.True(vm1.IsDisposed);
        Assert.True(vm2.IsDisposed);
    }

    private sealed class DummyScreenViewModel : ScreenViewModelBase;

    [Test]
    public async Task WorkspaceScreenHost_ClearsPreviousViewDataContextOnSwitchAndClose()
    {
        var services = new ServiceCollection();
        services.AddScoped<DummyScreenViewModel>();
        using var provider = services.BuildServiceProvider();

        var registry = new ScreenRegistry(
        [
            new ScreenDescriptor("Dummy", "Dummy", "Dummy screen", typeof(DummyScreenViewModel), () => new Control())
        ]);
        var manager = new WorkspaceTabManager(registry, provider.GetRequiredService<IServiceScopeFactory>());

        var session1 = (await manager.OpenScreenAsync("Dummy", "D1", "D1")).Session!;
        var session2 = (await manager.OpenScreenAsync("Dummy", "D2", "D2")).Session!;

        var host = new WorkspaceScreenHost
        {
            ActiveSession = session1
        };

        var view1 = host.Content as Control;
        Assert.NotNull(view1);
        Assert.Equal(session1.ViewModel, view1!.DataContext);

        host.ActiveSession = session2;
        var view2 = host.Content as Control;
        Assert.NotNull(view2);
        Assert.Null(view1.DataContext);
        Assert.Equal(session2.ViewModel, view2!.DataContext);

        host.ActiveSession = null;
        Assert.Null(view2.DataContext);
        Assert.Null(host.Content);

        await manager.ShutdownAllAsync();
    }

    [Test]
    public async Task ExecuteCommandAsync_WhenDatabaseFails_SetsErrorFeedbackInsteadOfThrowing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-mainerr-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(tempDir, "unmigrated.db");

        try
        {
            Directory.CreateDirectory(tempDir);
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            using var provider = services.BuildServiceProvider();
            var vm = provider.GetRequiredService<MainWindowViewModel>();

            vm.CommandInput = "CLEAN,DESKTOP";
            await vm.ExecuteCommandCommand.ExecuteAsync(null);

            Assert.True(vm.IsCommandError);
            Assert.Contains("Database error", vm.CommandFeedbackMessage);
            Assert.Equal(0, vm.OpenTabs.Count);
            await vm.ShutdownAsync();
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
