namespace CommonTool.Services;

public sealed record CleanupResult(bool Succeeded, string Message, int RemovedCount = 0);
