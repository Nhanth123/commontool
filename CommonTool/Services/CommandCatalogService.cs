using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.Database;
using CommonTool.Database.Entities;
using CommonTool.Workspace;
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
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);
        return await db.CommandDefinitions
            .AsNoTracking()
            .OrderBy(x => x.NormalizedCommandText)
            .ToListAsync(cancellationToken);
    }

    public async Task<CommandCatalogResult> CreateAsync(CommandCatalogRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = ValidateRequest(request, out var trimmedCommand, out var normalized, out var descriptor);
        if (validation is not null)
            return validation;

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var duplicateExists = await db.CommandDefinitions
            .AsNoTracking()
            .AnyAsync(x => x.NormalizedCommandText == normalized, cancellationToken);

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

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return new CommandCatalogResult(false, $"Command '{trimmedCommand}' already exists.");
        }

        return new CommandCatalogResult(true, $"Created command '{entity.CommandText}'.", entity);
    }

    public async Task<CommandCatalogResult> UpdateAsync(int id, CommandCatalogRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var validation = ValidateRequest(request, out var trimmedCommand, out var normalized, out var descriptor);
        if (validation is not null)
            return validation;

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var entity = await db.CommandDefinitions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
            return new CommandCatalogResult(false, $"Command #{id} was not found.");

        var duplicateExists = await db.CommandDefinitions
            .AsNoTracking()
            .AnyAsync(x => x.NormalizedCommandText == normalized && x.Id != id, cancellationToken);

        if (duplicateExists)
            return new CommandCatalogResult(false, $"Command '{trimmedCommand}' already exists.");

        entity.CommandText = trimmedCommand;
        entity.ScreenKey = descriptor!.ScreenKey;
        entity.DisplayTitle = NormalizeOptional(request.DisplayTitle);
        entity.Description = NormalizeOptional(request.Description);
        entity.IsEnabled = request.IsEnabled;
        entity.UpdatedAtUtc = DateTime.UtcNow;

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            return new CommandCatalogResult(false, $"Command '{trimmedCommand}' already exists.");
        }

        return new CommandCatalogResult(true, $"Updated command '{entity.CommandText}'.", entity);
    }

    public async Task<CommandCatalogResult> SetEnabledAsync(int id, bool isEnabled, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var entity = await db.CommandDefinitions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
            return new CommandCatalogResult(false, $"Command #{id} was not found.");

        entity.IsEnabled = isEnabled;
        entity.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        var stateText = isEnabled ? "Enabled" : "Disabled";
        return new CommandCatalogResult(true, $"{stateText} command '{entity.CommandText}'.", entity);
    }

    public async Task<CommandCatalogResult> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        var entity = await db.CommandDefinitions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is null)
            return new CommandCatalogResult(false, $"Command #{id} was not found.");

        var name = entity.CommandText;
        db.CommandDefinitions.Remove(entity);
        await db.SaveChangesAsync(cancellationToken);

        return new CommandCatalogResult(true, $"Deleted command '{name}'.");
    }

    private CommandCatalogResult? ValidateRequest(
        CommandCatalogRequest request,
        out string trimmedCommand,
        out string normalized,
        out ScreenDescriptor? descriptor)
    {
        trimmedCommand = (request.CommandText ?? string.Empty).Trim();
        normalized = trimmedCommand.ToUpperInvariant();
        descriptor = null;

        if (string.IsNullOrEmpty(trimmedCommand))
            return new CommandCatalogResult(false, "Command text is required.");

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

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim();
    }
}
