using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.Database;
using CommonTool.Database.Entities;
using CommonTool.Workspace;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace CommonTool.Services;

public sealed class CommandCatalogService(
    IDbContextFactory<DataContext> dbFactory,
    IScreenRegistry screenRegistry) : ICommandCatalogService
{
    private readonly IDbContextFactory<DataContext> _dbFactory =
        dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
    private readonly IScreenRegistry _screenRegistry =
        screenRegistry ?? throw new ArgumentNullException(nameof(screenRegistry));

    public async Task<IReadOnlyList<CommandDefinition>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.CommandDefinitions
            .AsNoTracking()
            .OrderBy(x => x.NormalizedCommandText)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<CommandCatalogResult> CreateAsync(CommandCatalogRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = ValidateRequest(request, out var trimmedCommand, out var normalized, out var descriptor);
        if (validation is not null)
            return validation;

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

            var duplicateExists = await db.CommandDefinitions
                .AsNoTracking()
                .AnyAsync(x => x.NormalizedCommandText == normalized, cancellationToken)
                .ConfigureAwait(false);

            if (duplicateExists)
                return new CommandCatalogResult(false, $"Command '{trimmedCommand}' already exists.");

            var now = DateTime.UtcNow;
            var entity = new CommandDefinition
            {
                CommandText = trimmedCommand,
                ScreenKey = descriptor!.ScreenKey,
                DisplayTitle = NormalizeOptional(request.DisplayTitle),
                Description = NormalizeOptional(request.Description),
                IsEnabled = request.IsEnabled,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };

            db.CommandDefinitions.Add(entity);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            return new CommandCatalogResult(true, $"Created command '{entity.CommandText}'.", entity);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return new CommandCatalogResult(false, $"Command '{trimmedCommand}' already exists.");
        }
        catch (DbUpdateException ex)
        {
            return new CommandCatalogResult(false, $"Database error: {ex.InnerException?.Message ?? ex.Message}");
        }
        catch (SqliteException ex)
        {
            return new CommandCatalogResult(false, $"Database error: {ex.Message}");
        }
    }

    public async Task<CommandCatalogResult> UpdateAsync(int id, CommandCatalogRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = ValidateRequest(request, out var trimmedCommand, out var normalized, out var descriptor);
        if (validation is not null)
            return validation;

        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

            var entity = await db.CommandDefinitions
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                .ConfigureAwait(false);
            if (entity is null)
                return new CommandCatalogResult(false, $"Command #{id} was not found.");

            var duplicateExists = await db.CommandDefinitions
                .AsNoTracking()
                .AnyAsync(x => x.NormalizedCommandText == normalized && x.Id != id, cancellationToken)
                .ConfigureAwait(false);

            if (duplicateExists)
                return new CommandCatalogResult(false, $"Command '{trimmedCommand}' already exists.");

            entity.CommandText = trimmedCommand;
            entity.ScreenKey = descriptor!.ScreenKey;
            entity.DisplayTitle = NormalizeOptional(request.DisplayTitle);
            entity.Description = NormalizeOptional(request.Description);
            entity.IsEnabled = request.IsEnabled;
            entity.UpdatedAtUtc = DateTime.UtcNow;

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            return new CommandCatalogResult(true, $"Updated command '{entity.CommandText}'.", entity);
        }
        catch (DbUpdateException ex) when (IsUniqueConstraintViolation(ex))
        {
            return new CommandCatalogResult(false, $"Command '{trimmedCommand}' already exists.");
        }
        catch (DbUpdateException ex)
        {
            return new CommandCatalogResult(false, $"Database error: {ex.InnerException?.Message ?? ex.Message}");
        }
        catch (SqliteException ex)
        {
            return new CommandCatalogResult(false, $"Database error: {ex.Message}");
        }
    }

    public async Task<CommandCatalogResult> SetEnabledAsync(int id, bool isEnabled, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

            var entity = await db.CommandDefinitions
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                .ConfigureAwait(false);
            if (entity is null)
                return new CommandCatalogResult(false, $"Command #{id} was not found.");

            entity.IsEnabled = isEnabled;
            entity.UpdatedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            var stateText = isEnabled ? "Enabled" : "Disabled";
            return new CommandCatalogResult(true, $"{stateText} command '{entity.CommandText}'.", entity);
        }
        catch (DbUpdateException ex)
        {
            return new CommandCatalogResult(false, $"Database error: {ex.InnerException?.Message ?? ex.Message}");
        }
        catch (SqliteException ex)
        {
            return new CommandCatalogResult(false, $"Database error: {ex.Message}");
        }
    }

    public async Task<CommandCatalogResult> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);

            var entity = await db.CommandDefinitions
                .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
                .ConfigureAwait(false);
            if (entity is null)
                return new CommandCatalogResult(false, $"Command #{id} was not found.");

            var name = entity.CommandText;
            db.CommandDefinitions.Remove(entity);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            return new CommandCatalogResult(true, $"Deleted command '{name}'.");
        }
        catch (DbUpdateException ex)
        {
            return new CommandCatalogResult(false, $"Database error: {ex.InnerException?.Message ?? ex.Message}");
        }
        catch (SqliteException ex)
        {
            return new CommandCatalogResult(false, $"Database error: {ex.Message}");
        }
    }

    private CommandCatalogResult? ValidateRequest(
        CommandCatalogRequest request,
        out string trimmedCommand,
        out string normalized,
        out ScreenDescriptor? descriptor)
    {
        var rawCommand = request.CommandText ?? string.Empty;
        trimmedCommand = rawCommand.Trim();
        normalized = CommandTextNormalizer.NormalizeForSqlite(trimmedCommand);
        descriptor = null;

        if (string.IsNullOrEmpty(trimmedCommand))
            return new CommandCatalogResult(false, "Command text is required.");

        if (CommandTextNormalizer.ContainsControlCharacters(trimmedCommand))
            return new CommandCatalogResult(false, "Command text cannot contain tabs, line breaks, or control characters.");

        if (trimmedCommand.Length > 128)
            return new CommandCatalogResult(false, "Command text must be 128 characters or fewer.");

        if (request.DisplayTitle?.Trim().Length > 128)
            return new CommandCatalogResult(false, "Display title must be 128 characters or fewer.");

        if (request.Description?.Trim().Length > 500)
            return new CommandCatalogResult(false, "Description must be 500 characters or fewer.");

        if (!_screenRegistry.TryGet(request.ScreenKey ?? string.Empty, out descriptor) || descriptor is null)
            return new CommandCatalogResult(false, $"ScreenKey '{request.ScreenKey}' is not registered.");

        return null;
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException ex)
    {
        if (ex.InnerException is not SqliteException sqlEx)
            return false;

        return sqlEx.SqliteExtendedErrorCode == 2067 ||
               (sqlEx.SqliteErrorCode == 19 && sqlEx.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase));
    }

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim();
    }
}
