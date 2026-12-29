using System;
using System.Threading;

namespace CommonTool.Services;

public sealed class MqUploadCancelledException(int sentCount, CancellationToken token)
    : OperationCanceledException(
        sentCount > 0
            ? $"MQ upload cancelled after {sentCount} message(s) sent."
            : "MQ upload cancelled.",
        token)
{
    public int SentCount { get; } = sentCount;
}
