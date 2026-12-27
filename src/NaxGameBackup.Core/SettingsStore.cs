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

    public AppSettings LoadSettings()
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
    }

    public void SaveSettings(AppSettings settings)
    {
        Directory.CreateDirectory(DataDirectory);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        WriteAtomic(SettingsFilePath, json);
    }

    public List<BackupHistoryEntry> LoadHistory()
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
    }

    public void AppendHistory(BackupHistoryEntry entry, int maxEntries = 100)
    {
        var history = LoadHistory();
        history.Insert(0, entry);
        if (history.Count > maxEntries)
            history.RemoveRange(maxEntries, history.Count - maxEntries);

        Directory.CreateDirectory(DataDirectory);
        var json = JsonSerializer.Serialize(history, JsonOptions);
        WriteAtomic(HistoryFilePath, json);
    }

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
