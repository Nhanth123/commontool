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

public sealed class CommandResolver(
    IDbContextFactory<DataContext> dbFactory,
    IScreenRegistry screenRegistry) : ICommandResolver
{
    private readonly IDbContextFactory<DataContext> _dbFactory =
        dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
    private readonly IScreenRegistry _screenRegistry =
        screenRegistry ?? throw new ArgumentNullException(nameof(screenRegistry));

    public async Task<CommandResolutionResult> ResolveAsync(string rawInput, CancellationToken cancellationToken = default)
    {
        var input = rawInput ?? string.Empty;
        var trimmed = input.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return new CommandResolutionResult(
                CommandResolutionStatus.EmptyInput,
                input,
                null,
                null,
                null,
                null);
        }

        var normalized = CommandTextNormalizer.NormalizeForSqlite(trimmed);

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        var definition = await db.CommandDefinitions
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.NormalizedCommandText == normalized, cancellationToken)
            .ConfigureAwait(false);

        if (definition is null)
        {
            return new CommandResolutionResult(
                CommandResolutionStatus.UnknownCommand,
                trimmed,
                null,
                null,
                null,
                $"Unknown command '{trimmed}'.");
        }

        var commandText = definition.CommandText.Trim();

        if (!definition.IsEnabled)
        {
            return new CommandResolutionResult(
                CommandResolutionStatus.DisabledCommand,
                trimmed,
                commandText,
                definition.ScreenKey,
                null,
                $"Command '{commandText}' is disabled.");
        }

        if (!_screenRegistry.TryGet(definition.ScreenKey, out var descriptor) || descriptor is null)
        {
            return new CommandResolutionResult(
                CommandResolutionStatus.UnregisteredScreen,
                trimmed,
                commandText,
                definition.ScreenKey,
                null,
                $"Command '{commandText}' maps to unknown screen '{definition.ScreenKey}'.");
        }

        var displayTitle = string.IsNullOrWhiteSpace(definition.DisplayTitle)
            ? commandText
            : definition.DisplayTitle.Trim();

        return new CommandResolutionResult(
            CommandResolutionStatus.Resolved,
            trimmed,
            commandText,
            descriptor.ScreenKey,
            displayTitle,
            null);
    }

    public async Task RecordHistoryAsync(
        string rawInput,
        string? resolvedCommandText,
        string? resolvedScreenKey,
        bool succeeded,
        string? errorMessage,
        CancellationToken cancellationToken = default)
    {
        var trimmedInput = (rawInput ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedInput))
            return;

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        db.CommandHistory.Add(new CommandHistoryEntry
        {
            RawInput = Truncate(trimmedInput, 256)!,
            ResolvedCommandText = Truncate(resolvedCommandText?.Trim(), 128),
            ResolvedScreenKey = Truncate(resolvedScreenKey?.Trim(), 64),
            Succeeded = succeeded,
            ErrorMessage = Truncate(errorMessage?.Trim(), 500),
            ExecutedAtUtc = DateTime.UtcNow
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> GetRecentInputsAsync(int maxCount = 50, CancellationToken cancellationToken = default)
    {
        if (maxCount <= 0)
            return Array.Empty<string>();

        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        return await db.CommandHistory
            .AsNoTracking()
            .OrderByDescending(x => x.Id)
            .Select(x => x.RawInput)
            .Take(maxCount)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
            return null;

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
