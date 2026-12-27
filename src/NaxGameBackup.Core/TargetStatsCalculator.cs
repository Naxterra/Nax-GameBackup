using System.Text;

namespace NaxGameBackup.Core;

public sealed record TargetFolderStats(
    TargetCategory Category,
    string Label,
    string Path,
    int FileCount,
    long TotalBytes,
    int ModCount);

public sealed record CategoryStats(int FolderCount, int FileCount, long TotalBytes, int ModCount = 0);

public sealed record GameTargetsStats(
    CategoryStats Saves,
    CategoryStats Settings,
    CategoryStats Mods,
    IReadOnlyList<TargetFolderStats> Folders)
{
    public string FormatSummary(bool german = false)
    {
        var parts = new List<string>();
        if (Saves.FolderCount > 0)
            parts.Add($"{(german ? "Spielstände" : "Saves")}: {FormatSizeAndFiles(Saves, german)}");
        if (Settings.FolderCount > 0)
            parts.Add($"{(german ? "Einstellungen" : "Settings")}: {FormatSizeAndFiles(Settings, german)}");
        if (Mods.FolderCount > 0)
            parts.Add($"Mods: {FormatMods(Mods, german)}");

        return parts.Count > 0
            ? string.Join(" • ", parts)
            : (german
                ? "Noch keine Ordner erkannt (auf Bearbeiten klicken)"
                : "No save/mod folders detected yet (click Edit to add)");
    }

    public string FormatTooltip(bool german = false)
    {
        if (Folders.Count == 0)
            return german
                ? "Keine aktiven Ordner. Auf Bearbeiten klicken, um Spielstände, Einstellungen oder Mods hinzuzufügen."
                : "No enabled folders. Click Edit to add saves, settings, or mod folders.";

        var sb = new StringBuilder();
        foreach (var group in Folders.GroupBy(f => f.Category))
        {
            if (sb.Length > 0) sb.AppendLine();
            var groupHeader = group.Key switch
            {
                TargetCategory.Saves => german ? "Spielstände" : "Saves",
                TargetCategory.Settings => german ? "Einstellungen" : "Settings",
                _ => "Mods"
            };
            sb.AppendLine($"{groupHeader}:");
            foreach (var f in group)
            {
                var fileWord = german
                    ? (f.FileCount == 1 ? "Datei" : "Dateien")
                    : (f.FileCount == 1 ? "file" : "files");
                if (f.Category == TargetCategory.Mods && f.ModCount > 0)
                {
                    var modWord = german
                        ? (f.ModCount == 1 ? "Mod" : "Mods")
                        : (f.ModCount == 1 ? "mod" : "mods");
                    sb.AppendLine($"  • {f.Label}: {f.ModCount:N0} {modWord}, {f.FileCount:N0} {fileWord} ({ExternalDriveInfo.FormatBytes(f.TotalBytes)})");
                }
                else
                {
                    sb.AppendLine($"  • {f.Label}: {f.FileCount:N0} {fileWord} ({ExternalDriveInfo.FormatBytes(f.TotalBytes)})");
                }
            }
        }
        return sb.ToString().TrimEnd();
    }

    private static string FormatSizeAndFiles(CategoryStats stats, bool german)
    {
        if (stats.FileCount == 0)
            return german ? "leer" : "empty";

        var fileWord = german
            ? (stats.FileCount == 1 ? "Datei" : "Dateien")
            : (stats.FileCount == 1 ? "file" : "files");
        return $"{ExternalDriveInfo.FormatBytes(stats.TotalBytes)} ({stats.FileCount:N0} {fileWord})";
    }

    private static string FormatMods(CategoryStats stats, bool german)
    {
        if (stats.FileCount == 0)
            return german ? "0 Mods" : "0 mods";

        if (stats.ModCount > 0)
        {
            var modWord = german
                ? (stats.ModCount == 1 ? "Mod" : "Mods")
                : (stats.ModCount == 1 ? "mod" : "mods");
            return $"{stats.ModCount:N0} {modWord} ({ExternalDriveInfo.FormatBytes(stats.TotalBytes)})";
        }

        var fileWord = german
            ? (stats.FileCount == 1 ? "Datei" : "Dateien")
            : (stats.FileCount == 1 ? "file" : "files");
        return $"{ExternalDriveInfo.FormatBytes(stats.TotalBytes)} ({stats.FileCount:N0} {fileWord})";
    }
}

public static class TargetStatsCalculator
{
    private static readonly HashSet<string> ModPackageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".asi", ".addon64", ".archive", ".pak", ".esp", ".esm", ".esl",
        ".reds", ".yaml", ".yml", ".lua", ".vpk", ".zip", ".7z"
    };

    public static GameTargetsStats Compute(GameProfile profile, CancellationToken cancellationToken = default)
    {
        var folders = new List<TargetFolderStats>();
        var saves = ComputeCategory(profile, TargetCategory.Saves, folders, cancellationToken);
        var settings = ComputeCategory(profile, TargetCategory.Settings, folders, cancellationToken);
        var mods = ComputeCategory(profile, TargetCategory.Mods, folders, cancellationToken);
        return new GameTargetsStats(saves, settings, mods, folders);
    }

    private static CategoryStats ComputeCategory(
        GameProfile profile,
        TargetCategory category,
        List<TargetFolderStats> folderStatsOut,
        CancellationToken ct)
    {
        var targets = profile.Targets.Where(t => t.Enabled && t.Category == category && !string.IsNullOrWhiteSpace(t.Path)).ToList();
        if (targets.Count == 0)
            return new CategoryStats(0, 0, 0, 0);

        int fileCount = 0;
        long totalBytes = 0;
        int modCount = 0;
        var warnings = new List<string>();

        foreach (var target in targets)
        {
            ct.ThrowIfCancellationRequested();
            var normalized = PathSafety.NormalizePath(target.Path);
            if (!Directory.Exists(normalized))
                continue;

            var files = BackupEngine.EnumerateTargetFiles(normalized, target.FilePattern, warnings, ct);
            long folderBytes = 0;
            foreach (var (file, _) in files)
                folderBytes += file.Length;

            int folderMods = category == TargetCategory.Mods
                ? EstimateModCount(normalized, target.FilePattern, files)
                : 0;

            fileCount += files.Count;
            totalBytes += folderBytes;
            modCount += folderMods;

            folderStatsOut.Add(new TargetFolderStats(
                category,
                string.IsNullOrWhiteSpace(target.Label) ? Path.GetFileName(normalized) : target.Label,
                normalized,
                files.Count,
                folderBytes,
                folderMods));
        }

        return new CategoryStats(targets.Count, fileCount, totalBytes, modCount);
    }

    internal static int EstimateModCount(
        string folderPath,
        string? filePattern,
        List<(FileInfo File, string RelativePath)> enumeratedFiles)
    {
        if (enumeratedFiles.Count == 0)
            return 0;

        var folderName = Path.GetFileName(folderPath);

        // Companion asset folders (voice packs, language packs, reshade shaders) are assets, not standalone mods
        if (folderName.Equals("reshade-shaders", StringComparison.OrdinalIgnoreCase) ||
            folderName.EndsWith("Voices", StringComparison.OrdinalIgnoreCase) ||
            folderName.EndsWith("_lang", StringComparison.OrdinalIgnoreCase))
        {
            return 0;
        }

        // Patterned bin64 / bin\x64 folders: count .asi and .addon64 files directly
        if (!string.IsNullOrWhiteSpace(filePattern))
        {
            return enumeratedFiles.Count(f =>
                f.File.Extension.Equals(".asi", StringComparison.OrdinalIgnoreCase) ||
                f.File.Extension.Equals(".addon64", StringComparison.OrdinalIgnoreCase));
        }

        // Special layout: Cyberpunk CET (bin\x64\plugins\cyber_engine_tweaks\mods\<mod>)
        var cetModsDir = Path.Combine(folderPath, "cyber_engine_tweaks", "mods");
        if (Directory.Exists(cetModsDir))
        {
            try { return Directory.GetDirectories(cetModsDir).Length; }
            catch { return 1; }
        }

        // Special layout: RED4ext (red4ext\plugins\<plugin>) or BepInEx (BepInEx\plugins\<plugin>)
        var pluginsSubDir = Path.Combine(folderPath, "plugins");
        if ((folderName.Equals("red4ext", StringComparison.OrdinalIgnoreCase) ||
             folderName.Equals("BepInEx", StringComparison.OrdinalIgnoreCase)) &&
            Directory.Exists(pluginsSubDir))
        {
            return CountTopLevelModEntries(pluginsSubDir);
        }

        // Special layout: World of Warcraft Interface\AddOns (collapse multi-module addon packs like DBM-*, HandyNotes_*, RaiderIO_DB_*, Details_*, BtWQuests*)
        if (folderName.Equals("AddOns", StringComparison.OrdinalIgnoreCase) &&
            folderPath.Contains("Interface", StringComparison.OrdinalIgnoreCase))
        {
            return CountGroupedAddOnFolders(folderPath);
        }

        return CountTopLevelModEntries(folderPath);
    }

    internal static int CountGroupedAddOnFolders(string addOnsDirectory)
    {
        try
        {
            var names = Directory.GetDirectories(addOnsDirectory)
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrWhiteSpace(n) &&
                            !n!.StartsWith('.') &&
                            !n.StartsWith("Blizzard_", StringComparison.OrdinalIgnoreCase))
                .Select(n => n!)
                .OrderBy(n => n.Length)
                .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return CountGroupedAddOnNames(names);
        }
        catch
        {
            return 0;
        }
    }

    public static int CountGroupedAddOnNames(IReadOnlyList<string> folderNames)
    {
        var sorted = folderNames
            .Where(n => !string.IsNullOrWhiteSpace(n) &&
                        !n.StartsWith('.') &&
                        !n.StartsWith("Blizzard_", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n.Length)
            .ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var roots = new List<string>();

        // Register explicit "*-Core" bases first so shorter sibling modules (e.g. "DBM-GUI") collapse into "DBM".
        foreach (var coreName in sorted.Where(n => n.EndsWith("-Core", StringComparison.OrdinalIgnoreCase)))
        {
            var baseName = coreName[..^5];
            if (!string.IsNullOrWhiteSpace(baseName) &&
                !roots.Any(r => string.Equals(r, baseName, StringComparison.OrdinalIgnoreCase)))
            {
                roots.Add(baseName);
            }
        }

        foreach (var name in sorted)
        {
            if (name.EndsWith("-Core", StringComparison.OrdinalIgnoreCase))
                continue;

            bool belongsToExistingRoot = roots.Any(root =>
                string.Equals(name, root, StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(root + "_", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith(root + "-", StringComparison.OrdinalIgnoreCase) ||
                (root.Length >= 5 && name.StartsWith(root, StringComparison.OrdinalIgnoreCase) && name.Length > root.Length && char.IsUpper(name[root.Length])));

            if (belongsToExistingRoot)
                continue;

            roots.Add(name);
        }

        return roots.Count;
    }

    private static int CountTopLevelModEntries(string directory)
    {
        try
        {
            var topDirs = Directory.GetDirectories(directory)
                .Where(d => !Path.GetFileName(d).StartsWith('.'))
                .ToList();

            var topModFiles = Directory.GetFiles(directory)
                .Where(f => ModPackageExtensions.Contains(Path.GetExtension(f)))
                .ToList();

            var count = topDirs.Count + topModFiles.Count;
            return count > 0 ? count : 1;
        }
        catch
        {
            return 0;
        }
    }
}
