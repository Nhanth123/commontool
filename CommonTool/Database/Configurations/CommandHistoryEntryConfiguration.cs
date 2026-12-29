using CommonTool.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommonTool.Database.Configurations;

public sealed class CommandHistoryEntryConfiguration : IEntityTypeConfiguration<CommandHistoryEntry>
{
    public void Configure(EntityTypeBuilder<CommandHistoryEntry> builder)
    {
        builder.ToTable("CommandHistory");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .ValueGeneratedOnAdd();

        builder.Property(x => x.RawInput)
            .IsRequired()
            .HasMaxLength(256);

        builder.Property(x => x.ResolvedCommandText)
            .HasMaxLength(128);

        builder.Property(x => x.ResolvedScreenKey)
            .HasMaxLength(64);

        builder.Property(x => x.Succeeded)
            .IsRequired();

        builder.Property(x => x.ErrorMessage)
            .HasMaxLength(500);

        builder.Property(x => x.ExecutedAtUtc)
            .IsRequired()
            .HasDefaultValueSql("strftime('%Y-%m-%dT%H:%M:%fZ','now')");

        builder.HasIndex(x => x.ExecutedAtUtc)
            .HasDatabaseName("IX_CommandHistory_ExecutedAtUtc");
    }
}
