using CommonTool.Database;
using CommonTool.Database.Entities;
using CommonTool.DependencyInjection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;

namespace CommonTool.Tests;

internal sealed class DatabaseTests
{
    [Test]
    public async Task DataContext_CreatedViaDiFactory_CanConnectToSqliteDatabase()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-db-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(tempDir, "nested", "test.db");

        try
        {
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            using var provider = services.BuildServiceProvider();
            var factory = provider.GetRequiredService<IDbContextFactory<DataContext>>();

            await using var context = await factory.CreateDbContextAsync();
            await context.Database.EnsureCreatedAsync();

            Assert.True(await context.Database.CanConnectAsync());
            Assert.True(File.Exists(dbPath));
            Assert.Equal("Microsoft.EntityFrameworkCore.Sqlite", context.Database.ProviderName);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void DatabaseFactory_ImplementsDesignTimeFactoryAndUsesLocalAppDataDefaultPath()
    {
        var factory = new DatabaseFactory();
        Assert.True(factory is IDesignTimeDbContextFactory<DataContext>);
        Assert.Contains("CommonTool", DatabaseFactory.DefaultDatabasePath);
        Assert.Contains("CommonTool.db", DatabaseFactory.DefaultDatabasePath);
    }

    [Test]
    public void PersistenceLayer_RemovesLegacyDbConnector()
    {
        var legacyType = typeof(DataContext).Assembly.GetType("CommonTool.Database.DbConnector");
        Assert.True(legacyType is null, "Legacy DbConnector should be removed in favor of EF Core DataContext.");
    }

    [Test]
    public async Task DatabaseInitializer_AppliesMigrationIdempotently_IncludingOnPreExistingEmptyDb()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-mig-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(tempDir, "test.db");

        try
        {
            Directory.CreateDirectory(tempDir);

            // Simulate a pre-existing legacy 0-table CommonTool.db
            await using (var rawConn = new SqliteConnection($"Data Source={dbPath}"))
            {
                await rawConn.OpenAsync();
            }

            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            using var provider = services.BuildServiceProvider();
            var initializer = provider.GetRequiredService<IDatabaseInitializer>();

            await initializer.InitializeAsync();
            await initializer.InitializeAsync();

            var factory = provider.GetRequiredService<IDbContextFactory<DataContext>>();
            await using var context = await factory.CreateDbContextAsync();

            var pendingMigrations = await context.Database.GetPendingMigrationsAsync();
            Assert.Equal(0, pendingMigrations.Count());
            Assert.Equal(0, await context.CommandDefinitions.CountAsync());
            Assert.Equal(0, await context.CommandHistory.CountAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task CommandDefinitions_RawSqliteInsert_ComputesNormalizedCommandTextAndEnforcesCaseInsensitiveUniqueness()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-raw-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(tempDir, "test.db");

        try
        {
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            using var provider = services.BuildServiceProvider();
            await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

            await using (var rawConn = new SqliteConnection($"Data Source={dbPath}"))
            {
                await rawConn.OpenAsync();
                await using var insertCmd = rawConn.CreateCommand();
                insertCmd.CommandText = "INSERT INTO CommandDefinitions (CommandText, ScreenKey) VALUES ('  clean,desktop  ', 'CleanDesktop');";
                await insertCmd.ExecuteNonQueryAsync();
            }

            var factory = provider.GetRequiredService<IDbContextFactory<DataContext>>();
            await using (var context = await factory.CreateDbContextAsync())
            {
                var def = await context.CommandDefinitions.SingleAsync();
                Assert.Equal("  clean,desktop  ", def.CommandText);
                Assert.Equal("CLEAN,DESKTOP", def.NormalizedCommandText);
                Assert.Equal("CleanDesktop", def.ScreenKey);
                Assert.True(def.IsEnabled);
                Assert.True(def.CreatedAtUtc != default, "Expected CreatedAtUtc default timestamp.");
                Assert.True(def.UpdatedAtUtc != default, "Expected UpdatedAtUtc default timestamp.");
            }

            bool uniqueViolated = false;
            await using (var rawConn = new SqliteConnection($"Data Source={dbPath}"))
            {
                await rawConn.OpenAsync();
                await using var dupCmd = rawConn.CreateCommand();
                dupCmd.CommandText = "INSERT INTO CommandDefinitions (CommandText, ScreenKey) VALUES ('CLEAN,DESKTOP', 'CleanDesktop');";
                try
                {
                    await dupCmd.ExecuteNonQueryAsync();
                }
                catch (SqliteException)
                {
                    uniqueViolated = true;
                }
            }

            Assert.True(uniqueViolated, "Expected unique constraint violation for duplicate normalized command.");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public async Task CommandHistory_PersistsEntriesWithDefaultTimestamp()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-hist-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(tempDir, "test.db");

        try
        {
            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            using var provider = services.BuildServiceProvider();
            await provider.GetRequiredService<IDatabaseInitializer>().InitializeAsync();

            var factory = provider.GetRequiredService<IDbContextFactory<DataContext>>();
            await using (var writeCtx = await factory.CreateDbContextAsync())
            {
                writeCtx.CommandHistory.Add(new CommandHistoryEntry
                {
                    RawInput = "BAD,CMD",
                    Succeeded = false,
                    ErrorMessage = "Unknown command 'BAD,CMD'."
                });
                await writeCtx.SaveChangesAsync();
            }

            await using (var readCtx = await factory.CreateDbContextAsync())
            {
                var entry = await readCtx.CommandHistory.SingleAsync();
                Assert.True(entry.Id > 0);
                Assert.Equal("BAD,CMD", entry.RawInput);
                Assert.Null(entry.ResolvedCommandText);
                Assert.False(entry.Succeeded);
                Assert.Equal("Unknown command 'BAD,CMD'.", entry.ErrorMessage);
                Assert.True(entry.ExecutedAtUtc != default, "Expected ExecutedAtUtc default timestamp.");
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    private sealed class CapturingSyncContext : SynchronizationContext
    {
        public int PostCount { get; private set; }

        public override void Post(SendOrPostCallback d, object? state)
        {
            PostCount++;
            d(state);
        }
    }

    private sealed class YieldingDbContextFactory(IDbContextFactory<DataContext> inner) : IDbContextFactory<DataContext>
    {
        public DataContext CreateDbContext() => inner.CreateDbContext();

        public async Task<DataContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            await Task.Delay(5, cancellationToken).ConfigureAwait(false);
            return await inner.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    [Test]
    public void DatabaseInitializer_UsesConfigureAwaitFalse_DoesNotPostBackToCapturedSyncContext()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"commontool-synctx-{Guid.NewGuid():N}");
        var dbPath = Path.Combine(tempDir, "test.db");

        var previous = SynchronizationContext.Current;
        var capturing = new CapturingSyncContext();
        try
        {
            SynchronizationContext.SetSynchronizationContext(capturing);

            var config = ServiceCollectionExtensions.BuildConfiguration(tempDir);
            var services = new ServiceCollection();
            services.AddCommonToolServices(config, dbPath);

            using var provider = services.BuildServiceProvider();
            var yieldingFactory = new YieldingDbContextFactory(provider.GetRequiredService<IDbContextFactory<DataContext>>());
            var initializer = new DatabaseInitializer(yieldingFactory);

            initializer.InitializeAsync().GetAwaiter().GetResult();

            Assert.Equal(0, capturing.PostCount);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
