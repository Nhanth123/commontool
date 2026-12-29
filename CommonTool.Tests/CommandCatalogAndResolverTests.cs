using Avalonia.Controls;
using CommonTool.Database;
using CommonTool.Database.Entities;
using CommonTool.DependencyInjection;
using CommonTool.Services;
using CommonTool.Workspace;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CommonTool.Tests;

internal sealed class CommandCatalogAndResolverTests
{
    private sealed class TempDbFixture : IAsyncDisposable
    {
        private readonly string _tempDir;
        public ServiceProvider Provider { get; }
        public IDbContextFactory<DataContext> DbFactory { get; }
        public IScreenRegistry ScreenRegistry { get; }

        private TempDbFixture(string tempDir, ServiceProvider provider, IScreenRegistry registry)
        {
            _tempDir = tempDir;
            Provider = provider;
            DbFactory = provider.GetRequiredService<IDbContextFactory<DataContext>>();
            ScreenRegistry = registry;
        }

        public static async Task<TempDbFixture> CreateAsync()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-cat-{Guid.NewGuid():N}");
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
                new ScreenDescriptor(ScreenKeys.UploadMessage, "Upload Message", "Upload MQ message", typeof(object), () => new Control()),
                new ScreenDescriptor(ScreenKeys.CommandCatalog, "Command Catalog", "Manage commands", typeof(object), () => new Control())
            ]);

            return new TempDbFixture(tempDir, provider, registry);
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

    [Test]
    public void ScreenRegistry_LookupIsCaseInsensitive_AndRejectsDuplicateScreenKeys()
    {
        var registry = new ScreenRegistry(
        [
            new ScreenDescriptor(ScreenKeys.RemoveDeploy, "Remove Deploy", "Desc", typeof(object), () => new Control()),
            new ScreenDescriptor(ScreenKeys.CleanDesktop, "Clean Desktop", "Desc", typeof(object), () => new Control())
        ]);

        Assert.True(registry.TryGet("cleandesktop", out var found));
        Assert.NotNull(found);
        Assert.Equal(ScreenKeys.CleanDesktop, found!.ScreenKey);
        Assert.False(registry.TryGet("MissingScreen", out _));

        var ordered = registry.GetAll();
        Assert.Equal(2, ordered.Count);
        Assert.Equal(ScreenKeys.CleanDesktop, ordered[0].ScreenKey);
        Assert.Equal(ScreenKeys.RemoveDeploy, ordered[1].ScreenKey);

        bool threw = false;
        try
        {
            _ = new ScreenRegistry(
            [
                new ScreenDescriptor("CleanDesktop", "A", "Desc", typeof(object), () => new Control()),
                new ScreenDescriptor("cleandesktop", "B", "Desc", typeof(object), () => new Control())
            ]);
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }

        Assert.True(threw, "Expected duplicate ScreenKey registration to throw InvalidOperationException.");
    }

    [Test]
    public async Task CommandResolver_ValidCommand_ResolvesCaseInsensitivelyAndTrimsWhitespace()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var catalog = new CommandCatalogService(fixture.DbFactory, fixture.ScreenRegistry);
        var create = await catalog.CreateAsync(new CommandCatalogRequest("CLEAN,DESKTOP", ScreenKeys.CleanDesktop, null, "Desc", true));
        Assert.True(create.Success);

        var resolver = new CommandResolver(fixture.DbFactory, fixture.ScreenRegistry);
        var resolved = await resolver.ResolveAsync("   clean,desktop   ");

        Assert.Equal(CommandResolutionStatus.Resolved, resolved.Status);
        Assert.Equal("CLEAN,DESKTOP", resolved.CommandText);
        Assert.Equal(ScreenKeys.CleanDesktop, resolved.ScreenKey);
        Assert.Equal("CLEAN,DESKTOP", resolved.DisplayTitle);
        Assert.Null(resolved.ErrorMessage);
    }

    [Test]
    public async Task CommandResolver_UnknownCommand_ReturnsUnknownStatusWithFriendlyMessage()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var resolver = new CommandResolver(fixture.DbFactory, fixture.ScreenRegistry);

        var result = await resolver.ResolveAsync("NO,SUCH,CMD");

        Assert.Equal(CommandResolutionStatus.UnknownCommand, result.Status);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("Unknown command", result.ErrorMessage!);
    }

    [Test]
    public async Task CommandResolver_DisabledCommand_ReturnsDisabledStatus()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var catalog = new CommandCatalogService(fixture.DbFactory, fixture.ScreenRegistry);
        var create = await catalog.CreateAsync(new CommandCatalogRequest("DEPLOY,DEL", ScreenKeys.RemoveDeploy, null, null, false));
        Assert.True(create.Success);

        var resolver = new CommandResolver(fixture.DbFactory, fixture.ScreenRegistry);
        var result = await resolver.ResolveAsync("deploy,del");

        Assert.Equal(CommandResolutionStatus.DisabledCommand, result.Status);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("disabled", result.ErrorMessage!);
    }

    [Test]
    public async Task CommandResolver_UnregisteredScreenKey_ReturnsUnregisteredStatus()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        await using (var db = await fixture.DbFactory.CreateDbContextAsync())
        {
            db.CommandDefinitions.Add(new CommandDefinition
            {
                CommandText = "GHOST,SCREEN",
                ScreenKey = "NonExistentScreen",
                IsEnabled = true
            });
            await db.SaveChangesAsync();
        }

        var resolver = new CommandResolver(fixture.DbFactory, fixture.ScreenRegistry);
        var result = await resolver.ResolveAsync("ghost,screen");

        Assert.Equal(CommandResolutionStatus.UnregisteredScreen, result.Status);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("unknown screen", result.ErrorMessage!);
    }

    [Test]
    public async Task CommandResolver_EmptyInput_ReturnsEmptyInputStatus()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var resolver = new CommandResolver(fixture.DbFactory, fixture.ScreenRegistry);

        var result = await resolver.ResolveAsync("   ");

        Assert.Equal(CommandResolutionStatus.EmptyInput, result.Status);
        Assert.Null(result.ErrorMessage);
    }

    [Test]
    public async Task CommandResolver_RecordHistoryAndGetRecentInputs_ReturnsMostRecentFirst()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var resolver = new CommandResolver(fixture.DbFactory, fixture.ScreenRegistry);

        await resolver.RecordHistoryAsync("FIRST,CMD", "FIRST,CMD", ScreenKeys.CleanDesktop, true, null);
        await resolver.RecordHistoryAsync("BAD,CMD", null, null, false, "Unknown command 'BAD,CMD'.");
        await resolver.RecordHistoryAsync("SECOND,CMD", "SECOND,CMD", ScreenKeys.UploadMessage, true, null);

        var recent = await resolver.GetRecentInputsAsync(10);
        Assert.Equal(3, recent.Count);
        Assert.Equal("SECOND,CMD", recent[0]);
        Assert.Equal("BAD,CMD", recent[1]);
        Assert.Equal("FIRST,CMD", recent[2]);
    }

    [Test]
    public async Task CommandCatalogService_CreateUpdateToggleDelete_PersistsAndValidates()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var catalog = new CommandCatalogService(fixture.DbFactory, fixture.ScreenRegistry);

        var created = await catalog.CreateAsync(new CommandCatalogRequest("  mq,up  ", "uploadmessage", "MQ Up", "Upload file", true));
        Assert.True(created.Success);
        Assert.NotNull(created.Definition);
        Assert.Equal("mq,up", created.Definition!.CommandText);
        Assert.Equal("MQ,UP", created.Definition.NormalizedCommandText);
        Assert.Equal(ScreenKeys.UploadMessage, created.Definition.ScreenKey);

        var updated = await catalog.UpdateAsync(created.Definition.Id, new CommandCatalogRequest("MQ,UPLOAD", ScreenKeys.UploadMessage, "MQ Upload", "Updated desc", true));
        Assert.True(updated.Success);
        Assert.Equal("MQ,UPLOAD", updated.Definition!.CommandText);
        Assert.Equal("Updated desc", updated.Definition.Description);

        var toggled = await catalog.SetEnabledAsync(created.Definition.Id, false);
        Assert.True(toggled.Success);
        Assert.False(toggled.Definition!.IsEnabled);

        var all = await catalog.GetAllAsync();
        Assert.Equal(1, all.Count);
        Assert.False(all[0].IsEnabled);

        var deleted = await catalog.DeleteAsync(created.Definition.Id);
        Assert.True(deleted.Success);
        Assert.Equal(0, (await catalog.GetAllAsync()).Count);
    }

    [Test]
    public async Task CommandCatalogService_UpdateOwnRowWithSameNormalizedCommand_Succeeds_WhileCollidingWithOtherRowFailsCleanly()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var catalog = new CommandCatalogService(fixture.DbFactory, fixture.ScreenRegistry);

        var first = await catalog.CreateAsync(new CommandCatalogRequest("CLEAN,DESKTOP", ScreenKeys.CleanDesktop, null, "v1", true));
        var second = await catalog.CreateAsync(new CommandCatalogRequest("DEPLOY,DEL", ScreenKeys.RemoveDeploy, null, "v1", true));
        Assert.True(first.Success);
        Assert.True(second.Success);

        // Editing own row's casing & description must succeed without false self-collision
        var selfEdit = await catalog.UpdateAsync(
            first.Definition!.Id,
            new CommandCatalogRequest("clean,desktop", ScreenKeys.CleanDesktop, "Clean Desk", "v2", true));
        Assert.True(selfEdit.Success, selfEdit.Message);
        Assert.Equal("v2", selfEdit.Definition!.Description);

        // Renaming second row to collide with first row's normalized command must fail cleanly
        var collision = await catalog.UpdateAsync(
            second.Definition!.Id,
            new CommandCatalogRequest("  CLEAN,DESKTOP ", ScreenKeys.RemoveDeploy, null, null, true));
        Assert.False(collision.Success);
        Assert.Contains("already exists", collision.Message);
    }

    [Test]
    public async Task CommandCatalogService_RejectsBlankCommandTextAndUnregisteredScreenKey()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var catalog = new CommandCatalogService(fixture.DbFactory, fixture.ScreenRegistry);

        var blank = await catalog.CreateAsync(new CommandCatalogRequest("   ", ScreenKeys.CleanDesktop, null, null, true));
        Assert.False(blank.Success);

        var badScreen = await catalog.CreateAsync(new CommandCatalogRequest("GOOD,CMD", "UnknownKey", null, null, true));
        Assert.False(badScreen.Success);

        Assert.Equal(0, (await catalog.GetAllAsync()).Count);
    }

    [Test]
    public async Task CommandCatalogService_ReadOnlyOrBrokenDb_ReportsDatabaseErrorInsteadOfDuplicateCommand()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-dberr-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(tempDir, "unmigrated.db");

        try
        {
            Directory.CreateDirectory(tempDir);
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            using var provider = services.BuildServiceProvider();
            // Intentionally skip migrations so table does not exist (non-unique DbUpdateException / SqliteException)
            var catalog = provider.GetRequiredService<ICommandCatalogService>();

            var result = await catalog.CreateAsync(new CommandCatalogRequest("CLEAN,DESKTOP", ScreenKeys.CleanDesktop, null, null, true));

            Assert.False(result.Success);
            Assert.False(result.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase),
                $"Expected database error instead of duplicate message, got: {result.Message}");
            Assert.Contains("Database error", result.Message);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task CommandResolver_AndCatalog_MatchSqliteAsciiNormalizationForNonAsciiAndRejectControlChars()
    {
        await using var fixture = await TempDbFixture.CreateAsync();
        var catalog = new CommandCatalogService(fixture.DbFactory, fixture.ScreenRegistry);
        var resolver = new CommandResolver(fixture.DbFactory, fixture.ScreenRegistry);

        var tabResult = await catalog.CreateAsync(new CommandCatalogRequest("CLEAN\tDESKTOP", ScreenKeys.CleanDesktop, null, null, true));
        Assert.False(tabResult.Success);

        var created = await catalog.CreateAsync(new CommandCatalogRequest("café,edit", ScreenKeys.CleanDesktop, null, null, true));
        Assert.True(created.Success, created.Message);

        var resolved = await resolver.ResolveAsync("  CAFé,EDIT  ");
        Assert.Equal(CommandResolutionStatus.Resolved, resolved.Status);
        Assert.Equal(ScreenKeys.CleanDesktop, resolved.ScreenKey);
    }
}
