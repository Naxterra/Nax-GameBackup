# Nax-GameBackup

Nax-GameBackup is a native Windows 11 desktop application built with .NET 11 and WinUI 3 that backs up and restores game saves, settings, and mods to an external drive.

## Features

- **Automatic Game Discovery**: Scans Steam (`libraryfolders.vdf`, `appmanifest_*.acf`, and `userdata`), GOG Galaxy, Epic Games, EA App, Ubisoft Connect, Battle.net, `Saved Games`, `Documents\My Games`, and common mod folders, while allowing custom games and folder edits.
- **Hybrid Backup Storage**: Stores saves and settings as timestamped versioned snapshots with configurable retention, and mirrors large mod folders incrementally so unchanged files are skipped.
- **Safe One-Click Restore**: Reads backup manifests directly from the external drive so restores work even on a fresh Windows installation. Before overwriting existing local saves or settings, a pre-restore safety copy is saved under `%LOCALAPPDATA%\Nax-GameBackup\PreRestore`.
- **External Drive Tracking & Automation**: Tracks your external drive by volume serial number so backups continue working if the drive letter changes. Supports optional auto-backup when the drive is connected and background Windows Task Scheduler runs (`Nax-GameBackup.exe --backup-all --quiet`).

## Building from Source

```powershell
dotnet build NaxGameBackup.slnx -c Release
dotnet run --project tests/NaxGameBackup.Core.Tests/NaxGameBackup.Core.Tests.csproj -c Release
```

## License

Nax-GameBackup is licensed under the Nax Source-Available License 1.1. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
