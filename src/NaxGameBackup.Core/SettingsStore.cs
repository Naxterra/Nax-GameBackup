using System.Text.Json;

namespace NaxGameBackup.Core;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string DataDirectory { get; }
    public string SettingsFilePath => Path.Combine(DataDirectory, "settings.json");
    public string HistoryFilePath => Path.Combine(DataDirectory, "history.json");

    public SettingsStore(string? dataDirectoryOverride = null)
    {
        DataDirectory = string.IsNullOrWhiteSpace(dataDirectoryOverride)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nax-GameBackup")
            : dataDirectoryOverride;
    }

    private const string StateMutexName = @"Local\Nax-GameBackup-StateLock";
    private const string RunMutexName = @"Local\Nax-GameBackup-RunLock";

    public static IDisposable? TryAcquireBackupRunLock(TimeSpan? timeout = null)
    {
        var mutex = new Mutex(false, RunMutexName);
        bool acquired = false;
        try
        {
            acquired = mutex.WaitOne(timeout ?? TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        if (!acquired)
        {
            mutex.Dispose();
            return null;
        }

        return new MutexReleaser(mutex);
    }

    private static T WithStateLock<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, StateMutexName);
        bool acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }
            return action();
        }
        finally
        {
            if (acquired)
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
        }
    }

    private sealed class MutexReleaser(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            try { mutex.ReleaseMutex(); } catch { }
            mutex.Dispose();
        }
    }

    public AppSettings LoadSettings() => WithStateLock(() =>
    {
        try
        {
            if (!File.Exists(SettingsFilePath))
                return new AppSettings();

            var json = File.ReadAllText(SettingsFilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return settings ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    });

    public void SaveSettings(AppSettings settings) => WithStateLock(() =>
    {
        Directory.CreateDirectory(DataDirectory);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        WriteAtomic(SettingsFilePath, json);
        return true;
    });

    public List<BackupHistoryEntry> LoadHistory() => WithStateLock(() =>
    {
        try
        {
            if (!File.Exists(HistoryFilePath))
                return [];

            var json = File.ReadAllText(HistoryFilePath);
            return JsonSerializer.Deserialize<List<BackupHistoryEntry>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    });

    public void AppendHistory(BackupHistoryEntry entry, int maxEntries = 100) => WithStateLock(() =>
    {
        List<BackupHistoryEntry> history;
        try
        {
            history = File.Exists(HistoryFilePath)
                ? JsonSerializer.Deserialize<List<BackupHistoryEntry>>(File.ReadAllText(HistoryFilePath), JsonOptions) ?? []
                : [];
        }
        catch
        {
            history = [];
        }

        history.Insert(0, entry);
        if (history.Count > maxEntries)
            history.RemoveRange(maxEntries, history.Count - maxEntries);

        Directory.CreateDirectory(DataDirectory);
        var json = JsonSerializer.Serialize(history, JsonOptions);
        WriteAtomic(HistoryFilePath, json);
        return true;
    });

    internal static void WriteAtomic(string filePath, string content)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content);
            File.Move(tempPath, filePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
        }
    }
}
