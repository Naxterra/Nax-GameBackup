using System.Runtime.InteropServices;
using System.Text;

namespace NaxGameBackup.Core;

public static partial class DriveService
{
    public static List<ExternalDriveInfo> GetAvailableDrives()
    {
        var results = new List<ExternalDriveInfo>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady)
                    continue;

                if (drive.DriveType is not (DriveType.Removable or DriveType.Fixed or DriveType.Network))
                    continue;

                var serial = GetVolumeSerialNumber(drive.Name);
                var label = string.Empty;
                try { label = drive.VolumeLabel; } catch { }

                var isExternal = drive.DriveType == DriveType.Removable ||
                                 (!drive.Name.StartsWith("C:", StringComparison.OrdinalIgnoreCase) && drive.DriveType == DriveType.Fixed);

                results.Add(new ExternalDriveInfo
                {
                    RootPath = drive.Name,
                    VolumeLabel = label,
                    VolumeSerial = serial,
                    DriveType = drive.DriveType.ToString(),
                    AvailableFreeBytes = drive.AvailableFreeSpace,
                    TotalSizeBytes = drive.TotalSize,
                    IsRemovableOrExternal = isExternal
                });
            }
            catch
            {
                // Ignore drives that become unavailable while enumerating.
            }
        }

        return results
            .OrderByDescending(d => d.DriveType == DriveType.Removable.ToString())
            .ThenBy(d => d.RootPath, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static string? ResolveBackupRoot(AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.BackupRootPath))
            return null;

        var configuredRoot = PathSafety.NormalizePath(settings.BackupRootPath);
        var configuredDrive = Path.GetPathRoot(configuredRoot);

        // If we know the drive's volume serial, check whether the drive letter changed.
        if (!string.IsNullOrWhiteSpace(settings.TargetDriveVolumeSerial))
        {
            var drives = GetAvailableDrives();
            var match = drives.FirstOrDefault(d =>
                string.Equals(d.VolumeSerial, settings.TargetDriveVolumeSerial, StringComparison.OrdinalIgnoreCase));

            if (match is null)
                return null;

            if (!string.IsNullOrEmpty(configuredDrive) &&
                !string.Equals(match.RootPath, configuredDrive, StringComparison.OrdinalIgnoreCase))
            {
                var relative = configuredRoot[configuredDrive.Length..].TrimStart('\\', '/');
                return Path.Combine(match.RootPath, relative);
            }

            return configuredRoot;
        }

        if (!string.IsNullOrEmpty(configuredDrive))
        {
            if (configuredDrive.StartsWith(@"\\", StringComparison.Ordinal))
                return Directory.Exists(configuredDrive) ? configuredRoot : null;

            try
            {
                var driveInfo = new DriveInfo(configuredDrive);
                if (!driveInfo.IsReady)
                    return null;
            }
            catch
            {
                return null;
            }
        }

        return configuredRoot;
    }

    public static bool TryGetFreeSpace(string path, out long availableBytes)
    {
        availableBytes = 0;
        try
        {
            var normalized = PathSafety.NormalizePath(path);
            var root = Path.GetPathRoot(normalized);
            if (string.IsNullOrEmpty(root))
                return false;

            if (GetDiskFreeSpaceExW(root, out var freeBytesAvailable, out _, out _))
            {
                availableBytes = (long)Math.Min(freeBytesAvailable, (ulong)long.MaxValue);
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    public static string GetVolumeSerialNumber(string rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
            return string.Empty;

        var normalizedRoot = rootPath.EndsWith('\\') ? rootPath : rootPath + "\\";
        var volumeName = new StringBuilder(261);
        var fileSystemName = new StringBuilder(261);

        if (GetVolumeInformationW(
                normalizedRoot,
                volumeName,
                (uint)volumeName.Capacity,
                out var serialNumber,
                out _,
                out _,
                fileSystemName,
                (uint)fileSystemName.Capacity))
        {
            return serialNumber == 0 ? string.Empty : serialNumber.ToString("X8");
        }

        return string.Empty;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetDiskFreeSpaceExW(
        string lpDirectoryName,
        out ulong lpFreeBytesAvailableToCaller,
        out ulong lpTotalNumberOfBytes,
        out ulong lpTotalNumberOfFreeBytes);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformationW(
        string lpRootPathName,
        StringBuilder lpVolumeNameBuffer,
        uint nVolumeNameSize,
        out uint lpVolumeSerialNumber,
        out uint lpMaximumComponentLength,
        out uint lpFileSystemFlags,
        StringBuilder lpFileSystemNameBuffer,
        uint nFileSystemNameSize);
}
