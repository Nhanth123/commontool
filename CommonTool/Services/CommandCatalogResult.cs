using CommonTool.Database.Entities;

namespace CommonTool.Services;

public sealed record CommandCatalogResult(
    bool Success,
    string Message,
    CommandDefinition? Definition = null);
