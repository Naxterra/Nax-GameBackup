# Nax-GameBackup Safety Checklist

This checklist defines invariants that Nax-GameBackup must never violate.

1. Never delete, modify, or truncate any file inside a game source directory during a backup run.
2. Never overwrite an existing save or settings file during a restore without first creating a local pre-restore safety copy.
3. Never corrupt or remove previous completed snapshots when a backup run fails partway through or is cancelled.
4. Never allow path traversal, relative parent segments (`..`), or mismatched roots to read or delete files outside the designated backup root or target folder.
5. Never start a backup when the backup destination is inside a source folder or a source folder is inside the backup destination.
6. Never prune more snapshots than configured by the retention policy, and never prune the newest completed snapshot.
7. Never crash or hang on inaccessible directories, reparse points, broken symlinks, or missing game folders during discovery or backup.
8. Never start a scheduled or auto-connect backup when the configured external drive is disconnected or has insufficient free space.
