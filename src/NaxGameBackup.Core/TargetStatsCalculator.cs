namespace NaxGameBackup.Core;

public sealed record CategoryStats(int FolderCount, int FileCount, long TotalBytes);

public sealed record GameTargetsStats(
    CategoryStats Saves,
    CategoryStats Settings,
    CategoryStats Mods)
{
    public string FormatSummary()
    {
        var parts = new List<string>();
        if (Saves.FolderCount > 0)
            parts.Add($"Saves: {FormatCount(Saves)}");
        if (Settings.FolderCount > 0)
            parts.Add($"Settings: {FormatCount(Settings)}");
        if (Mods.FolderCount > 0)
            parts.Add($"Mods: {FormatCount(Mods)}");

        return parts.Count > 0 ? string.Join(" • ", parts) : "No save/mod folders detected yet (click Edit to add)";
    }

    private static string FormatCount(CategoryStats stats)
    {
        var fileWord = stats.FileCount == 1 ? "file" : "files";
        return stats.FileCount == 0
            ? $"0 files ({stats.FolderCount} {(stats.FolderCount == 1 ? "folder" : "folders")})"
            : $"{stats.FileCount:N0} {fileWord} ({ExternalDriveInfo.FormatBytes(stats.TotalBytes)})";
    }
}

public static class TargetStatsCalculator
{
    public static GameTargetsStats Compute(GameProfile profile, CancellationToken cancellationToken = default)
    {
        var saves = ComputeCategory(profile, TargetCategory.Saves, cancellationToken);
        var settings = ComputeCategory(profile, TargetCategory.Settings, cancellationToken);
        var mods = ComputeCategory(profile, TargetCategory.Mods, cancellationToken);
        return new GameTargetsStats(saves, settings, mods);
    }

    private static CategoryStats ComputeCategory(GameProfile profile, TargetCategory category, CancellationToken ct)
    {
        var targets = profile.Targets.Where(t => t.Enabled && t.Category == category && !string.IsNullOrWhiteSpace(t.Path)).ToList();
        if (targets.Count == 0)
            return new CategoryStats(0, 0, 0);

        int fileCount = 0;
        long totalBytes = 0;
        var warnings = new List<string>();

        foreach (var target in targets)
        {
            ct.ThrowIfCancellationRequested();
            var normalized = PathSafety.NormalizePath(target.Path);
            if (!Directory.Exists(normalized))
                continue;

            var files = BackupEngine.EnumerateTargetFiles(normalized, target.FilePattern, warnings, ct);
            fileCount += files.Count;
            foreach (var (file, _) in files)
                totalBytes += file.Length;
        }

        return new CategoryStats(targets.Count, fileCount, totalBytes);
    }
}
