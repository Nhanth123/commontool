using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CommonTool.Services;

public interface ICommandResolver
{
    Task<CommandResolutionResult> ResolveAsync(string rawInput, CancellationToken cancellationToken = default);

    Task RecordHistoryAsync(
        string rawInput,
        string? resolvedCommandText,
        string? resolvedScreenKey,
        bool succeeded,
        string? errorMessage,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> GetRecentInputsAsync(int maxCount = 50, CancellationToken cancellationToken = default);
}
