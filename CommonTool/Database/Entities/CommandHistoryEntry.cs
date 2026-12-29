using System;

namespace CommonTool.Database.Entities;

public sealed class CommandHistoryEntry
{
    public int Id { get; set; }

    public string RawInput { get; set; } = string.Empty;

    public string? ResolvedCommandText { get; set; }

    public string? ResolvedScreenKey { get; set; }

    public bool Succeeded { get; set; }

    public string? ErrorMessage { get; set; }

    public DateTime ExecutedAtUtc { get; set; }
}
