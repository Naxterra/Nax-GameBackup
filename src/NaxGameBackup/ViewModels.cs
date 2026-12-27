using System.ComponentModel;
using System.Runtime.CompilerServices;
using NaxGameBackup.Core;

namespace NaxGameBackup;

public sealed class GameRowItem : INotifyPropertyChanged
{
    public GameProfile Profile { get; }

    public GameRowItem(GameProfile profile)
    {
        Profile = profile;
    }

    public bool Enabled
    {
        get => Profile.Enabled;
        set
        {
            if (Profile.Enabled != value)
            {
                Profile.Enabled = value;
                OnPropertyChanged();
            }
        }
    }

    public string Name => Profile.Name;
    public string LauncherText => Profile.Launcher.ToString();

    private GameTargetsStats? _stats;

    public string TargetsSummary
    {
        get
        {
            if (_stats is not null)
                return _stats.FormatSummary();

            var saves = Profile.Targets.Count(t => t.Enabled && t.Category == TargetCategory.Saves);
            var settings = Profile.Targets.Count(t => t.Enabled && t.Category == TargetCategory.Settings);
            var mods = Profile.Targets.Count(t => t.Enabled && t.Category == TargetCategory.Mods);
            var parts = new List<string>();
            if (saves > 0) parts.Add($"Saves ({saves} {(saves == 1 ? "folder" : "folders")})");
            if (settings > 0) parts.Add($"Settings ({settings} {(settings == 1 ? "folder" : "folders")})");
            if (mods > 0) parts.Add($"Mods ({mods} {(mods == 1 ? "folder" : "folders")})");
            return parts.Count > 0 ? string.Join(" • ", parts) : "No save/mod folders detected yet (click Edit to add)";
        }
    }

    public string TargetsTooltip => _stats?.FormatTooltip() ?? "Counting files...";

    public void SetStats(GameTargetsStats stats)
    {
        _stats = stats;
        OnPropertyChanged(nameof(TargetsSummary));
        OnPropertyChanged(nameof(TargetsTooltip));
    }

    public string PrimaryPathPreview => Profile.Targets.FirstOrDefault(t => t.Enabled)?.Path ?? Profile.InstallPath ?? string.Empty;

    public string LastBackupText => Profile.LastBackupUtc is null
        ? "Never backed up"
        : $"Last backup: {Profile.LastBackupUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}";

    public void RefreshDisplay()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(LauncherText));
        OnPropertyChanged(nameof(TargetsSummary));
        OnPropertyChanged(nameof(PrimaryPathPreview));
        OnPropertyChanged(nameof(LastBackupText));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

public sealed class SnapshotDisplayItem
{
    public SnapshotInfo Snapshot { get; }

    public SnapshotDisplayItem(SnapshotInfo snapshot)
    {
        Snapshot = snapshot;
    }

    public string Title => $"{Snapshot.CreatedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}";
    public string Subtitle => $"{Snapshot.FileCount} files • {ExternalDriveInfo.FormatBytes(Snapshot.TotalBytes)}";
    public override string ToString() => $"{Title} ({Subtitle})";
}

public sealed class HistoryDisplayItem
{
    public BackupHistoryEntry Entry { get; }

    public HistoryDisplayItem(BackupHistoryEntry entry)
    {
        Entry = entry;
    }

    public string Header => $"{Entry.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  [{Entry.Trigger}]";
    public string Summary => Entry.Summary;
    public string Destination => Entry.BackupRootPath;
}
