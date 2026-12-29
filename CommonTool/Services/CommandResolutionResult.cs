namespace CommonTool.Services;

public sealed record CommandResolutionResult(
    CommandResolutionStatus Status,
    string RawInput,
    string? CommandText,
    string? ScreenKey,
    string? DisplayTitle,
    string? ErrorMessage);
