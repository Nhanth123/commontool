using CommonTool.Database.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CommonTool.Database.Configurations;

public sealed class CommandDefinitionConfiguration : IEntityTypeConfiguration<CommandDefinition>
{
    public void Configure(EntityTypeBuilder<CommandDefinition> builder)
    {
        builder.ToTable("CommandDefinitions");

        builder.HasKey(x => x.Id);

        builder.Property(x => x.Id)
            .ValueGeneratedOnAdd();

        builder.Property(x => x.CommandText)
            .IsRequired()
            .HasMaxLength(128);

        builder.Property(x => x.NormalizedCommandText)
            .IsRequired()
            .HasMaxLength(128)
            .HasComputedColumnSql("UPPER(TRIM(\"CommandText\"))", stored: true);

        builder.HasIndex(x => x.NormalizedCommandText)
            .IsUnique()
            .HasDatabaseName("IX_CommandDefinitions_NormalizedCommandText");

        builder.Property(x => x.ScreenKey)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(x => x.DisplayTitle)
            .HasMaxLength(128);

        builder.Property(x => x.Description)
            .HasMaxLength(500);

        builder.Property(x => x.IsEnabled)
            .IsRequired()
            .HasDefaultValue(true)
            .ValueGeneratedNever();

        builder.Property(x => x.CreatedAtUtc)
            .IsRequired()
            .HasDefaultValueSql("strftime('%Y-%m-%dT%H:%M:%fZ','now')");

        builder.Property(x => x.UpdatedAtUtc)
            .IsRequired()
            .HasDefaultValueSql("strftime('%Y-%m-%dT%H:%M:%fZ','now')");
    }
}
