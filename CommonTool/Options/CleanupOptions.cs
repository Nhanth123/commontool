using System;

namespace CommonTool.Options;

public sealed class CleanupOptions
{
    public const string SectionName = "Cleanup";

    public string DesktopPath { get; set; } = string.Empty;

    public string DeployFolderPath { get; set; } = string.Empty;

    public string GetEffectiveDesktopPath() =>
        string.IsNullOrWhiteSpace(DesktopPath)
            ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop)
            : DesktopPath.Trim();
}
