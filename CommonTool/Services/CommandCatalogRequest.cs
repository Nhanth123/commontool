namespace CommonTool.Services;

public sealed record CommandCatalogRequest(
    string CommandText,
    string ScreenKey,
    string? DisplayTitle,
    string? Description,
    bool IsEnabled);
