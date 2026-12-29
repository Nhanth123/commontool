using System.Threading;
using System.Threading.Tasks;

namespace CommonTool.Services;

public interface ICleanupService
{
    Task<CleanupResult> RemoveDesktopShortcutsAsync(CancellationToken cancellationToken = default);

    Task<CleanupResult> RemoveDeployFolderAsync(CancellationToken cancellationToken = default);
}
