using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CommonTool.Database.Migrations;

public partial class InitialCommandWorkspace : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "CommandDefinitions",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                CommandText = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                NormalizedCommandText = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false, computedColumnSql: "UPPER(TRIM(\"CommandText\"))", stored: true),
                ScreenKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                DisplayTitle = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                Description = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: true),
                CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "strftime('%Y-%m-%dT%H:%M:%fZ','now')"),
                UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "strftime('%Y-%m-%dT%H:%M:%fZ','now')")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CommandDefinitions", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "CommandHistory",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                RawInput = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                ResolvedCommandText = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                ResolvedScreenKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                Succeeded = table.Column<bool>(type: "INTEGER", nullable: false),
                ErrorMessage = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                ExecutedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "strftime('%Y-%m-%dT%H:%M:%fZ','now')")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CommandHistory", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_CommandDefinitions_NormalizedCommandText",
            table: "CommandDefinitions",
            column: "NormalizedCommandText",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_CommandHistory_ExecutedAtUtc",
            table: "CommandHistory",
            column: "ExecutedAtUtc");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "CommandDefinitions");
        migrationBuilder.DropTable(name: "CommandHistory");
    }
}
