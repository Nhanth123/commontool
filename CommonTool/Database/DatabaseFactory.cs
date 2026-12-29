using System;
using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CommonTool.Database;

public sealed class DatabaseFactory : IDesignTimeDbContextFactory<DataContext>
{
    public static string DefaultDatabaseDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CommonTool");

    public static string DefaultDatabasePath { get; } =
        Path.Combine(DefaultDatabaseDirectory, "CommonTool.db");

    public static string CreateConnectionString(string? databasePath = null)
    {
        var effectivePath = string.IsNullOrWhiteSpace(databasePath)
            ? DefaultDatabasePath
            : databasePath.Trim();

        var directory = Path.GetDirectoryName(effectivePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        return $"Data Source={effectivePath}";
    }

    public static DataContext CreateContext(string? databasePath = null)
    {
        var options = new DbContextOptionsBuilder<DataContext>()
            .UseSqlite(CreateConnectionString(databasePath))
            .Options;

        return new DataContext(options);
    }

    public DataContext CreateDbContext(string[] args) => CreateContext();
}
