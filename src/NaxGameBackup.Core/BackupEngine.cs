using System.Text.Json;

namespace NaxGameBackup.Core;

public sealed class BackupEngine
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private const long TimestampToleranceTicks = TimeSpan.TicksPerSecond * 2;

    public async Task<BackupRunSummary> RunBackupAsync(
        AppSettings settings,
        IReadOnlyList<GameProfile> gamesToBackup,
        string? resolvedBackupRootOverride = null,
        bool forceSnapshot = false,
        IProgress<BackupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var summary = new BackupRunSummary
        {
            StartedUtc = DateTimeOffset.UtcNow
        };

        var backupRoot = string.IsNullOrWhiteSpace(resolvedBackupRootOverride)
            ? DriveService.ResolveBackupRoot(settings)
            : PathSafety.NormalizePath(resolvedBackupRootOverride);

        if (string.IsNullOrWhiteSpace(backupRoot))
            throw new InvalidOperationException("The configured external backup drive is not connected or no backup folder is configured.");

        backupRoot = PathSafety.NormalizePath(backupRoot);
        summary.BackupRootPath = backupRoot;

        if (!DriveService.TryGetFreeSpace(backupRoot, out var freeBytes) || freeBytes < 64L * 1024 * 1024)
            throw new InvalidOperationException($"The backup drive at '{backupRoot}' does not have enough free space (at least 64 MB required).");

        Directory.CreateDirectory(backupRoot);

        var enabledGames = gamesToBackup.Where(g => g.Enabled).ToList();
        var completedGames = 0;
        long totalBytesCopied = 0;
        int totalFilesCopied = 0;

        foreach (var game in enabledGames)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                summary.Cancelled = true;
                break;
            }

            GameBackupResult result;
            try
            {
                result = await BackupSingleGameAsync(
                    game,
                    backupRoot,
                    Math.Max(1, settings.MaxSnapshotsPerGame),
                    settings.PruneDeletedModFiles,
                    settings.BackupSaves,
                    settings.BackupSettings,
                    settings.BackupMods,
                    forceSnapshot,
                    (action, file, bytesDelta, filesDelta) =>
                    {
                        totalBytesCopied += bytesDelta;
                        totalFilesCopied += filesDelta;
                        progress?.Report(new BackupProgress
                        {
                            CurrentGame = game.Name,
                            CurrentAction = action,
                            CurrentFile = file,
                            CompletedGames = completedGames,
                            TotalGames = enabledGames.Count,
                            BytesCopied = totalBytesCopied,
                            FilesCopied = totalFilesCopied
                        });
                    },
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                summary.Cancelled = true;
                break;
            }

            summary.Results.Add(result);
            if (result.Succeeded)
                game.LastBackupUtc = DateTimeOffset.UtcNow;

            completedGames++;
            progress?.Report(new BackupProgress
            {
                CurrentGame = game.Name,
                CurrentAction = result.Succeeded ? "Completed" : "Failed",
                CurrentFile = string.Empty,
                CompletedGames = completedGames,
                TotalGames = enabledGames.Count,
                BytesCopied = totalBytesCopied,
                FilesCopied = totalFilesCopied
            });
        }

        summary.FinishedUtc = DateTimeOffset.UtcNow;
        return summary;
    }

    private static async Task<GameBackupResult> BackupSingleGameAsync(
        GameProfile game,
        string backupRoot,
        int maxSnapshots,
        bool pruneDeletedModFiles,
        bool includeSaves,
        bool includeSettings,
        bool includeMods,
        bool forceSnapshot,
        Action<string, string, long, int> report,
        CancellationToken cancellationToken)
    {
        var result = new GameBackupResult
        {
            GameId = game.Id,
            GameName = game.Name
        };

        try
        {
            var safeFolderName = $"{PathSafety.SanitizeFolderName(game.Name)}_{PathSafety.SanitizeFolderName(game.Id, "id")}";
            var gameBackupRoot = PathSafety.EnsurePathWithinRoot(Path.Combine(backupRoot, safeFolderName), backupRoot);

            var activeTargets = game.Targets
                .Where(t => t.Enabled && !string.IsNullOrWhiteSpace(t.Path) &&
                            ((t.Category == TargetCategory.Saves && includeSaves) ||
                             (t.Category == TargetCategory.Settings && includeSettings) ||
                             (t.Category == TargetCategory.Mods && includeMods)))
                .ToList();
            if (activeTargets.Count == 0)
            {
                result.Succeeded = true;
                result.Warnings.Add("No enabled backup targets.");
                return result;
            }

            // Validate no overlap between any source path and the backup root
            foreach (var target in activeTargets)
            {
                var normalizedSource = PathSafety.NormalizePath(target.Path);
                if (PathSafety.IsOverlapping(normalizedSource, backupRoot))
                {
                    throw new InvalidOperationException(
                        $"Source path '{normalizedSource}' overlaps with backup destination '{backupRoot}'.");
                }
            }

            Directory.CreateDirectory(gameBackupRoot);

            var snapshotTargets = activeTargets
                .Where(t => t.Category is TargetCategory.Saves or TargetCategory.Settings)
                .ToList();
            var modTargets = activeTargets
                .Where(t => t.Category == TargetCategory.Mods)
                .ToList();

            // 1. Versioned snapshot for Saves & Settings
            if (snapshotTargets.Count > 0)
            {
                await BackupSnapshotTargetsAsync(
                    gameBackupRoot,
                    snapshotTargets,
                    maxSnapshots,
                    forceSnapshot,
                    result,
                    report,
                    cancellationToken).ConfigureAwait(false);

                // Persist game-manifest.json right after snapshots commit so a later mod error never hides them
                WriteGameManifest(game, safeFolderName, gameBackupRoot, activeTargets);
            }

            // 2. Incremental folder mirror for Mods
            if (modTargets.Count > 0)
            {
                await BackupModTargetsAsync(
                    gameBackupRoot,
                    modTargets,
                    pruneDeletedModFiles,
                    result,
                    report,
                    cancellationToken).ConfigureAwait(false);
            }

            // 3. Write final game-manifest.json atomically
            WriteGameManifest(game, safeFolderName, gameBackupRoot, activeTargets);

            result.Succeeded = true;
        }
        catch (OperationCanceledException)
        {
            result.ErrorMessage = "Cancelled.";
            throw;
        }
        catch (Exception ex)
        {
            result.Succeeded = false;
            result.ErrorMessage = ex.Message;
        }

        return result;
    }

    private static async Task BackupSnapshotTargetsAsync(
        string gameBackupRoot,
        List<BackupTarget> snapshotTargets,
        int maxSnapshots,
        bool forceSnapshot,
        GameBackupResult result,
        Action<string, string, long, int> report,
        CancellationToken cancellationToken)
    {
        var snapshotsRoot = PathSafety.EnsurePathWithinRoot(Path.Combine(gameBackupRoot, "snapshots"), gameBackupRoot);
        Directory.CreateDirectory(snapshotsRoot);

        // Scan current source files across all Saves & Settings targets
        var scannedByTarget = new Dictionary<string, List<(FileInfo File, string RelativePath)>>(StringComparer.OrdinalIgnoreCase);
        var currentFingerprints = new Dictionary<string, List<FileSnapshotRecord>>(StringComparer.OrdinalIgnoreCase);

        foreach (var target in snapshotTargets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourcePath = PathSafety.NormalizePath(target.Path);
            if (!Directory.Exists(sourcePath))
            {
                result.Warnings.Add($"Missing folder skipped: {sourcePath}");
                continue;
            }

            var files = EnumerateTargetFiles(sourcePath, target.FilePattern, result.Warnings, cancellationToken);
            scannedByTarget[target.Id] = files;
            currentFingerprints[target.Id] = files
                .Select(f => new FileSnapshotRecord
                {
                    RelativePath = f.RelativePath,
                    SizeBytes = f.File.Length,
                    LastWriteUtcTicks = f.File.LastWriteTimeUtc.Ticks
                })
                .OrderBy(r => r.RelativePath, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (scannedByTarget.Count == 0)
            return;

        // Compare against latest completed snapshot to avoid redundant snapshots when nothing changed
        var completedSnapshots = GetCompletedSnapshots(snapshotsRoot);
        if (!forceSnapshot && completedSnapshots.Count > 0 && SnapshotsMatch(completedSnapshots[0].Manifest.TargetFiles, currentFingerprints))
        {
            result.FilesSkipped += currentFingerprints.Values.Sum(list => list.Count);
            return;
        }

        var snapshotId = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd_HH-mm-ss");
        var finalSnapshotDir = PathSafety.EnsurePathWithinRoot(Path.Combine(snapshotsRoot, snapshotId), snapshotsRoot);
        if (Directory.Exists(finalSnapshotDir))
        {
            snapshotId = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd_HH-mm-ss_fff");
            finalSnapshotDir = PathSafety.EnsurePathWithinRoot(Path.Combine(snapshotsRoot, snapshotId), snapshotsRoot);
        }

        var stagingDir = PathSafety.EnsurePathWithinRoot(
            Path.Combine(snapshotsRoot, $"_staging_{snapshotId}_{Guid.NewGuid():N}"[..40]),
            snapshotsRoot);

        try
        {
            Directory.CreateDirectory(stagingDir);
            long snapshotBytes = 0;
            int snapshotFiles = 0;

            foreach (var target in snapshotTargets)
            {
                if (!scannedByTarget.TryGetValue(target.Id, out var files))
                    continue;

                var categoryFolder = target.Category == TargetCategory.Saves ? "saves" : "settings";
                var safeTargetId = PathSafety.SanitizeFolderName(target.Id, "target");
                var targetDestRoot = PathSafety.EnsurePathWithinRoot(
                    Path.Combine(stagingDir, categoryFolder, safeTargetId),
                    stagingDir);

                Directory.CreateDirectory(targetDestRoot);

                foreach (var (fileInfo, relativePath) in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var destFile = PathSafety.CombineSafeRelative(targetDestRoot, relativePath);
                    await CopyFileAtomicAsync(fileInfo.FullName, destFile, fileInfo.LastWriteTimeUtc, cancellationToken)
                        .ConfigureAwait(false);

                    snapshotBytes += fileInfo.Length;
                    snapshotFiles++;
                    result.BytesCopied += fileInfo.Length;
                    result.FilesCopied++;
                    report($"Snapshot ({target.Category})", relativePath, fileInfo.Length, 1);
                }
            }

            var snapshotManifest = new SnapshotManifest
            {
                SnapshotId = snapshotId,
                CreatedUtc = DateTimeOffset.UtcNow,
                Completed = true,
                TotalBytes = snapshotBytes,
                FileCount = snapshotFiles,
                Targets = snapshotTargets.Where(t => scannedByTarget.ContainsKey(t.Id)).Select(ToManifestEntry).ToList(),
                TargetFiles = currentFingerprints
            };

            var manifestPath = PathSafety.EnsurePathWithinRoot(Path.Combine(stagingDir, "snapshot.json"), stagingDir);
            SettingsStore.WriteAtomic(manifestPath, JsonSerializer.Serialize(snapshotManifest, JsonOptions));

            // Commit snapshot atomically by moving staging folder into place
            Directory.Move(stagingDir, finalSnapshotDir);

            result.SnapshotCreated = true;
            result.SnapshotId = snapshotId;

            // Prune oldest completed snapshots beyond retention (never prune the newest)
            PruneOldSnapshots(snapshotsRoot, maxSnapshots, result);
        }
        catch
        {
            // Clean up incomplete staging folder; never touch existing completed snapshots
            if (Directory.Exists(stagingDir))
            {
                try { Directory.Delete(stagingDir, recursive: true); } catch { }
            }
            throw;
        }
    }

    private static async Task BackupModTargetsAsync(
        string gameBackupRoot,
        List<BackupTarget> modTargets,
        bool pruneDeletedModFiles,
        GameBackupResult result,
        Action<string, string, long, int> report,
        CancellationToken cancellationToken)
    {
        var modsRoot = PathSafety.EnsurePathWithinRoot(Path.Combine(gameBackupRoot, "mods"), gameBackupRoot);
        Directory.CreateDirectory(modsRoot);

        foreach (var target in modTargets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourcePath = PathSafety.NormalizePath(target.Path);
            if (!Directory.Exists(sourcePath))
            {
                result.Warnings.Add($"Missing mod folder skipped: {sourcePath}");
                continue;
            }

            var safeTargetId = PathSafety.SanitizeFolderName(target.Id, "mods");
            var destRoot = PathSafety.EnsurePathWithinRoot(Path.Combine(modsRoot, safeTargetId), modsRoot);
            Directory.CreateDirectory(destRoot);

            var sourceFiles = EnumerateTargetFiles(sourcePath, target.FilePattern, result.Warnings, cancellationToken);
            var sourceRelativeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (fileInfo, relativePath) in sourceFiles)
            {
                cancellationToken.ThrowIfCancellationRequested();
                sourceRelativeSet.Add(relativePath);

                var destFile = PathSafety.CombineSafeRelative(destRoot, relativePath);
                if (IsUnchanged(fileInfo, destFile))
                {
                    result.FilesSkipped++;
                    continue;
                }

                await CopyFileAtomicAsync(fileInfo.FullName, destFile, fileInfo.LastWriteTimeUtc, cancellationToken)
                    .ConfigureAwait(false);

                result.BytesCopied += fileInfo.Length;
                result.FilesCopied++;
                report("Mirroring Mods", relativePath, fileInfo.Length, 1);
            }

            if (pruneDeletedModFiles)
            {
                PruneDeletedMirrorFiles(destRoot, sourceRelativeSet, result, cancellationToken);
            }
        }
    }

    private static void PruneDeletedMirrorFiles(
        string mirrorRoot,
        HashSet<string> sourceRelativeSet,
        GameBackupResult result,
        CancellationToken cancellationToken)
    {
        if (!Directory.Exists(mirrorRoot))
            return;

        var existingFiles = EnumerateTargetFiles(mirrorRoot, null, result.Warnings, cancellationToken);
        foreach (var (fileInfo, relativePath) in existingFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!sourceRelativeSet.Contains(relativePath))
            {
                var safeFile = PathSafety.EnsurePathWithinRoot(fileInfo.FullName, mirrorRoot);
                try
                {
                    File.Delete(safeFile);
                    result.ModFilesPruned++;
                }
                catch (Exception ex)
                {
                    result.Warnings.Add($"Could not prune removed mod file '{relativePath}': {ex.Message}");
                }
            }
        }

        // Remove empty directories left behind inside mirrorRoot
        RemoveEmptySubdirectories(mirrorRoot, mirrorRoot);
    }

    private static void RemoveEmptySubdirectories(string currentDir, string rootBoundary)
    {
        try
        {
            foreach (var subDir in Directory.GetDirectories(currentDir))
            {
                var info = new DirectoryInfo(subDir);
                if (PathSafety.IsReparsePoint(info))
                    continue;

                RemoveEmptySubdirectories(subDir, rootBoundary);
                if (!Directory.EnumerateFileSystemEntries(subDir).Any())
                {
                    var safeDir = PathSafety.EnsurePathWithinRoot(subDir, rootBoundary);
                    if (!string.Equals(safeDir, PathSafety.NormalizePath(rootBoundary), StringComparison.OrdinalIgnoreCase))
                        Directory.Delete(safeDir, recursive: false);
                }
            }
        }
        catch { }
    }

    private static void PruneOldSnapshots(string snapshotsRoot, int maxSnapshots, GameBackupResult result)
    {
        var completed = GetCompletedSnapshots(snapshotsRoot);
        var keepCount = Math.Max(1, maxSnapshots);
        if (completed.Count <= keepCount)
            return;

        foreach (var stale in completed.Skip(keepCount))
        {
            try
            {
                var safeDir = PathSafety.EnsurePathWithinRoot(stale.FolderPath, snapshotsRoot);
                Directory.Delete(safeDir, recursive: true);
                result.SnapshotsPruned++;
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"Could not prune old snapshot '{stale.Manifest.SnapshotId}': {ex.Message}");
            }
        }
    }

    internal static List<(string FolderPath, SnapshotManifest Manifest)> GetCompletedSnapshots(string snapshotsRoot)
    {
        var list = new List<(string FolderPath, SnapshotManifest Manifest)>();
        if (!Directory.Exists(snapshotsRoot))
            return list;

        string[] dirs;
        try { dirs = Directory.GetDirectories(snapshotsRoot); }
        catch { return list; }

        foreach (var dir in dirs)
        {
            var folderName = Path.GetFileName(dir);
            if (folderName.StartsWith("_staging_", StringComparison.OrdinalIgnoreCase))
                continue;

            var manifestPath = Path.Combine(dir, "snapshot.json");
            if (!File.Exists(manifestPath))
                continue;

            try
            {
                var manifest = JsonSerializer.Deserialize<SnapshotManifest>(File.ReadAllText(manifestPath), JsonOptions);
                if (manifest is not null && manifest.Completed)
                    list.Add((dir, manifest));
            }
            catch { }
        }

        return list.OrderByDescending(x => x.Manifest.CreatedUtc).ToList();
    }

    private static bool SnapshotsMatch(
        Dictionary<string, List<FileSnapshotRecord>> previous,
        Dictionary<string, List<FileSnapshotRecord>> current)
    {
        if (previous.Count != current.Count)
            return false;

        foreach (var (targetId, currentRecords) in current)
        {
            if (!previous.TryGetValue(targetId, out var prevRecords))
                return false;

            if (prevRecords.Count != currentRecords.Count)
                return false;

            for (int i = 0; i < currentRecords.Count; i++)
            {
                var a = prevRecords[i];
                var b = currentRecords[i];
                if (!string.Equals(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase) ||
                    a.SizeBytes != b.SizeBytes ||
                    Math.Abs(a.LastWriteUtcTicks - b.LastWriteUtcTicks) > TimestampToleranceTicks)
                {
                    return false;
                }
            }
        }

        return true;
    }

    internal static bool IsUnchanged(FileInfo source, string destPath)
    {
        if (!File.Exists(destPath))
            return false;

        try
        {
            var dest = new FileInfo(destPath);
            return dest.Length == source.Length &&
                   Math.Abs(dest.LastWriteTimeUtc.Ticks - source.LastWriteTimeUtc.Ticks) <= TimestampToleranceTicks;
        }
        catch
        {
            return false;
        }
    }

    internal static async Task CopyFileAtomicAsync(
        string sourcePath,
        string destPath,
        DateTime lastWriteUtc,
        CancellationToken cancellationToken)
    {
        var destDir = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrEmpty(destDir))
            Directory.CreateDirectory(destDir);

        var tempPath = $"{destPath}.{Guid.NewGuid():N}.naxtmp";
        try
        {
            await using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 128 * 1024, useAsync: true))
            await using (var dst = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024, useAsync: true))
            {
                await src.CopyToAsync(dst, 128 * 1024, cancellationToken).ConfigureAwait(false);
            }

            File.SetLastWriteTimeUtc(tempPath, lastWriteUtc);
            File.Move(tempPath, destPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }

    internal static List<(FileInfo File, string RelativePath)> EnumerateTargetFiles(
        string rootDir,
        string? filePattern,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var results = new List<(FileInfo File, string RelativePath)>();
        var normalizedRoot = PathSafety.NormalizePath(rootDir);
        var patterns = string.IsNullOrWhiteSpace(filePattern)
            ? null
            : filePattern.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var stack = new Stack<string>();
        stack.Push(normalizedRoot);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = stack.Pop();

            DirectoryInfo dirInfo;
            try
            {
                dirInfo = new DirectoryInfo(current);
                if (PathSafety.IsReparsePoint(dirInfo))
                    continue;
            }
            catch (Exception ex)
            {
                warnings.Add($"Skipped inaccessible folder '{current}': {ex.Message}");
                continue;
            }

            try
            {
                if (patterns is null)
                {
                    foreach (var file in dirInfo.EnumerateFiles())
                    {
                        if (PathSafety.IsReparsePoint(file))
                            continue;
                        if (file.Name.EndsWith(".naxtmp", StringComparison.OrdinalIgnoreCase))
                            continue;

                        var rel = Path.GetRelativePath(normalizedRoot, file.FullName);
                        results.Add((file, rel));
                    }

                    foreach (var sub in dirInfo.EnumerateDirectories())
                    {
                        if (!PathSafety.IsReparsePoint(sub))
                            stack.Push(sub.FullName);
                    }
                }
                else
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var pattern in patterns)
                    {
                        foreach (var file in dirInfo.EnumerateFiles(pattern))
                        {
                            if (PathSafety.IsReparsePoint(file))
                                continue;
                            if (seen.Add(file.FullName))
                            {
                                var rel = Path.GetRelativePath(normalizedRoot, file.FullName);
                                results.Add((file, rel));
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Skipped inaccessible entries in '{current}': {ex.Message}");
            }
        }

        return results;
    }

    private static void WriteGameManifest(
        GameProfile game,
        string safeFolderName,
        string gameBackupRoot,
        List<BackupTarget> activeTargets)
    {
        var manifest = new GameBackupManifest
        {
            GameId = game.Id,
            GameName = game.Name,
            Launcher = game.Launcher,
            SafeFolderName = safeFolderName,
            UpdatedUtc = DateTimeOffset.UtcNow,
            Targets = activeTargets.Select(ToManifestEntry).ToList()
        };

        var manifestPath = PathSafety.EnsurePathWithinRoot(Path.Combine(gameBackupRoot, "game-manifest.json"), gameBackupRoot);
        SettingsStore.WriteAtomic(manifestPath, JsonSerializer.Serialize(manifest, JsonOptions));
    }

    private static TargetManifestEntry ToManifestEntry(BackupTarget target) => new()
    {
        TargetId = target.Id,
        Category = target.Category,
        Label = target.Label,
        OriginalPath = PathSafety.NormalizePath(target.Path),
        PortablePath = PathSafety.ToPortableTokenPath(target.Path),
        FilePattern = target.FilePattern
    };
}
