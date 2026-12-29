using System.Threading;
using System.Threading.Tasks;

namespace CommonTool.Services;

public interface IMqUploadService
{
    Task<MqUploadResult> UploadFileAsync(MqUploadRequest request, CancellationToken cancellationToken = default);
}
