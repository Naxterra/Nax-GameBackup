using System.Text.Json.Serialization;

namespace NaxGameBackup.Core;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TargetCategory
{
    Saves,
    Settings,
    Mods
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GameLauncher
{
    Steam,
    Gog,
    Epic,
    Ea,
    Ubisoft,
    BattleNet,
    Detected,
    Custom
}

public sealed class BackupTarget
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public TargetCategory Category { get; set; } = TargetCategory.Saves;
    public string Label { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string? FilePattern { get; set; }
    public bool Enabled { get; set; } = true;
    public bool IsAutoDetected { get; set; }
}

public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = string.Empty;
    public GameLauncher Launcher { get; set; } = GameLauncher.Custom;
    public string? InstallPath { get; set; }
    public string? SteamAppId { get; set; }
    public bool Enabled { get; set; } = true;
    public bool IsCustom { get; set; }
    public DateTimeOffset? LastBackupUtc { get; set; }
    public List<BackupTarget> Targets { get; set; } = [];
}

public sealed class AppSettings
{
    public string BackupRootPath { get; set; } = string.Empty;
    public string? TargetDriveVolumeSerial { get; set; }
    public string? TargetDriveLabel { get; set; }
    public int MaxSnapshotsPerGame { get; set; } = 10;
    public bool PruneDeletedModFiles { get; set; } = true;
    public bool BackupSaves { get; set; } = true;
    public bool BackupSettings { get; set; } = true;
    public bool BackupMods { get; set; } = true;
    public bool AutoBackupOnDriveConnect { get; set; }
    public int AutoBackupCooldownHours { get; set; } = 6;
    public bool ScheduledBackupEnabled { get; set; }
    public string ScheduledBackupFrequency { get; set; } = "Daily";
    public string ScheduledBackupTime { get; set; } = "21:00";
    public string Language { get; set; } = "Auto";
    public DateTimeOffset? LastAutoBackupUtc { get; set; }
    public List<GameProfile> Games { get; set; } = [];
}

public sealed class TargetManifestEntry
{
    public string TargetId { get; set; } = string.Empty;
    public TargetCategory Category { get; set; }
    public string Label { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public string PortablePath { get; set; } = string.Empty;
    public string? FilePattern { get; set; }
}

public sealed class GameBackupManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string GameId { get; set; } = string.Empty;
    public string GameName { get; set; } = string.Empty;
    public GameLauncher Launcher { get; set; }
    public string SafeFolderName { get; set; } = string.Empty;
    public DateTimeOffset UpdatedUtc { get; set; }
    public List<TargetManifestEntry> Targets { get; set; } = [];
}

public sealed class FileSnapshotRecord
{
    public string RelativePath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public long LastWriteUtcTicks { get; set; }
}

public sealed class SnapshotManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string SnapshotId { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; }
    public bool Completed { get; set; }
    public long TotalBytes { get; set; }
    public int FileCount { get; set; }
    public List<TargetManifestEntry> Targets { get; set; } = [];
    public Dictionary<string, List<FileSnapshotRecord>> TargetFiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class BackupProgress
{
    public string CurrentGame { get; set; } = string.Empty;
    public string CurrentAction { get; set; } = string.Empty;
    public string CurrentFile { get; set; } = string.Empty;
    public int CompletedGames { get; set; }
    public int TotalGames { get; set; }
    public long BytesCopied { get; set; }
    public int FilesCopied { get; set; }
    public double PercentComplete => TotalGames > 0 ? Math.Clamp((double)CompletedGames / TotalGames * 100.0, 0, 100) : 0;
}

public sealed class GameBackupResult
{
    public string GameId { get; set; } = string.Empty;
    public string GameName { get; set; } = string.Empty;
    public bool Succeeded { get; set; }
    public bool SnapshotCreated { get; set; }
    public string? SnapshotId { get; set; }
    public int FilesCopied { get; set; }
    public int FilesSkipped { get; set; }
    public int ModFilesPruned { get; set; }
    public int SnapshotsPruned { get; set; }
    public long BytesCopied { get; set; }
    public List<string> Warnings { get; set; } = [];
    public string? ErrorMessage { get; set; }
}

public sealed class BackupRunSummary
{
    public DateTimeOffset StartedUtc { get; set; }
    public DateTimeOffset FinishedUtc { get; set; }
    public string BackupRootPath { get; set; } = string.Empty;
    public bool Cancelled { get; set; }
    public List<GameBackupResult> Results { get; set; } = [];
    public int SucceededCount => Results.Count(r => r.Succeeded);
    public int FailedCount => Results.Count(r => !r.Succeeded);
    public long TotalBytesCopied => Results.Sum(r => r.BytesCopied);
    public int TotalFilesCopied => Results.Sum(r => r.FilesCopied);
}

public sealed class BackupHistoryEntry
{
    public DateTimeOffset TimestampUtc { get; set; }
    public string Trigger { get; set; } = "Manual";
    public string BackupRootPath { get; set; } = string.Empty;
    public int GamesSucceeded { get; set; }
    public int GamesFailed { get; set; }
    public int FilesCopied { get; set; }
    public long BytesCopied { get; set; }
    public bool Cancelled { get; set; }
    public string Summary { get; set; } = string.Empty;
}

public sealed class SnapshotInfo
{
    public string SnapshotId { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
    public DateTimeOffset CreatedUtc { get; set; }
    public int FileCount { get; set; }
    public long TotalBytes { get; set; }
    public List<TargetManifestEntry> Targets { get; set; } = [];
}

public sealed class BackedUpGameInfo
{
    public string GameId { get; set; } = string.Empty;
    public string GameName { get; set; } = string.Empty;
    public GameLauncher Launcher { get; set; }
    public string BackupFolderPath { get; set; } = string.Empty;
    public DateTimeOffset UpdatedUtc { get; set; }
    public List<SnapshotInfo> Snapshots { get; set; } = [];
    public List<SnapshotInfo> ModSnapshots { get; set; } = [];
    public List<TargetManifestEntry> ModTargets { get; set; } = [];
    public bool HasModBackup => ModSnapshots.Count > 0 || ModTargets.Count > 0;
}

public sealed class RestoreRequest
{
    public required BackedUpGameInfo Game { get; init; }
    public SnapshotInfo? Snapshot { get; init; }
    public SnapshotInfo? ModSnapshot { get; init; }
    public bool RestoreSaves { get; init; } = true;
    public bool RestoreSettings { get; init; } = true;
    public bool RestoreMods { get; init; }
    public string? PreRestoreRootOverride { get; init; }
}

public sealed class RestoreResult
{
    public bool Succeeded { get; set; }
    public int FilesRestored { get; set; }
    public long BytesRestored { get; set; }
    public string? PreRestoreBackupPath { get; set; }
    public List<string> Warnings { get; set; } = [];
    public string? ErrorMessage { get; set; }
}

public sealed class ExternalDriveInfo
{
    public string RootPath { get; set; } = string.Empty;
    public string VolumeLabel { get; set; } = string.Empty;
    public string VolumeSerial { get; set; } = string.Empty;
    public string DriveType { get; set; } = string.Empty;
    public long AvailableFreeBytes { get; set; }
    public long TotalSizeBytes { get; set; }
    public bool IsRemovableOrExternal { get; set; }

    public string DisplayName =>
        string.IsNullOrWhiteSpace(VolumeLabel)
            ? $"{RootPath.TrimEnd('\\')} ({DriveType}, {FormatBytes(AvailableFreeBytes)} free)"
            : $"{RootPath.TrimEnd('\\')} {VolumeLabel} ({DriveType}, {FormatBytes(AvailableFreeBytes)} free)";

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double value = bytes;
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        int unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }
        return $"{value:0.##} {units[unitIndex]}";
    }
}
