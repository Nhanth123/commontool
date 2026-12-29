
using CommonTool.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace CommonTool.Database;

public class DataContext(DbContextOptions<DataContext> options) : DbContext(options)
{
    public DbSet<CommandDefinition> CommandDefinitions => Set<CommandDefinition>();

    public DbSet<CommandHistoryEntry> CommandHistory => Set<CommandHistoryEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Automatically apply all IEntityTypeConfiguration implementations in this assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DataContext).Assembly);
    }
}