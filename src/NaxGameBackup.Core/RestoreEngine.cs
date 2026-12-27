using System.Text.Json;

namespace NaxGameBackup.Core;

public sealed class RestoreEngine
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public List<BackedUpGameInfo> DiscoverBackups(string backupRoot)
    {
        var games = new List<BackedUpGameInfo>();
        if (string.IsNullOrWhiteSpace(backupRoot) || !Directory.Exists(backupRoot))
            return games;

        var normalizedRoot = PathSafety.NormalizePath(backupRoot);

        string[] subDirs;
        try { subDirs = Directory.GetDirectories(normalizedRoot); }
        catch { return games; }

        foreach (var dir in subDirs)
        {
            var manifestPath = Path.Combine(dir, "game-manifest.json");
            if (!File.Exists(manifestPath))
                continue;

            try
            {
                var manifest = JsonSerializer.Deserialize<GameBackupManifest>(File.ReadAllText(manifestPath), JsonOptions);
                if (manifest is null)
                    continue;

                var snapshotsRoot = Path.Combine(dir, "snapshots");
                var snapshots = BackupEngine.GetCompletedSnapshots(snapshotsRoot)
                    .Select(s => new SnapshotInfo
                    {
                        SnapshotId = s.Manifest.SnapshotId,
                        FolderPath = s.FolderPath,
                        CreatedUtc = s.Manifest.CreatedUtc,
                        FileCount = s.Manifest.FileCount,
                        TotalBytes = s.Manifest.TotalBytes,
                        Targets = s.Manifest.Targets
                    })
                    .ToList();

                var modSnapshotsRoot = Path.Combine(dir, "mod-snapshots");
                var modSnapshots = BackupEngine.GetCompletedSnapshots(modSnapshotsRoot)
                    .Select(s => new SnapshotInfo
                    {
                        SnapshotId = s.Manifest.SnapshotId,
                        FolderPath = s.FolderPath,
                        CreatedUtc = s.Manifest.CreatedUtc,
                        FileCount = s.Manifest.FileCount,
                        TotalBytes = s.Manifest.TotalBytes,
                        Targets = s.Manifest.Targets
                    })
                    .ToList();

                var modsRoot = Path.Combine(dir, "mods");
                var modTargets = manifest.Targets
                    .Where(t => t.Category == TargetCategory.Mods &&
                                Directory.Exists(Path.Combine(modsRoot, PathSafety.SanitizeFolderName(t.TargetId, "mods"))))
                    .ToList();

                games.Add(new BackedUpGameInfo
                {
                    GameId = manifest.GameId,
                    GameName = manifest.GameName,
                    Launcher = manifest.Launcher,
                    BackupFolderPath = dir,
                    UpdatedUtc = manifest.UpdatedUtc,
                    Snapshots = snapshots,
                    ModSnapshots = modSnapshots,
                    ModTargets = modTargets
                });
            }
            catch { }
        }

        return games.OrderBy(g => g.GameName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<RestoreResult> RestoreAsync(
        RestoreRequest request,
        IProgress<BackupProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var result = new RestoreResult();

        try
        {
            var preRestoreBase = string.IsNullOrWhiteSpace(request.PreRestoreRootOverride)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nax-GameBackup", "PreRestore")
                : PathSafety.NormalizePath(request.PreRestoreRootOverride);

            var preRestoreStamp = $"{DateTimeOffset.UtcNow:yyyy-MM-dd_HH-mm-ss_fff}_{Guid.NewGuid().ToString("N")[..6]}";
            var safeGameName = PathSafety.SanitizeFolderName(request.Game.GameName);
            var preRestoreGameDir = PathSafety.EnsurePathWithinRoot(
                Path.Combine(preRestoreBase, safeGameName, preRestoreStamp),
                preRestoreBase);

            // 1. Restore Saves & Settings from selected snapshot
            if ((request.RestoreSaves || request.RestoreSettings) && request.Snapshot is not null)
            {
                foreach (var target in request.Snapshot.Targets)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    if (target.Category == TargetCategory.Saves && !request.RestoreSaves)
                        continue;
                    if (target.Category == TargetCategory.Settings && !request.RestoreSettings)
                        continue;

                    var categoryFolder = target.Category == TargetCategory.Saves ? "saves" : "settings";
                    var safeTargetId = PathSafety.SanitizeFolderName(target.TargetId, "target");
                    var sourceDir = PathSafety.EnsurePathWithinRoot(
                        Path.Combine(request.Snapshot.FolderPath, categoryFolder, safeTargetId),
                        request.Snapshot.FolderPath);

                    if (!Directory.Exists(sourceDir))
                        continue;

                    var destinationDir = ResolveRestoreDestination(target);

                    // Mandatory safety backup before overwriting existing Saves or Settings
                    if (Directory.Exists(destinationDir) && Directory.EnumerateFileSystemEntries(destinationDir).Any())
                    {
                        var safetyTargetDir = PathSafety.EnsurePathWithinRoot(
                            Path.Combine(preRestoreGameDir, categoryFolder, safeTargetId),
                            preRestoreGameDir);

                        await CopyDirectoryFilesAsync(
                            destinationDir,
                            safetyTargetDir,
                            target.FilePattern,
                            result.Warnings,
                            cancellationToken).ConfigureAwait(false);

                        result.PreRestoreBackupPath = preRestoreGameDir;
                    }

                    Directory.CreateDirectory(destinationDir);
                    var files = BackupEngine.EnumerateTargetFiles(sourceDir, null, result.Warnings, cancellationToken);
                    foreach (var (fileInfo, relativePath) in files)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var destFile = PathSafety.CombineSafeRelative(destinationDir, relativePath);
                        await BackupEngine.CopyFileAtomicAsync(fileInfo.FullName, destFile, fileInfo.LastWriteTimeUtc, cancellationToken)
                            .ConfigureAwait(false);

                        result.FilesRestored++;
                        result.BytesRestored += fileInfo.Length;
                        progress?.Report(new BackupProgress
                        {
                            CurrentGame = request.Game.GameName,
                            CurrentAction = $"Restoring {target.Category}",
                            CurrentFile = relativePath,
                            BytesCopied = result.BytesRestored,
                            FilesCopied = result.FilesRestored
                        });
                    }
                }
            }

            // 2. Restore Mods from selected versioned mod snapshot (or legacy mirror fallback)
            if (request.RestoreMods)
            {
                var selectedModSnapshot = request.ModSnapshot ?? request.Game.ModSnapshots.FirstOrDefault();
                var modBaseRoot = selectedModSnapshot is not null
                    ? selectedModSnapshot.FolderPath
                    : PathSafety.EnsurePathWithinRoot(
                        Path.Combine(request.Game.BackupFolderPath, "mods"),
                        request.Game.BackupFolderPath);

                var targetsToRestore = selectedModSnapshot is not null
                    ? selectedModSnapshot.Targets
                    : request.Game.ModTargets;

                foreach (var target in targetsToRestore)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var safeTargetId = PathSafety.SanitizeFolderName(target.TargetId, "mods");
                    var sourceDir = PathSafety.EnsurePathWithinRoot(Path.Combine(modBaseRoot, safeTargetId), modBaseRoot);
                    if (!Directory.Exists(sourceDir))
                        continue;

                    var destinationDir = ResolveRestoreDestination(target);
                    Directory.CreateDirectory(destinationDir);

                    var files = BackupEngine.EnumerateTargetFiles(sourceDir, null, result.Warnings, cancellationToken);
                    foreach (var (fileInfo, relativePath) in files)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var destFile = PathSafety.CombineSafeRelative(destinationDir, relativePath);
                        if (BackupEngine.IsUnchanged(fileInfo, destFile))
                            continue;

                        await BackupEngine.CopyFileAtomicAsync(fileInfo.FullName, destFile, fileInfo.LastWriteTimeUtc, cancellationToken)
                            .ConfigureAwait(false);

                        result.FilesRestored++;
                        result.BytesRestored += fileInfo.Length;
                        progress?.Report(new BackupProgress
                        {
                            CurrentGame = request.Game.GameName,
                            CurrentAction = "Restoring Mods",
                            CurrentFile = relativePath,
                            BytesCopied = result.BytesRestored,
                            FilesCopied = result.FilesRestored
                        });
                    }
                }
            }

            result.Succeeded = true;
        }
        catch (OperationCanceledException)
        {
            result.Succeeded = false;
            result.ErrorMessage = "Restore cancelled.";
        }
        catch (Exception ex)
        {
            result.Succeeded = false;
            result.ErrorMessage = ex.Message;
        }

        return result;
    }

    private static string ResolveRestoreDestination(TargetManifestEntry target)
    {
        var raw = !string.IsNullOrWhiteSpace(target.PortablePath)
            ? PathSafety.ExpandPortableTokenPath(target.PortablePath)
            : target.OriginalPath;

        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('%') || !Path.IsPathRooted(raw))
            throw new InvalidOperationException($"Invalid or unexpanded restore destination path: '{raw}'.");

        return PathSafety.NormalizePath(raw);
    }

    private static async Task CopyDirectoryFilesAsync(
        string sourceDir,
        string destDir,
        string? filePattern,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(destDir);
        var files = BackupEngine.EnumerateTargetFiles(sourceDir, filePattern, warnings, cancellationToken);
        foreach (var (fileInfo, relativePath) in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destFile = PathSafety.CombineSafeRelative(destDir, relativePath);
            await BackupEngine.CopyFileAtomicAsync(fileInfo.FullName, destFile, fileInfo.LastWriteTimeUtc, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
