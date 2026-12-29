namespace CommonTool.Workspace;

public sealed record TabOpenResult(
    bool Success,
    ScreenTabSession? Session,
    string? ErrorMessage);
