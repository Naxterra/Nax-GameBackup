using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml.Media;
using NaxGameBackup.Core;
using Windows.UI;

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

    public Brush LauncherBadgeBackground => Profile.Launcher switch
    {
        GameLauncher.Steam => new SolidColorBrush(Color.FromArgb(255, 24, 52, 86)),
        GameLauncher.Gog => new SolidColorBrush(Color.FromArgb(255, 62, 30, 96)),
        GameLauncher.BattleNet => new SolidColorBrush(Color.FromArgb(255, 20, 56, 94)),
        GameLauncher.Epic => new SolidColorBrush(Color.FromArgb(255, 38, 44, 58)),
        GameLauncher.Ea => new SolidColorBrush(Color.FromArgb(255, 82, 28, 38)),
        GameLauncher.Ubisoft => new SolidColorBrush(Color.FromArgb(255, 30, 48, 92)),
        GameLauncher.Custom => new SolidColorBrush(Color.FromArgb(255, 74, 52, 20)),
        _ => new SolidColorBrush(Color.FromArgb(255, 18, 56, 46))
    };

    public Brush LauncherBadgeForeground => Profile.Launcher switch
    {
        GameLauncher.Steam => new SolidColorBrush(Color.FromArgb(255, 96, 165, 250)),
        GameLauncher.Gog => new SolidColorBrush(Color.FromArgb(255, 196, 140, 255)),
        GameLauncher.BattleNet => new SolidColorBrush(Color.FromArgb(255, 56, 189, 248)),
        GameLauncher.Epic => new SolidColorBrush(Color.FromArgb(255, 226, 232, 240)),
        GameLauncher.Ea => new SolidColorBrush(Color.FromArgb(255, 251, 113, 133)),
        GameLauncher.Ubisoft => new SolidColorBrush(Color.FromArgb(255, 129, 140, 248)),
        GameLauncher.Custom => new SolidColorBrush(Color.FromArgb(255, 251, 191, 36)),
        _ => new SolidColorBrush(Color.FromArgb(255, 52, 211, 153))
    };

    private GameTargetsStats? _stats;

    public string TargetsSummary
    {
        get
        {
            if (_stats is not null)
                return _stats.FormatSummary(Strings.IsGerman);

            var saves = Profile.Targets.Count(t => t.Enabled && t.Category == TargetCategory.Saves);
            var settings = Profile.Targets.Count(t => t.Enabled && t.Category == TargetCategory.Settings);
            var mods = Profile.Targets.Count(t => t.Enabled && t.Category == TargetCategory.Mods);
            var parts = new List<string>();
            if (saves > 0) parts.Add($"{Strings.T("Saves", "Spielstände")} ({saves})");
            if (settings > 0) parts.Add($"{Strings.T("Settings", "Einstellungen")} ({settings})");
            if (mods > 0) parts.Add($"Mods ({mods})");
            return parts.Count > 0
                ? string.Join(" • ", parts)
                : Strings.T("No save/mod folders detected yet (click Edit to add)", "Noch keine Ordner erkannt (auf Bearbeiten klicken)");
        }
    }

    public string TargetsTooltip => _stats?.FormatTooltip(Strings.IsGerman) ?? Strings.T("Counting files...", "Dateien werden gezählt...");

    public string BackupButtonLabel => Strings.T("Backup", "Sichern");
    public string EditButtonLabel => Strings.T("Edit", "Bearbeiten");
    public string RemoveButtonLabel => Strings.T("Remove", "Entfernen");

    public void SetStats(GameTargetsStats stats)
    {
        _stats = stats;
        OnPropertyChanged(nameof(TargetsSummary));
        OnPropertyChanged(nameof(TargetsTooltip));
    }

    public string PrimaryPathPreview => Profile.Targets.FirstOrDefault(t => t.Enabled)?.Path ?? Profile.InstallPath ?? string.Empty;

    public string LastBackupText => Profile.LastBackupUtc is null
        ? Strings.T("Never backed up", "Noch nicht gesichert")
        : $"{Strings.T("Last backup:", "Letztes Backup:")} {Profile.LastBackupUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}";

    public void RefreshDisplay()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(LauncherText));
        OnPropertyChanged(nameof(TargetsSummary));
        OnPropertyChanged(nameof(TargetsTooltip));
        OnPropertyChanged(nameof(PrimaryPathPreview));
        OnPropertyChanged(nameof(LastBackupText));
        OnPropertyChanged(nameof(BackupButtonLabel));
        OnPropertyChanged(nameof(EditButtonLabel));
        OnPropertyChanged(nameof(RemoveButtonLabel));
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
    public string Subtitle => $"{Snapshot.FileCount} {Strings.T("files", "Dateien")} • {ExternalDriveInfo.FormatBytes(Snapshot.TotalBytes)}";
    public override string ToString() => $"{Title} ({Subtitle})";
}

public sealed class DriveDisplayItem
{
    public ExternalDriveInfo Drive { get; }

    public DriveDisplayItem(ExternalDriveInfo drive)
    {
        Drive = drive;
    }

    public string DisplayText
    {
        get
        {
            var typeLabel = Drive.DriveType switch
            {
                "Fixed" => Strings.T("Fixed", "Festplatte"),
                "Removable" => Strings.T("Removable", "Wechseldatenträger"),
                "Network" => Strings.T("Network", "Netzwerk"),
                _ => Drive.DriveType
            };
            var freeText = Strings.T("free", "frei");
            var freeSize = ExternalDriveInfo.FormatBytes(Drive.AvailableFreeBytes);
            return string.IsNullOrWhiteSpace(Drive.VolumeLabel)
                ? $"{Drive.RootPath.TrimEnd('\\')} ({typeLabel}, {freeSize} {freeText})"
                : $"{Drive.RootPath.TrimEnd('\\')} {Drive.VolumeLabel} ({typeLabel}, {freeSize} {freeText})";
        }
    }
}

public sealed class HistoryDisplayItem
{
    public BackupHistoryEntry Entry { get; }

    public HistoryDisplayItem(BackupHistoryEntry entry)
    {
        Entry = entry;
    }

    public string Header
    {
        get
        {
            var trigger = Entry.Trigger switch
            {
                "Manual" or "Manuell" => Strings.T("Manual", "Manuell"),
                "Manual (Forced)" or "Manuell (Erzwungen)" => Strings.T("Manual (Forced)", "Manuell (Erzwungen)"),
                "Manual (Single)" or "Manuell (Einzeln)" => Strings.T("Manual (Single)", "Manuell (Einzeln)"),
                "Auto-Connect" or "Auto-Verbindung" => Strings.T("Auto-Connect", "Auto-Verbindung"),
                "Scheduled" or "Geplant" => Strings.T("Scheduled", "Geplant"),
                _ => Entry.Trigger
            };
            return $"{Entry.TimestampUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss}  [{trigger}]";
        }
    }

    public string Summary
    {
        get
        {
            if (Entry.Cancelled)
            {
                return Strings.T(
                    $"Cancelled after {Entry.GamesSucceeded} game(s), {Entry.FilesCopied:N0} files copied.",
                    $"Abgebrochen nach {Entry.GamesSucceeded} Spiel(en), {Entry.FilesCopied:N0} Dateien kopiert.");
            }

            if (Entry.GamesSucceeded > 0 || Entry.GamesFailed > 0 || Entry.FilesCopied > 0)
            {
                return Strings.T(
                    $"{Entry.GamesSucceeded} succeeded, {Entry.GamesFailed} failed, {Entry.FilesCopied:N0} files ({ExternalDriveInfo.FormatBytes(Entry.BytesCopied)}).",
                    $"{Entry.GamesSucceeded} erfolgreich, {Entry.GamesFailed} fehlgeschlagen, {Entry.FilesCopied:N0} Dateien ({ExternalDriveInfo.FormatBytes(Entry.BytesCopied)}).");
            }

            return Entry.Summary;
        }
    }

    public string Destination => Entry.BackupRootPath;
}
