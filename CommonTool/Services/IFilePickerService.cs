using System.Threading;
using System.Threading.Tasks;

namespace CommonTool.Services;

public interface IFilePickerService
{
    Task<string?> PickSingleFileAsync(string title, CancellationToken cancellationToken = default);
}
