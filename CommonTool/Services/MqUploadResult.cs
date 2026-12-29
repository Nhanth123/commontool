namespace CommonTool.Services;

public sealed record MqUploadResult(
    bool Success,
    string Message,
    int SentCount = 0);
