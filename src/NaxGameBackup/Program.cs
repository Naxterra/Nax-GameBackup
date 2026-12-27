using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using NaxGameBackup.Core;

namespace NaxGameBackup;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Any(a => string.Equals(a, "--uninstall-cleanup", StringComparison.OrdinalIgnoreCase)))
        {
            TaskSchedulerService.RemoveSchedule();
            return 0;
        }

        if (args.Any(a => string.Equals(a, "--scan-only", StringComparison.OrdinalIgnoreCase)))
        {
            var store = new SettingsStore();
            var settings = store.LoadSettings();
            settings.Games = new GameDiscoveryService().DiscoverGames(settings.Games);
            store.SaveSettings(settings);
            return 0;
        }

        if (args.Any(a => string.Equals(a, "--backup-all", StringComparison.OrdinalIgnoreCase)))
        {
            return RunHeadlessBackupAsync().GetAwaiter().GetResult();
        }

        using var appMutex = new Mutex(false, "Nax-GameBackup-AppMutex");
        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
            SynchronizationContext.SetSynchronizationContext(context);
            new App();
        });

        return 0;
    }

    private static async Task<int> RunHeadlessBackupAsync()
    {
        var store = new SettingsStore();
        using var runLock = SettingsStore.TryAcquireBackupRunLock(TimeSpan.FromSeconds(1));
        if (runLock is null)
        {
            store.AppendHistory(new BackupHistoryEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Trigger = "Scheduled",
                Summary = "Skipped: another backup is already running."
            });
            return 0;
        }

        var settings = store.LoadSettings();

        var resolvedRoot = DriveService.ResolveBackupRoot(settings);
        if (string.IsNullOrWhiteSpace(resolvedRoot))
        {
            store.AppendHistory(new BackupHistoryEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Trigger = "Scheduled",
                BackupRootPath = settings.BackupRootPath,
                Summary = "Skipped: configured external backup drive is not connected."
            });
            return 2;
        }

        var enabledGames = settings.Games.Where(g => g.Enabled).ToList();
        if (enabledGames.Count == 0)
        {
            store.AppendHistory(new BackupHistoryEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Trigger = "Scheduled",
                BackupRootPath = resolvedRoot,
                Summary = "Skipped: no enabled games configured."
            });
            return 0;
        }

        try
        {
            var engine = new BackupEngine();
            var summary = await engine.RunBackupAsync(settings, enabledGames, resolvedRoot).ConfigureAwait(false);
            settings.LastAutoBackupUtc = DateTimeOffset.UtcNow;
            store.SaveSettings(settings);

            store.AppendHistory(new BackupHistoryEntry
            {
                TimestampUtc = summary.FinishedUtc,
                Trigger = "Scheduled",
                BackupRootPath = summary.BackupRootPath,
                GamesSucceeded = summary.SucceededCount,
                GamesFailed = summary.FailedCount,
                FilesCopied = summary.TotalFilesCopied,
                BytesCopied = summary.TotalBytesCopied,
                Cancelled = summary.Cancelled,
                Summary = $"{summary.SucceededCount} succeeded, {summary.FailedCount} failed, {summary.TotalFilesCopied} files ({ExternalDriveInfo.FormatBytes(summary.TotalBytesCopied)})."
            });

            return summary.FailedCount == 0 ? 0 : 1;
        }
        catch (Exception ex)
        {
            store.AppendHistory(new BackupHistoryEntry
            {
                TimestampUtc = DateTimeOffset.UtcNow,
                Trigger = "Scheduled",
                BackupRootPath = resolvedRoot,
                GamesFailed = enabledGames.Count,
                Summary = $"Failed: {ex.Message}"
            });
            return 1;
        }
    }
}
