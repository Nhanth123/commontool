using CommonTool.Database;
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
}
