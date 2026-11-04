
using Microsoft.EntityFrameworkCore;

namespace CommonTool.Database;

public class DataContext(DbContextOptions<DataContext> options) : DbContext(options)
{
    // Define your DbSets here (example entities)
    // public DbSet<User> Users => Set<User>();
    // public DbSet<Post> Posts => Set<Post>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Automatically apply all IEntityTypeConfiguration implementations in this assembly
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DataContext).Assembly);
    }
}