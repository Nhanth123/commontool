using Avalonia.Controls;
using CommonTool.Database;
using CommonTool.DependencyInjection;
using CommonTool.Services;
using CommonTool.ViewModels.Screens;
using CommonTool.Workspace;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommonTool.Tests;

internal sealed class CommandCatalogScreenViewModelTests
{
    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string _tempDir;
        public ServiceProvider Provider { get; }
        public IScreenRegistry Registry { get; }
        public ICommandCatalogService CatalogService { get; }

        private Fixture(string tempDir, ServiceProvider provider, IScreenRegistry registry, ICommandCatalogService catalogService)
        {
            _tempDir = tempDir;
            Provider = provider;
            Registry = registry;
            CatalogService = catalogService;
        }

        public static async Task<Fixture> CreateAsync()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-catvm-{Guid.NewGuid():N}");
            var dbPath = Path.Combine(tempDir, "test.db");

            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            var provider = services.BuildServiceProvider();
            await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

            var registry = new ScreenRegistry(
            [
                new ScreenDescriptor(ScreenKeys.CleanDesktop, "Clean Desktop", "Clean desktop shortcuts", typeof(object), () => new Control()),
                new ScreenDescriptor(ScreenKeys.RemoveDeploy, "Remove Deploy", "Remove deploy folder", typeof(object), () => new Control()),
                new ScreenDescriptor(ScreenKeys.UploadMessage, "Upload Message", "Upload MQ messages", typeof(object), () => new Control()),
                new ScreenDescriptor(ScreenKeys.CommandCatalog, "Command Catalog", "Manage command catalog", typeof(object), () => new Control())
            ]);

            var catalogService = new CommandCatalogService(provider.GetRequiredService<IDbContextFactory<DataContext>>(), registry);
            return new Fixture(tempDir, provider, registry, catalogService);
        }

        public ValueTask DisposeAsync()
        {
            Provider.Dispose();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(_tempDir))
                Directory.Delete(_tempDir, recursive: true);

            return ValueTask.CompletedTask;
        }
    }

    private static async Task<CommandCatalogScreenViewModel> CreateInitializedVmAsync(Fixture fixture)
    {
        var vm = new CommandCatalogScreenViewModel(fixture.CatalogService, fixture.Registry);
        vm.AttachLifetimeToken(CancellationToken.None);
        await vm.InitializeAsync(new ScreenOpenContext(Guid.NewGuid(), ScreenKeys.CommandCatalog, ScreenKeys.CommandCatalog, "Command Catalog"), CancellationToken.None);
        return vm;
    }

    [Test]
    public async Task InitializeAsync_LoadsRegisteredScreensAndExistingCommandDefinitions()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CatalogService.CreateAsync(new CommandCatalogRequest("CLEAN,DESKTOP", ScreenKeys.CleanDesktop, "Clean Desk", "Desc", true));

        await using var vm = await CreateInitializedVmAsync(fixture);

        Assert.Equal(4, vm.AvailableScreens.Count);
        Assert.Equal(1, vm.Commands.Count);
        Assert.Equal("CLEAN,DESKTOP", vm.Commands[0].CommandText);
        Assert.False(string.IsNullOrWhiteSpace(vm.SelectedScreenKey));
    }

    [Test]
    public async Task SaveCommand_CreatesNewCommandAndReloadsList()
    {
        await using var fixture = await Fixture.CreateAsync();
        await using var vm = await CreateInitializedVmAsync(fixture);

        vm.CommandTextInput = "MQ,UPLOAD";
        vm.SelectedScreenKey = ScreenKeys.UploadMessage;
        vm.DisplayTitleInput = "MQ Upload";
        vm.DescriptionInput = "Upload file to queue";
        vm.IsEnabledInput = true;

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsError);
        Assert.Equal(1, vm.Commands.Count);
        Assert.Equal("MQ,UPLOAD", vm.Commands[0].CommandText);
        Assert.Equal(ScreenKeys.UploadMessage, vm.Commands[0].ScreenKey);
    }

    [Test]
    public async Task SelectCommandAndSave_UpdatesExistingCommandWithoutSelfCollision()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CatalogService.CreateAsync(new CommandCatalogRequest("CLEAN,DESKTOP", ScreenKeys.CleanDesktop, "Old Title", "Old Desc", true));

        await using var vm = await CreateInitializedVmAsync(fixture);
        vm.SelectedCommand = vm.Commands[0];

        Assert.True(vm.IsEditing);
        Assert.Equal("CLEAN,DESKTOP", vm.CommandTextInput);

        vm.CommandTextInput = "clean,desktop";
        vm.DisplayTitleInput = "New Title";
        vm.DescriptionInput = "New Desc";

        await vm.SaveCommand.ExecuteAsync(null);

        Assert.False(vm.IsError, vm.StatusMessage);
        Assert.Equal(1, vm.Commands.Count);
        Assert.Equal("New Title", vm.Commands[0].DisplayTitle);
        Assert.Equal("New Desc", vm.Commands[0].Description);
    }

    [Test]
    public async Task ToggleEnabledCommand_FlipsEnabledStateInDatabase()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CatalogService.CreateAsync(new CommandCatalogRequest("DEPLOY,DEL", ScreenKeys.RemoveDeploy, null, null, true));

        await using var vm = await CreateInitializedVmAsync(fixture);
        vm.SelectedCommand = vm.Commands[0];

        await vm.ToggleEnabledCommand.ExecuteAsync(null);

        Assert.False(vm.IsError);
        Assert.Equal(1, vm.Commands.Count);
        Assert.False(vm.Commands[0].IsEnabled);

        var reloaded = await fixture.CatalogService.GetAllAsync();
        Assert.False(reloaded[0].IsEnabled);
    }

    [Test]
    public async Task DeleteSelectedCommand_RemovesRowAndClearsSelection()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CatalogService.CreateAsync(new CommandCatalogRequest("DEPLOY,DEL", ScreenKeys.RemoveDeploy, null, null, true));

        await using var vm = await CreateInitializedVmAsync(fixture);
        vm.SelectedCommand = vm.Commands[0];

        await vm.DeleteSelectedCommand.ExecuteAsync(null);

        Assert.False(vm.IsError);
        Assert.Equal(0, vm.Commands.Count);
        Assert.Null(vm.SelectedCommand);
        Assert.False(vm.IsEditing);
    }

    [Test]
    public async Task SaveCommand_DuplicateOrInvalidInput_SetsIsErrorTrueWithMessage()
    {
        await using var fixture = await Fixture.CreateAsync();
        await fixture.CatalogService.CreateAsync(new CommandCatalogRequest("CLEAN,DESKTOP", ScreenKeys.CleanDesktop, null, null, true));

        await using var vm = await CreateInitializedVmAsync(fixture);

        vm.NewCommandCommand.Execute(null);
        vm.CommandTextInput = "   ";
        vm.SelectedScreenKey = ScreenKeys.CleanDesktop;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(vm.IsError);
        Assert.False(string.IsNullOrWhiteSpace(vm.StatusMessage));

        vm.CommandTextInput = "clean,desktop";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(vm.IsError);
        Assert.Contains("already exists", vm.StatusMessage);
    }

    [Test]
    public async Task RefreshCommand_WhenDatabaseFails_SetsIsErrorInsteadOfThrowing()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-catvm-err-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(tempDir, "unmigrated.db");

        try
        {
            Directory.CreateDirectory(tempDir);
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            using var provider = services.BuildServiceProvider();
            var catalogService = provider.GetRequiredService<ICommandCatalogService>();
            var registry = provider.GetRequiredService<IScreenRegistry>();

            await using var vm = new CommandCatalogScreenViewModel(catalogService, registry);
            vm.AttachLifetimeToken(CancellationToken.None);

            await vm.RefreshCommand.ExecuteAsync(null);

            Assert.True(vm.IsError);
            Assert.Contains("Database error", vm.StatusMessage);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
