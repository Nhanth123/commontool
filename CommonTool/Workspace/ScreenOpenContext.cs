using System;

namespace CommonTool.Workspace;

public sealed record ScreenOpenContext(
    Guid SessionId,
    string ScreenKey,
    string CommandText,
    string Title);
