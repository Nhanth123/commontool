using System.Threading;
using System.Threading.Tasks;

namespace CommonTool.Database;

public interface IDatabaseInitializer
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
}
