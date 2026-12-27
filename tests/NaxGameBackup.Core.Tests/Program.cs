using NaxGameBackup.Core;

namespace NaxGameBackup.Core.Tests;

internal static class Program
{
    private sealed record TestCase(string Suite, string Name, string Description, Func<Task> Run);

    public static async Task<int> Main()
    {
        var tests = new List<TestCase>
        {
            new("BackupEngineTests", "backup_creates_versioned_snapshot_for_saves_and_settings_and_leaves_source_untouched",
                "Backing up saves and settings creates a completed versioned snapshot without modifying source files.",
                BackupCreatesSnapshotAndLeavesSourceUntouchedAsync),

            new("BackupEngineTests", "backup_skips_new_snapshot_when_saves_unchanged_and_creates_one_on_change",
                "Running a second backup with unchanged saves skips creating a duplicate snapshot, while editing a save creates a second snapshot.",
                BackupSkipsUnchangedAndSnapshotsOnChangeAsync),

            new("BackupEngineTests", "backup_prunes_oldest_snapshots_beyond_retention_and_keeps_newest",
                "When snapshot count exceeds MaxSnapshotsPerGame, oldest snapshots are pruned while the newest completed snapshots remain intact.",
                BackupPrunesOldestSnapshotsBeyondRetentionAsync),

            new("BackupEngineTests", "backup_creates_versioned_mod_snapshots_with_hardlinks_and_prunes_old_versions",
                "Mod backups create timestamped versioned snapshots, skip unchanged runs, hardlink unchanged files, and preserve older versions.",
                BackupCreatesVersionedModSnapshotsAsync),

            new("BackupEngineTests", "backup_rejects_overlapping_source_and_destination_paths",
                "A backup fails safely when the destination backup root overlaps a source folder.",
                BackupRejectsOverlappingPathsAsync),

            new("BackupEngineTests", "backup_cancellation_leaves_previous_completed_snapshot_intact",
                "Cancelling a backup mid-run removes staging leftovers and leaves previously completed snapshots untouched.",
                BackupCancellationLeavesPreviousSnapshotIntactAsync),

            new("RestoreEngineTests", "restore_saves_and_settings_creates_prerestore_safety_copy_before_overwriting",
                "Restoring saves and settings creates a local pre-restore safety backup before overwriting existing files.",
                RestoreCreatesPreRestoreSafetyCopyAsync),

            new("RestoreEngineTests", "restore_mods_restores_mirrored_files_to_original_location",
                "Restoring mods from the incremental mirror copies missing or modified mod files back to the game mod folder.",
                RestoreModsRestoresMirroredFilesAsync),

            new("PathSafetyTests", "path_safety_blocks_traversal_and_sanitizes_reserved_windows_names",
                "PathSafety rejects parent directory traversal segments and sanitizes reserved Windows device names.",
                PathSafetyBlocksTraversalAndSanitizesNamesAsync),

            new("DiscoveryTests", "steam_vdf_and_acf_parsers_extract_libraries_and_game_metadata",
                "Steam libraryfolders.vdf and appmanifest.acf parsers extract library paths, app IDs, names, and install folders.",
                SteamParsersExtractMetadataAsync),

            new("SettingsStoreTests", "settings_and_history_persist_atomically_across_reloads",
                "SettingsStore saves and reloads settings and backup history entries cleanly without leaving temp files.",
                SettingsAndHistoryPersistAtomicallyAsync),

            new("SettingsStoreTests", "backup_run_lock_prevents_concurrent_runs",
                "Acquiring the cross-process backup run lock blocks a second concurrent acquisition until the first is released.",
                BackupRunLockPreventsConcurrentRunsAsync),

            new("TargetStatsTests", "target_stats_counts_actual_files_and_bytes_per_category",
                "TargetStatsCalculator counts actual files and byte sizes per category rather than folder counts.",
                TargetStatsCountsActualFilesAndBytesAsync),

            new("BackupEngineTests", "backup_respects_category_toggles_for_saves_settings_and_mods",
                "BackupEngine includes only categories enabled by BackupSaves, BackupSettings, and BackupMods.",
                BackupRespectsCategoryTogglesAsync),

            new("TargetStatsTests", "wow_addon_counter_groups_submodules_into_single_addons",
                "WoW AddOn counter collapses DBM, HandyNotes, RaiderIO, Details, and BtWQuests submodules into logical addon counts.",
                WowAddOnCounterGroupsSubmodulesAsync)
        };

        int passed = 0;
        int failed = 0;

        foreach (var test in tests)
        {
            try
            {
                await test.Run();
                Console.WriteLine($"PASS | {test.Suite}::{test.Name} | {test.Description}");
                passed++;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"FAIL | {test.Suite}::{test.Name} | {test.Description} -> {ex.Message}");
                failed++;
            }
        }

        Console.WriteLine($"SUMMARY: {passed} passed, {failed} failed.");
        return failed == 0 ? 0 : 1;
    }

    private static string CreateTempDir(string tag)
    {
        var path = Path.Combine(Path.GetTempPath(), "NaxGameBackupTests", $"{tag}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void CleanupDir(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch { }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static async Task BackupCreatesSnapshotAndLeavesSourceUntouchedAsync()
    {
        var root = CreateTempDir("snap1");
        try
        {
            var savesDir = Path.Combine(root, "src", "saves");
            var settingsDir = Path.Combine(root, "src", "settings");
            var backupRoot = Path.Combine(root, "external");
            Directory.CreateDirectory(savesDir);
            Directory.CreateDirectory(settingsDir);

            var saveFile = Path.Combine(savesDir, "slot1.sav");
            var cfgFile = Path.Combine(settingsDir, "user.ini");
            await File.WriteAllTextAsync(saveFile, "save-v1");
            await File.WriteAllTextAsync(cfgFile, "fov=95");
            var originalTimestamp = File.GetLastWriteTimeUtc(saveFile);

            var game = new GameProfile
            {
                Id = "game01",
                Name = "Test RPG",
                Launcher = GameLauncher.Steam,
                Targets =
                [
                    new BackupTarget { Id = "t_saves", Category = TargetCategory.Saves, Label = "Saves", Path = savesDir },
                    new BackupTarget { Id = "t_cfg", Category = TargetCategory.Settings, Label = "Config", Path = settingsDir }
                ]
            };

            var settings = new AppSettings { BackupRootPath = backupRoot, MaxSnapshotsPerGame = 5 };
            var engine = new BackupEngine();
            var summary = await engine.RunBackupAsync(settings, [game], backupRoot);

            Assert(summary.SucceededCount == 1 && summary.FailedCount == 0, "Expected 1 succeeded game.");
            Assert(summary.Results[0].SnapshotCreated, "Expected snapshot to be created.");
            Assert(await File.ReadAllTextAsync(saveFile) == "save-v1", "Source save file must remain unchanged.");
            Assert(File.GetLastWriteTimeUtc(saveFile) == originalTimestamp, "Source save timestamp must remain unchanged.");

            var discovered = new RestoreEngine().DiscoverBackups(backupRoot);
            Assert(discovered.Count == 1, "Expected 1 backed-up game on external drive.");
            Assert(discovered[0].Snapshots.Count == 1, "Expected 1 completed snapshot.");
            Assert(discovered[0].Snapshots[0].FileCount == 2, "Expected 2 files in snapshot.");
        }
        finally { CleanupDir(root); }
    }

    private static async Task BackupSkipsUnchangedAndSnapshotsOnChangeAsync()
    {
        var root = CreateTempDir("dedup");
        try
        {
            var savesDir = Path.Combine(root, "src", "saves");
            var backupRoot = Path.Combine(root, "external");
            Directory.CreateDirectory(savesDir);
            var saveFile = Path.Combine(savesDir, "autosave.sav");
            await File.WriteAllTextAsync(saveFile, "state-1");

            var game = new GameProfile
            {
                Id = "game02",
                Name = "Dedup Game",
                Targets = [new BackupTarget { Id = "t_saves", Category = TargetCategory.Saves, Path = savesDir }]
            };
            var settings = new AppSettings { BackupRootPath = backupRoot, MaxSnapshotsPerGame = 5 };
            var engine = new BackupEngine();

            var run1 = await engine.RunBackupAsync(settings, [game], backupRoot);
            Assert(run1.Results[0].SnapshotCreated, "First backup must create a snapshot.");

            var run2 = await engine.RunBackupAsync(settings, [game], backupRoot);
            Assert(!run2.Results[0].SnapshotCreated, "Second backup with unchanged files should skip creating a duplicate snapshot.");

            await Task.Delay(50);
            await File.WriteAllTextAsync(saveFile, "state-2-longer-content");
            File.SetLastWriteTimeUtc(saveFile, DateTime.UtcNow.AddSeconds(5));

            var run3 = await engine.RunBackupAsync(settings, [game], backupRoot);
            Assert(run3.Results[0].SnapshotCreated, "Third backup after modification must create a new snapshot.");

            var backups = new RestoreEngine().DiscoverBackups(backupRoot);
            Assert(backups[0].Snapshots.Count == 2, $"Expected 2 snapshots, found {backups[0].Snapshots.Count}.");
        }
        finally { CleanupDir(root); }
    }

    private static async Task BackupPrunesOldestSnapshotsBeyondRetentionAsync()
    {
        var root = CreateTempDir("prune");
        try
        {
            var savesDir = Path.Combine(root, "src", "saves");
            var backupRoot = Path.Combine(root, "external");
            Directory.CreateDirectory(savesDir);
            var saveFile = Path.Combine(savesDir, "progress.sav");

            var game = new GameProfile
            {
                Id = "game03",
                Name = "Retention Game",
                Targets = [new BackupTarget { Id = "t_saves", Category = TargetCategory.Saves, Path = savesDir }]
            };
            var settings = new AppSettings { BackupRootPath = backupRoot, MaxSnapshotsPerGame = 2 };
            var engine = new BackupEngine();

            for (int i = 1; i <= 4; i++)
            {
                await File.WriteAllTextAsync(saveFile, $"version-{i}-" + new string('x', i * 10));
                File.SetLastWriteTimeUtc(saveFile, DateTime.UtcNow.AddSeconds(i * 10));
                await engine.RunBackupAsync(settings, [game], backupRoot, forceSnapshot: true);
                await Task.Delay(25);
            }

            var backups = new RestoreEngine().DiscoverBackups(backupRoot);
            Assert(backups[0].Snapshots.Count == 2, $"Expected retention to keep 2 snapshots, found {backups[0].Snapshots.Count}.");
        }
        finally { CleanupDir(root); }
    }

    private static async Task BackupCreatesVersionedModSnapshotsAsync()
    {
        var root = CreateTempDir("mods_ver");
        try
        {
            var modsDir = Path.Combine(root, "src", "mods");
            var backupRoot = Path.Combine(root, "external");
            Directory.CreateDirectory(modsDir);

            var modA = Path.Combine(modsDir, "modA.archive");
            var modB = Path.Combine(modsDir, "modB.archive");
            await File.WriteAllTextAsync(modA, "archive-A-v1");
            await File.WriteAllTextAsync(modB, "archive-B-v1");

            var game = new GameProfile
            {
                Id = "game04",
                Name = "Modded Game",
                Targets = [new BackupTarget { Id = "t_mods", Category = TargetCategory.Mods, Path = modsDir }]
            };
            var settings = new AppSettings { BackupRootPath = backupRoot, MaxSnapshotsPerGame = 5 };
            var engine = new BackupEngine();

            // Run 1: creates mod snapshot v1
            var run1 = await engine.RunBackupAsync(settings, [game], backupRoot);
            Assert(run1.Results[0].FilesCopied == 2, "First mod snapshot should copy 2 files.");

            // Run 2: unchanged mods -> no new snapshot created
            var run2 = await engine.RunBackupAsync(settings, [game], backupRoot);
            Assert(run2.Results[0].FilesCopied == 0 && run2.Results[0].FilesSkipped == 2, "Second unchanged mod run should skip.");

            // Run 3: update modB -> creates mod snapshot v2, hardlinks unchanged modA, preserves old modB in v1
            await Task.Delay(50);
            await File.WriteAllTextAsync(modB, "archive-B-v2-updated");
            File.SetLastWriteTimeUtc(modB, DateTime.UtcNow.AddSeconds(5));
            var run3 = await engine.RunBackupAsync(settings, [game], backupRoot);
            Assert(run3.Results[0].FilesCopied == 1 && run3.Results[0].FilesSkipped == 1,
                $"Expected 1 copied and 1 hardlinked/skipped on v2, got copied={run3.Results[0].FilesCopied}, skipped={run3.Results[0].FilesSkipped}.");

            var restoreEngine = new RestoreEngine();
            var backups = restoreEngine.DiscoverBackups(backupRoot);
            Assert(backups[0].ModSnapshots.Count == 2, $"Expected 2 mod snapshots, got {backups[0].ModSnapshots.Count}.");

            // Restore from older v1 snapshot -> modB should roll back to "archive-B-v1"
            var olderV1 = backups[0].ModSnapshots[^1];
            var restoreRes = await restoreEngine.RestoreAsync(new RestoreRequest
            {
                Game = backups[0],
                ModSnapshot = olderV1,
                RestoreSaves = false,
                RestoreSettings = false,
                RestoreMods = true
            });
            Assert(restoreRes.Succeeded, $"Mod version rollback failed: {restoreRes.ErrorMessage}");
            Assert(await File.ReadAllTextAsync(modB) == "archive-B-v1", "Rolling back to mod snapshot v1 must restore old modB content.");
        }
        finally { CleanupDir(root); }
    }

    private static async Task BackupRejectsOverlappingPathsAsync()
    {
        var root = CreateTempDir("overlap");
        try
        {
            var savesDir = Path.Combine(root, "game", "saves");
            var nestedBackup = Path.Combine(savesDir, "backup_inside_source");
            Directory.CreateDirectory(savesDir);
            Directory.CreateDirectory(nestedBackup);

            var game = new GameProfile
            {
                Id = "game05",
                Name = "Overlap Game",
                Targets = [new BackupTarget { Id = "t_saves", Category = TargetCategory.Saves, Path = savesDir }]
            };
            var settings = new AppSettings { BackupRootPath = nestedBackup };
            var summary = await new BackupEngine().RunBackupAsync(settings, [game], nestedBackup);

            Assert(summary.FailedCount == 1, "Backup with overlapping destination inside source must fail.");
            Assert(summary.Results[0].ErrorMessage!.Contains("overlaps", StringComparison.OrdinalIgnoreCase),
                "Error message should explain the path overlap.");
        }
        finally { CleanupDir(root); }
    }

    private static async Task BackupCancellationLeavesPreviousSnapshotIntactAsync()
    {
        var root = CreateTempDir("cancel");
        try
        {
            var savesDir = Path.Combine(root, "src", "saves");
            var backupRoot = Path.Combine(root, "external");
            Directory.CreateDirectory(savesDir);
            await File.WriteAllTextAsync(Path.Combine(savesDir, "s1.sav"), "good-save");

            var game = new GameProfile
            {
                Id = "game06",
                Name = "Cancel Game",
                Targets = [new BackupTarget { Id = "t_saves", Category = TargetCategory.Saves, Path = savesDir }]
            };
            var settings = new AppSettings { BackupRootPath = backupRoot };
            var engine = new BackupEngine();

            var first = await engine.RunBackupAsync(settings, [game], backupRoot);
            Assert(first.SucceededCount == 1, "Initial backup must succeed.");

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var cancelled = await engine.RunBackupAsync(settings, [game], backupRoot, forceSnapshot: true, cancellationToken: cts.Token);
            Assert(cancelled.Cancelled, "Cancelled run must report Cancelled = true.");

            var backups = new RestoreEngine().DiscoverBackups(backupRoot);
            Assert(backups.Count == 1 && backups[0].Snapshots.Count == 1, "Previous completed snapshot must remain intact.");
        }
        finally { CleanupDir(root); }
    }

    private static async Task RestoreCreatesPreRestoreSafetyCopyAsync()
    {
        var root = CreateTempDir("restore_saves");
        try
        {
            var savesDir = Path.Combine(root, "src", "saves");
            var backupRoot = Path.Combine(root, "external");
            var preRestoreRoot = Path.Combine(root, "prerestore");
            Directory.CreateDirectory(savesDir);

            var saveFile = Path.Combine(savesDir, "hero.sav");
            await File.WriteAllTextAsync(saveFile, "clean-backup-state");

            var game = new GameProfile
            {
                Id = "game07",
                Name = "Restore Test",
                Targets = [new BackupTarget { Id = "t_saves", Category = TargetCategory.Saves, Path = savesDir }]
            };
            var settings = new AppSettings { BackupRootPath = backupRoot };
            await new BackupEngine().RunBackupAsync(settings, [game], backupRoot);

            // Corrupt/modify local save
            await File.WriteAllTextAsync(saveFile, "corrupted-local-state");

            var restoreEngine = new RestoreEngine();
            var backups = restoreEngine.DiscoverBackups(backupRoot);
            var restoreResult = await restoreEngine.RestoreAsync(new RestoreRequest
            {
                Game = backups[0],
                Snapshot = backups[0].Snapshots[0],
                RestoreSaves = true,
                RestoreSettings = true,
                RestoreMods = false,
                PreRestoreRootOverride = preRestoreRoot
            });

            Assert(restoreResult.Succeeded, $"Restore should succeed: {restoreResult.ErrorMessage}");
            Assert(await File.ReadAllTextAsync(saveFile) == "clean-backup-state", "Local save should be restored to backup state.");
            Assert(!string.IsNullOrWhiteSpace(restoreResult.PreRestoreBackupPath) && Directory.Exists(restoreResult.PreRestoreBackupPath),
                "Pre-restore safety copy directory must exist.");

            var safetyCopy = Directory.GetFiles(restoreResult.PreRestoreBackupPath!, "hero.sav", SearchOption.AllDirectories).FirstOrDefault();
            Assert(safetyCopy is not null && await File.ReadAllTextAsync(safetyCopy) == "corrupted-local-state",
                "Pre-restore safety copy must preserve the overwritten local save.");
        }
        finally { CleanupDir(root); }
    }

    private static async Task RestoreModsRestoresMirroredFilesAsync()
    {
        var root = CreateTempDir("restore_mods");
        try
        {
            var modsDir = Path.Combine(root, "src", "mods");
            var backupRoot = Path.Combine(root, "external");
            Directory.CreateDirectory(modsDir);

            var modFile = Path.Combine(modsDir, "pak0.pak");
            await File.WriteAllTextAsync(modFile, "mod-payload-v1");

            var game = new GameProfile
            {
                Id = "game08",
                Name = "Mod Restore Test",
                Targets = [new BackupTarget { Id = "t_mods", Category = TargetCategory.Mods, Path = modsDir }]
            };
            await new BackupEngine().RunBackupAsync(new AppSettings { BackupRootPath = backupRoot }, [game], backupRoot);

            File.Delete(modFile);
            Assert(!File.Exists(modFile), "Mod file should be deleted before restore.");

            var restoreEngine = new RestoreEngine();
            var backups = restoreEngine.DiscoverBackups(backupRoot);
            var res = await restoreEngine.RestoreAsync(new RestoreRequest
            {
                Game = backups[0],
                RestoreSaves = false,
                RestoreSettings = false,
                RestoreMods = true
            });

            Assert(res.Succeeded && res.FilesRestored == 1, "Mod restore should restore 1 file.");
            Assert(await File.ReadAllTextAsync(modFile) == "mod-payload-v1", "Restored mod file content must match backup.");
        }
        finally { CleanupDir(root); }
    }

    private static Task PathSafetyBlocksTraversalAndSanitizesNamesAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "NaxPathSafetyRoot");
        bool threw = false;
        try
        {
            PathSafety.CombineSafeRelative(root, @"..\escape.txt");
        }
        catch (InvalidOperationException)
        {
            threw = true;
        }
        Assert(threw, "CombineSafeRelative must throw on parent traversal segment.");

        Assert(PathSafety.SanitizeFolderName("CON") == "Game", "Reserved Windows name CON must be sanitized.");
        Assert(PathSafety.SanitizeFolderName("Cyberpunk: 2077?") == "Cyberpunk_ 2077_", "Invalid filename characters must be sanitized.");
        return Task.CompletedTask;
    }

    private static Task SteamParsersExtractMetadataAsync()
    {
        const string vdf = """
            "libraryfolders"
            {
                "0"
                {
                    "path"		"C:\\Program Files (x86)\\Steam"
                }
                "1"
                {
                    "path"		"E:\\SteamLibrary"
                }
            }
            """;

        var libs = GameDiscoveryService.ParseSteamLibraryFolders(vdf);
        Assert(libs.Count == 2 && libs[1] == @"E:\SteamLibrary", "Expected 2 Steam libraries including E:\\SteamLibrary.");

        const string acf = """
            "AppState"
            {
                "appid"		"1091500"
                "name"		"Cyberpunk 2077"
                "installdir"		"Cyberpunk 2077"
            }
            """;

        var (appId, name, installDir) = GameDiscoveryService.ParseSteamAppManifest(acf);
        Assert(appId == "1091500" && name == "Cyberpunk 2077" && installDir == "Cyberpunk 2077",
            "Expected Steam ACF parser to extract appid, name, and installdir.");
        return Task.CompletedTask;
    }

    private static Task SettingsAndHistoryPersistAtomicallyAsync()
    {
        var root = CreateTempDir("settings");
        try
        {
            var store = new SettingsStore(root);
            var settings = new AppSettings
            {
                BackupRootPath = @"G:\Nax-GameBackups",
                MaxSnapshotsPerGame = 12,
                AutoBackupOnDriveConnect = true
            };
            store.SaveSettings(settings);
            var loaded = store.LoadSettings();
            Assert(loaded.BackupRootPath == @"G:\Nax-GameBackups" && loaded.MaxSnapshotsPerGame == 12 && loaded.AutoBackupOnDriveConnect,
                "Loaded settings must match saved settings.");

            store.AppendHistory(new BackupHistoryEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Trigger = "Manual",
                Summary = "Test entry"
            });
            var history = store.LoadHistory();
            Assert(history.Count == 1 && history[0].Summary == "Test entry", "History entry must persist.");
            Assert(Directory.GetFiles(root, "*.tmp").Length == 0, "No temporary files should remain after atomic save.");
        }
        finally { CleanupDir(root); }
        return Task.CompletedTask;
    }

    private static Task BackupRunLockPreventsConcurrentRunsAsync()
    {
        using var first = SettingsStore.TryAcquireBackupRunLock(TimeSpan.Zero);
        Assert(first is not null, "First backup run lock acquisition must succeed.");

        // A Mutex is re-entrant on the same OS thread, so test contention from a dedicated OS thread.
        bool secondAcquired = true;
        var thread = new Thread(() =>
        {
            using var second = SettingsStore.TryAcquireBackupRunLock(TimeSpan.Zero);
            secondAcquired = second is not null;
        });
        thread.Start();
        thread.Join();

        Assert(!secondAcquired, "Second thread must not acquire the backup run lock while held.");
        return Task.CompletedTask;
    }

    private static async Task TargetStatsCountsActualFilesAndBytesAsync()
    {
        var root = CreateTempDir("stats");
        try
        {
            var savesDir = Path.Combine(root, "saves");
            var modsDir = Path.Combine(root, "mods");
            Directory.CreateDirectory(savesDir);
            Directory.CreateDirectory(Path.Combine(modsDir, "sub"));

            await File.WriteAllTextAsync(Path.Combine(savesDir, "s1.sav"), "12345");
            await File.WriteAllTextAsync(Path.Combine(savesDir, "s2.sav"), "1234567890");
            await File.WriteAllTextAsync(Path.Combine(modsDir, "m1.archive"), "mod1");
            await File.WriteAllTextAsync(Path.Combine(modsDir, "sub", "m2.lua"), "mod2");
            await File.WriteAllTextAsync(Path.Combine(modsDir, "sub", "m3.lua"), "mod3");

            var profile = new GameProfile
            {
                Name = "Stats Game",
                Targets =
                [
                    new BackupTarget { Category = TargetCategory.Saves, Path = savesDir, Enabled = true },
                    new BackupTarget { Category = TargetCategory.Mods, Path = modsDir, Enabled = true }
                ]
            };

            var stats = TargetStatsCalculator.Compute(profile);
            Assert(stats.Saves.FolderCount == 1 && stats.Saves.FileCount == 2 && stats.Saves.TotalBytes == 15,
                $"Expected 2 save files (15 bytes), got {stats.Saves.FileCount} ({stats.Saves.TotalBytes}).");
            Assert(stats.Mods.FolderCount == 1 && stats.Mods.FileCount == 3 && stats.Mods.TotalBytes == 12 && stats.Mods.ModCount == 2,
                $"Expected 3 mod files (12 bytes) and 2 mods (m1.archive + sub folder), got {stats.Mods.FileCount} files, {stats.Mods.ModCount} mods.");
            Assert(stats.FormatSummary().Contains("Saves: 15 B (2 files)") && stats.FormatSummary().Contains("Mods: 2 mods (12 B)"),
                $"Unexpected summary text: {stats.FormatSummary()}");
        }
        finally { CleanupDir(root); }
    }

    private static async Task BackupRespectsCategoryTogglesAsync()
    {
        var root = CreateTempDir("scope");
        try
        {
            var savesDir = Path.Combine(root, "src", "saves");
            var settingsDir = Path.Combine(root, "src", "settings");
            var modsDir = Path.Combine(root, "src", "mods");
            var backupRoot = Path.Combine(root, "external");
            Directory.CreateDirectory(savesDir);
            Directory.CreateDirectory(settingsDir);
            Directory.CreateDirectory(modsDir);

            await File.WriteAllTextAsync(Path.Combine(savesDir, "s1.sav"), "save");
            await File.WriteAllTextAsync(Path.Combine(settingsDir, "user.ini"), "fov=100");
            await File.WriteAllTextAsync(Path.Combine(modsDir, "m1.pak"), "mod");

            var game = new GameProfile
            {
                Id = "scope01",
                Name = "Scope Game",
                Targets =
                [
                    new BackupTarget { Id = "t_saves", Category = TargetCategory.Saves, Path = savesDir },
                    new BackupTarget { Id = "t_cfg", Category = TargetCategory.Settings, Path = settingsDir },
                    new BackupTarget { Id = "t_mods", Category = TargetCategory.Mods, Path = modsDir }
                ]
            };

            var settings = new AppSettings
            {
                BackupRootPath = backupRoot,
                BackupSaves = false,
                BackupSettings = true,
                BackupMods = false
            };

            var summary = await new BackupEngine().RunBackupAsync(settings, [game], backupRoot);
            Assert(summary.SucceededCount == 1 && summary.TotalFilesCopied == 1,
                $"Expected only the 1 settings file to be copied, got {summary.TotalFilesCopied}.");

            var backups = new RestoreEngine().DiscoverBackups(backupRoot);
            Assert(backups.Count == 1 && !backups[0].HasModBackup, "Mods should not be backed up when BackupMods is false.");
            Assert(backups[0].Snapshots.Count == 1 && backups[0].Snapshots[0].Targets.All(t => t.Category == TargetCategory.Settings),
                "Snapshot should contain only Settings when BackupSaves is false.");
        }
        finally { CleanupDir(root); }
    }

    private static Task WowAddOnCounterGroupsSubmodulesAsync()
    {
        string[] folders =
        [
            "Blizzard_CombatLog",
            "DBM-Core", "DBM-Azeroth", "DBM-Raids-Midnight", "DBM-GUI",
            "Details", "Details_TinyThreat", "Details_Compare2",
            "HandyNotes", "HandyNotes_Dragonflight", "HandyNotes_TheWarWithin",
            "BtWQuests", "BtWQuestsDragonflight", "BtWQuestsLegion",
            "RaiderIO", "RaiderIO_DB_EU_M", "RaiderIO_DB_US_R",
            "Auctionator", "TomTom"
        ];

        var count = TargetStatsCalculator.CountGroupedAddOnNames(folders);
        Assert(count == 7, $"Expected 7 logical addons (DBM, Details, HandyNotes, BtWQuests, RaiderIO, Auctionator, TomTom), got {count}.");
        return Task.CompletedTask;
    }
}
