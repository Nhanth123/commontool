namespace CommonTool.Services;

public sealed record MqUploadRequest(
    string FilePath,
    string QueueManagerName,
    string QueueName);
