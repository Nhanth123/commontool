using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.Database.Entities;

namespace CommonTool.Services;

public interface ICommandCatalogService
{
    Task<IReadOnlyList<CommandDefinition>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<CommandCatalogResult> CreateAsync(CommandCatalogRequest request, CancellationToken cancellationToken = default);

    Task<CommandCatalogResult> UpdateAsync(int id, CommandCatalogRequest request, CancellationToken cancellationToken = default);

    Task<CommandCatalogResult> SetEnabledAsync(int id, bool isEnabled, CancellationToken cancellationToken = default);

    Task<CommandCatalogResult> DeleteAsync(int id, CancellationToken cancellationToken = default);
}
