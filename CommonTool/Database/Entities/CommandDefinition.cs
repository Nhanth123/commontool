using System;

namespace CommonTool.Database.Entities;

public sealed class CommandDefinition
{
    public int Id { get; set; }

    public string CommandText { get; set; } = string.Empty;

    public string NormalizedCommandText { get; private set; } = string.Empty;

    public string ScreenKey { get; set; } = string.Empty;

    public string? DisplayTitle { get; set; }

    public string? Description { get; set; }

    public bool IsEnabled { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; }

    public DateTime UpdatedAtUtc { get; set; }
}
