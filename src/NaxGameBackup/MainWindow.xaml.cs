using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NaxGameBackup.Core;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.UI;
using WinRT.Interop;

namespace NaxGameBackup;

public sealed partial class MainWindow : Window
{
    private readonly SettingsStore _settingsStore = new();
    private readonly GameDiscoveryService _discoveryService = new();
    private readonly BackupEngine _backupEngine = new();
    private readonly RestoreEngine _restoreEngine = new();
    private readonly DriveMonitorService _driveMonitor;

    private AppSettings _settings;
    private readonly ObservableCollection<GameRowItem> _visibleGames = [];
    private readonly List<GameRowItem> _allGames = [];
    private readonly ObservableCollection<BackedUpGameInfo> _backedUpGames = [];
    private readonly ObservableCollection<HistoryDisplayItem> _historyItems = [];
    private List<ExternalDriveInfo> _availableDrives = [];

    private readonly object _settingsSync = new();
    private CancellationTokenSource? _activeOperationCts;
    private CancellationTokenSource? _statsCts;
    private bool _isBusy;
    private bool _isInitializing = true;
    private bool _isUpdatingDriveUi;

    public MainWindow()
    {
        InitializeComponent();

        SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
        ConfigureWindowChrome();

        _settings = _settingsStore.LoadSettings();
        Strings.SetLanguage(_settings.Language);
        GamesListView.ItemsSource = _visibleGames;
        RestoreGamesListView.ItemsSource = _backedUpGames;
        HistoryListView.ItemsSource = _historyItems;

        LoadDrives();
        ApplySettingsToUi();
        ApplyLanguage();
        LoadHistory();

        RebuildGameRows();
        _ = ScanAndMergeGamesAsync(showStatus: true);

        _isInitializing = false;

        _driveMonitor = new DriveMonitorService(GetSettingsSnapshotForMonitor);
        _driveMonitor.ExternalDriveConnected += DriveMonitor_ExternalDriveConnected;
        _driveMonitor.Start();

        Closed += (_, _) =>
        {
            _statsCts?.Cancel();
            _statsCts?.Dispose();
            _driveMonitor.Dispose();
        };
    }

    private AppSettings GetSettingsSnapshotForMonitor()
    {
        lock (_settingsSync)
        {
            return new AppSettings
            {
                BackupRootPath = _settings.BackupRootPath,
                TargetDriveVolumeSerial = _settings.TargetDriveVolumeSerial,
                TargetDriveLabel = _settings.TargetDriveLabel,
                AutoBackupOnDriveConnect = _settings.AutoBackupOnDriveConnect,
                AutoBackupCooldownHours = _settings.AutoBackupCooldownHours,
                LastAutoBackupUtc = _settings.LastAutoBackupUtc
            };
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private void ConfigureWindowChrome()
    {
        var hwnd = WindowNative.GetWindowHandle(this);
        int darkMode = 1;
        _ = DwmSetWindowAttribute(hwnd, 20, ref darkMode, sizeof(int));

        var windowId = Win32Interop.GetWindowIdFromWindow(hwnd);
        var appWindow = AppWindow.GetFromWindowId(windowId);
        appWindow.Resize(new SizeInt32(1180, 800));

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(iconPath))
            appWindow.SetIcon(iconPath);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            var titleBar = appWindow.TitleBar;
            titleBar.ExtendsContentIntoTitleBar = true;
            titleBar.BackgroundColor = Colors.Transparent;
            titleBar.InactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonForegroundColor = Color.FromArgb(255, 226, 232, 240);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 148, 163, 184);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(255, 42, 36, 76);
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(255, 62, 52, 110);
            titleBar.ButtonPressedForegroundColor = Colors.White;
        }
    }

    private void LoadDrives()
    {
        _isUpdatingDriveUi = true;
        try
        {
            _availableDrives = DriveService.GetAvailableDrives();
            var displayItems = _availableDrives.Select(d => new DriveDisplayItem(d)).ToList();
            DriveComboBox.ItemsSource = displayItems;

            var resolvedRoot = DriveService.ResolveBackupRoot(_settings);
            if (!string.IsNullOrWhiteSpace(resolvedRoot))
            {
                BackupRootTextBox.Text = resolvedRoot;
                var rootLetter = Path.GetPathRoot(resolvedRoot);
                var matched = displayItems.FirstOrDefault(d =>
                    string.Equals(d.Drive.RootPath, rootLetter, StringComparison.OrdinalIgnoreCase));
                DriveComboBox.SelectedItem = matched;
            }
            else if (!string.IsNullOrWhiteSpace(_settings.BackupRootPath))
            {
                BackupRootTextBox.Text = _settings.BackupRootPath;
                DriveComboBox.SelectedItem = null;
            }
            else
            {
                var preferred = displayItems.FirstOrDefault(d => d.Drive.IsRemovableOrExternal);
                if (preferred is not null)
                {
                    DriveComboBox.SelectedItem = preferred;
                    SetBackupRoot(Path.Combine(preferred.Drive.RootPath, "Nax-GameBackups"), preferred.Drive);
                }
            }

            UpdateDriveStatusBadge();
        }
        finally
        {
            _isUpdatingDriveUi = false;
        }
    }

    private void ApplySettingsToUi()
    {
        IncludeSavesCheckBox.IsChecked = _settings.BackupSaves;
        IncludeSettingsCheckBox.IsChecked = _settings.BackupSettings;
        IncludeModsCheckBox.IsChecked = _settings.BackupMods;
        RetentionNumberBox.Value = Math.Clamp(_settings.MaxSnapshotsPerGame, 1, 100);
        AutoConnectToggle.IsOn = _settings.AutoBackupOnDriveConnect;
        CooldownNumberBox.Value = Math.Clamp(_settings.AutoBackupCooldownHours, 1, 168);
        ScheduleTimeTextBox.Text = string.IsNullOrWhiteSpace(_settings.ScheduledBackupTime) ? "21:00" : _settings.ScheduledBackupTime;
        ScheduleFrequencyCombo.SelectedIndex = string.Equals(_settings.ScheduledBackupFrequency, "Weekly", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        LanguageComboBox.SelectedIndex = _settings.Language?.ToLowerInvariant() switch
        {
            "de" => 1,
            "en" => 2,
            _ => 0
        };
        var version = typeof(MainWindow).Assembly.GetName().Version;
        AppVersionText.Text = $"Version {(version is null ? "0.1.3" : $"{version.Major}.{version.Minor}.{version.Build}")}";
        UpdateScheduleStatusText();
    }

    private void ApplyLanguage()
    {
        SubtitleText.Text = Strings.T(
            "Versioned snapshots for saves, settings & mods (NTFS hardlinks)",
            "Versionierte Snapshots für Spielstände, Einstellungen & Mods (NTFS-Hardlinks)");
        DriveComboBox.PlaceholderText = Strings.T("Select external drive...", "Externes Laufwerk wählen...");
        BackupRootTextBox.PlaceholderText = Strings.T("External backup folder (e.g. G:\\Nax-GameBackups)", "Externer Backup-Ordner (z. B. G:\\Nax-GameBackups)");
        BrowseRootButton.Content = Strings.T("Browse...", "Durchsuchen...");
        RefreshDrivesButton.Content = Strings.T("Refresh Drives", "Laufwerke aktualisieren");

        GamesTab.Header = Strings.T("Games & Backup", "Spiele & Backup");
        RestoreTab.Header = Strings.T("Restore", "Wiederherstellen");
        AutomationTab.Header = Strings.T("Settings & History", "Einstellungen & Verlauf");

        SearchBox.PlaceholderText = Strings.T("Filter games...", "Spiele filtern...");
        ScanGamesButton.Content = Strings.T("Scan Games", "Spiele suchen");
        AddGameButton.Content = Strings.T("Add Custom Game", "Spiel hinzufügen");
        BackupSelectedButton.Content = Strings.T("Backup Checked", "Ausgewählte sichern");
        ForceSnapshotButton.Content = Strings.T("Force Snapshot", "Snapshot erzwingen");
        IncludeInBackupLabel.Text = Strings.T("Include in backup:", "Im Backup enthalten:");
        IncludeSavesCheckBox.Content = Strings.T("Saves", "Spielstände");
        IncludeSettingsCheckBox.Content = Strings.T("Game & User Settings", "Spiel- & Benutzereinstellungen");
        IncludeModsCheckBox.Content = Strings.T("Mods", "Mods");

        RefreshBackupsButton.Content = Strings.T("Scan External Drive Backups", "Backups auf Laufwerk suchen");
        SnapshotHeaderText.Text = Strings.T("Snapshot (Saves & Settings)", "Snapshot (Spielstände & Einstellungen)");
        ModSnapshotHeaderText.Text = Strings.T("Mod Version (Snapshot)", "Mod-Version (Snapshot)");
        ModSnapshotComboBox.PlaceholderText = Strings.T("No mod versions found", "Keine Mod-Versionen gefunden");
        WhatToRestoreHeaderText.Text = Strings.T("What to restore", "Wiederherstellen");
        RestoreSavesCheckBox.Content = Strings.T("Restore Saves", "Spielstände wiederherstellen");
        RestoreSettingsCheckBox.Content = Strings.T("Restore Game & User Settings", "Spiel- & Benutzereinstellungen wiederherstellen");
        RestoreModsCheckBox.Content = Strings.T("Restore Mods (from selected version)", "Mods wiederherstellen (gewählte Version)");
        RestoreSafetyNoteText.Text = Strings.T(
            "Safety: Before overwriting any local saves or settings, Nax-GameBackup automatically saves a pre-restore copy under %LOCALAPPDATA%\\Nax-GameBackup\\PreRestore.",
            "Sicherheit: Vor dem Überschreiben lokaler Spielstände oder Einstellungen legt Nax-GameBackup automatisch eine Sicherungskopie unter %LOCALAPPDATA%\\Nax-GameBackup\\PreRestore an.");
        RestoreNowButton.Content = Strings.T("Restore Selected", "Auswahl wiederherstellen");
        OpenBackupFolderButton.Content = Strings.T("Open Backup Folder", "Backup-Ordner öffnen");

        AppAndUpdatesHeader.Text = Strings.T("App, Language & Upgrade", "App, Sprache & Upgrade");
        LanguageLabel.Text = Strings.T("Language / Sprache", "Sprache / Language");
        UpgradeFromSetupButton.Content = Strings.T("Upgrade from Setup File...", "Aus Setup-Datei aktualisieren...");
        BackupPolicyHeader.Text = Strings.T("Backup Policy", "Backup-Richtlinie");
        RetentionLabel.Text = Strings.T("Snapshots to keep per game (Saves, Settings & Mods)", "Snapshots pro Spiel behalten (Spielstände, Einstellungen & Mods)");
        AutoConnectHeader.Text = Strings.T("Auto-Backup on External Drive Connect", "Auto-Backup beim Anschließen des Laufwerks");
        AutoConnectToggle.Header = Strings.T("Automatically back up when this external drive is plugged in", "Automatisch sichern, wenn das Laufwerk verbunden wird");
        AutoConnectToggle.OnContent = Strings.T("On", "Ein");
        AutoConnectToggle.OffContent = Strings.T("Off", "Aus");
        CooldownLabel.Text = Strings.T("Cooldown (hours)", "Sperrzeit (Stunden)");
        TaskSchedulerHeader.Text = Strings.T("Windows Task Scheduler", "Windows-Aufgabenplanung");
        TaskSchedulerNote.Text = Strings.T(
            "Runs Nax-GameBackup.exe --backup-all --quiet in the background. Safely skips if the external drive is disconnected.",
            "Führt Nax-GameBackup.exe --backup-all --quiet im Hintergrund aus. Überspringt sicher, wenn das externe Laufwerk getrennt ist.");
        ScheduleDailyItem.Content = Strings.T("Daily", "Täglich");
        ScheduleWeeklyItem.Content = Strings.T("Weekly", "Wöchentlich");
        ApplyScheduleButton.Content = Strings.T("Enable / Update Schedule", "Zeitplan aktivieren / aktualisieren");
        RemoveScheduleButton.Content = Strings.T("Disable Schedule", "Zeitplan deaktivieren");
        RecentHistoryHeader.Text = Strings.T("Recent Backup History", "Letzte Backups");
        CancelOperationButton.Content = Strings.T("Cancel", "Abbrechen");
        SnapshotComboBox.PlaceholderText = Strings.T("No snapshots found", "Keine Snapshots gefunden");
        if (RestoreGamesListView.SelectedItem is null)
            SelectedRestoreGameTitle.Text = Strings.T("Select a backed-up game on the left", "Links ein gesichertes Spiel auswählen");

        foreach (var row in _allGames)
            row.RefreshDisplay();

        LoadDrives();
        LoadHistory();
        UpdateScheduleStatusText();
        if (!_isBusy)
            StatusTextBlock.Text = Strings.T("Ready.", "Bereit.");
    }

    private void UpdateDriveStatusBadge()
    {
        var resolved = DriveService.ResolveBackupRoot(_settings);
        if (string.IsNullOrWhiteSpace(_settings.BackupRootPath))
        {
            SetDriveBadgeStyle(connected: false);
            DriveStatusText.Text = Strings.T("No backup folder selected", "Kein Backup-Ordner gewählt");
            return;
        }

        if (resolved is null)
        {
            SetDriveBadgeStyle(connected: false);
            DriveStatusText.Text = Strings.T(
                $"Drive disconnected ({_settings.TargetDriveLabel ?? _settings.BackupRootPath})",
                $"Laufwerk getrennt ({_settings.TargetDriveLabel ?? _settings.BackupRootPath})");
            return;
        }

        SetDriveBadgeStyle(connected: true);
        if (DriveService.TryGetFreeSpace(resolved, out var freeBytes))
        {
            DriveStatusText.Text = Strings.T(
                $"Connected: {resolved} ({ExternalDriveInfo.FormatBytes(freeBytes)} free)",
                $"Verbunden: {resolved} ({ExternalDriveInfo.FormatBytes(freeBytes)} frei)");
        }
        else
        {
            DriveStatusText.Text = Strings.T($"Connected: {resolved}", $"Verbunden: {resolved}");
        }
    }

    private void SetDriveBadgeStyle(bool connected)
    {
        var res = Application.Current.Resources;
        DriveStatusBadge.Background = (Brush)res[connected ? "ConnectedBgBrush" : "DisconnectedBgBrush"];
        DriveStatusBadge.BorderBrush = (Brush)res[connected ? "ConnectedBorderBrush" : "DisconnectedBorderBrush"];
        DriveStatusText.Foreground = (Brush)res[connected ? "ConnectedFgBrush" : "DisconnectedFgBrush"];
        DriveStatusDot.Fill = new SolidColorBrush(connected
            ? Color.FromArgb(255, 16, 185, 129)
            : Color.FromArgb(255, 244, 63, 94));
    }

    private void SetBackupRoot(string folderPath, ExternalDriveInfo? matchedDrive = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Path.IsPathRooted(folderPath.Trim()))
        {
            StatusTextBlock.Text = "Backup folder must be a full rooted path (for example G:\\Nax-GameBackups).";
            BackupRootTextBox.Text = _settings.BackupRootPath;
            return;
        }

        string normalized;
        try
        {
            normalized = PathSafety.NormalizePath(folderPath);
        }
        catch (Exception ex)
        {
            StatusTextBlock.Text = $"Invalid backup folder path: {ex.Message}";
            BackupRootTextBox.Text = _settings.BackupRootPath;
            return;
        }

        var driveRoot = Path.GetPathRoot(normalized);
        if (matchedDrive is null && !string.IsNullOrWhiteSpace(driveRoot))
        {
            _availableDrives = DriveService.GetAvailableDrives();
            matchedDrive = _availableDrives.FirstOrDefault(d =>
                string.Equals(d.RootPath, driveRoot, StringComparison.OrdinalIgnoreCase));
        }

        var serial = matchedDrive?.VolumeSerial;
        if (string.IsNullOrWhiteSpace(serial) && !string.IsNullOrWhiteSpace(driveRoot))
            serial = DriveService.GetVolumeSerialNumber(driveRoot);

        lock (_settingsSync)
        {
            _settings.BackupRootPath = normalized;
            _settings.TargetDriveVolumeSerial = string.IsNullOrWhiteSpace(serial) ? null : serial;
            _settings.TargetDriveLabel = matchedDrive?.VolumeLabel;
        }

        BackupRootTextBox.Text = normalized;
        _settingsStore.SaveSettings(_settings);
        UpdateDriveStatusBadge();
    }

    private void RebuildGameRows()
    {
        _allGames.Clear();
        foreach (var game in _settings.Games.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase))
            _allGames.Add(new GameRowItem(game));

        ApplyGameFilter();
        StartBackgroundStatsRefresh();
    }

    private void StartBackgroundStatsRefresh()
    {
        _statsCts?.Cancel();
        _statsCts?.Dispose();
        _statsCts = new CancellationTokenSource();
        var ct = _statsCts.Token;
        var rowsSnapshot = _allGames.ToList();

        _ = Task.Run(() =>
        {
            foreach (var row in rowsSnapshot)
            {
                if (ct.IsCancellationRequested)
                    break;

                try
                {
                    var stats = TargetStatsCalculator.Compute(row.Profile, ct);
                    DispatcherQueue.TryEnqueue(() => row.SetStats(stats));
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Skip inaccessible folders cleanly.
                }
            }
        }, ct);
    }

    private void ApplyGameFilter()
    {
        var query = SearchBox.Text?.Trim() ?? string.Empty;
        _visibleGames.Clear();
        foreach (var item in _allGames)
        {
            if (string.IsNullOrEmpty(query) ||
                item.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                item.LauncherText.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                _visibleGames.Add(item);
            }
        }
    }

    private async Task ScanAndMergeGamesAsync(bool showStatus)
    {
        if (_isBusy)
            return;

        SetBusy(true, Strings.T("Scanning installed games and save folders...", "Installierte Spiele und Speicherordner werden durchsucht..."));
        OperationProgressBar.IsIndeterminate = true;
        try
        {
            var existingSnapshot = _settings.Games.ToList();
            var discovered = await Task.Run(() => _discoveryService.DiscoverGames(existingSnapshot));
            _settings.Games = discovered;
            _settingsStore.SaveSettings(_settings);
            RebuildGameRows();

            SetBusy(false, showStatus
                ? Strings.T($"Discovered {_settings.Games.Count} games with saves, settings, or mods.", $"{_settings.Games.Count} Spiele mit Spielständen, Einstellungen oder Mods gefunden.")
                : Strings.T("Ready.", "Bereit."));
        }
        catch (Exception ex)
        {
            SetBusy(false, Strings.T($"Scan failed: {ex.Message}", $"Suche fehlgeschlagen: {ex.Message}"));
        }
        finally
        {
            OperationProgressBar.IsIndeterminate = false;
        }
    }

    private void LoadHistory()
    {
        _historyItems.Clear();
        foreach (var entry in _settingsStore.LoadHistory())
            _historyItems.Add(new HistoryDisplayItem(entry));
    }

    private async Task RefreshBackedUpGamesAsync()
    {
        _backedUpGames.Clear();
        var resolvedRoot = DriveService.ResolveBackupRoot(_settings);
        if (string.IsNullOrWhiteSpace(resolvedRoot))
        {
            RestoreDriveInfoText.Text = Strings.T("External backup drive is not connected.", "Externes Backup-Laufwerk ist nicht verbunden.");
            SelectedRestoreGameTitle.Text = Strings.T("Connect your external drive to view backups", "Externes Laufwerk anschließen, um Backups anzuzeigen");
            SnapshotComboBox.ItemsSource = null;
            RestoreNowButton.IsEnabled = false;
            OpenBackupFolderButton.IsEnabled = false;
            return;
        }

        RestoreDriveInfoText.Text = Strings.T($"Scanning {resolvedRoot}...", $"Durchsuche {resolvedRoot}...");
        var backups = await Task.Run(() => _restoreEngine.DiscoverBackups(resolvedRoot));
        foreach (var item in backups)
            _backedUpGames.Add(item);

        RestoreDriveInfoText.Text = backups.Count == 0
            ? Strings.T($"No backups found yet under {resolvedRoot}.", $"Noch keine Backups unter {resolvedRoot} gefunden.")
            : Strings.T($"Found {backups.Count} backed-up games under {resolvedRoot}.", $"{backups.Count} gesicherte Spiele unter {resolvedRoot} gefunden.");
    }

    private void UpdateScheduleStatusText()
    {
        var installed = TaskSchedulerService.IsScheduledTaskInstalled();
        var freqLocalized = string.Equals(_settings.ScheduledBackupFrequency, "Weekly", StringComparison.OrdinalIgnoreCase)
            ? Strings.T("Weekly", "Wöchentlich")
            : Strings.T("Daily", "Täglich");

        ScheduleStatusText.Text = installed
            ? Strings.T($"Status: Active ({freqLocalized} at {_settings.ScheduledBackupTime})", $"Status: Aktiv ({freqLocalized} um {_settings.ScheduledBackupTime})")
            : Strings.T("Status: Not scheduled", "Status: Nicht geplant");
    }

    private void SetBusy(bool busy, string? status = null)
    {
        _isBusy = busy;
        ScanGamesButton.IsEnabled = !busy;
        AddGameButton.IsEnabled = !busy;
        BackupSelectedButton.IsEnabled = !busy;
        ForceSnapshotButton.IsEnabled = !busy;
        RefreshBackupsButton.IsEnabled = !busy;
        RestoreNowButton.IsEnabled = !busy && RestoreGamesListView.SelectedItem is BackedUpGameInfo;
        OperationProgressBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        CancelOperationButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        if (!busy)
            OperationProgressBar.Value = 0;
        if (status is not null)
            StatusTextBlock.Text = status;
    }

    private async Task ExecuteBackupAsync(IReadOnlyList<GameProfile> games, string trigger, bool forceSnapshot)
    {
        if (_isBusy)
            return;

        if (games.Count == 0)
        {
            StatusTextBlock.Text = "No enabled games selected for backup.";
            return;
        }

        var resolvedRoot = DriveService.ResolveBackupRoot(_settings);
        if (string.IsNullOrWhiteSpace(resolvedRoot))
        {
            await ShowMessageAsync("External Drive Not Ready", "Connect your configured external drive or select a valid backup folder first.");
            return;
        }

        using var runLock = SettingsStore.TryAcquireBackupRunLock(TimeSpan.Zero);
        if (runLock is null)
        {
            await ShowMessageAsync("Backup Already Running", "Another Nax-GameBackup run (such as a scheduled task) is currently in progress.");
            return;
        }

        _activeOperationCts = new CancellationTokenSource();
        SetBusy(true, $"Starting backup for {games.Count} game(s)...");
        OperationProgressBar.IsIndeterminate = false;

        var progress = new Progress<BackupProgress>(p =>
        {
            OperationProgressBar.Value = p.PercentComplete;
            StatusTextBlock.Text = $"{p.CurrentGame} - {p.CurrentAction}: {p.CurrentFile} ({p.FilesCopied} files, {ExternalDriveInfo.FormatBytes(p.BytesCopied)})";
        });

        try
        {
            var ct = _activeOperationCts.Token;
            var summary = await Task.Run(() => _backupEngine.RunBackupAsync(
                _settings,
                games,
                resolvedRoot,
                forceSnapshot,
                progress,
                ct), ct);

            if (trigger == "Auto-Connect")
            {
                lock (_settingsSync)
                {
                    _settings.LastAutoBackupUtc = DateTimeOffset.UtcNow;
                }
            }

            _settingsStore.SaveSettings(_settings);
            foreach (var row in _allGames)
                row.RefreshDisplay();

            var summaryText = summary.Cancelled
                ? Strings.T(
                    $"Cancelled after {summary.SucceededCount} game(s), {summary.TotalFilesCopied} files copied.",
                    $"Abgebrochen nach {summary.SucceededCount} Spiel(en), {summary.TotalFilesCopied} Dateien kopiert.")
                : Strings.T(
                    $"{summary.SucceededCount} succeeded, {summary.FailedCount} failed, {summary.TotalFilesCopied} files ({ExternalDriveInfo.FormatBytes(summary.TotalBytesCopied)}).",
                    $"{summary.SucceededCount} erfolgreich, {summary.FailedCount} fehlgeschlagen, {summary.TotalFilesCopied} Dateien ({ExternalDriveInfo.FormatBytes(summary.TotalBytesCopied)}).");

            var localizedTrigger = trigger switch
            {
                "Manual" => Strings.T("Manual", "Manuell"),
                "Manual (Forced)" => Strings.T("Manual (Forced)", "Manuell (Erzwungen)"),
                "Manual (Single)" => Strings.T("Manual (Single)", "Manuell (Einzeln)"),
                "Auto-Connect" => Strings.T("Auto-Connect", "Auto-Verbindung"),
                _ => trigger
            };

            _settingsStore.AppendHistory(new BackupHistoryEntry
            {
                TimestampUtc = summary.FinishedUtc,
                Trigger = localizedTrigger,
                BackupRootPath = summary.BackupRootPath,
                GamesSucceeded = summary.SucceededCount,
                GamesFailed = summary.FailedCount,
                FilesCopied = summary.TotalFilesCopied,
                BytesCopied = summary.TotalBytesCopied,
                Cancelled = summary.Cancelled,
                Summary = summaryText
            });

            LoadHistory();
            UpdateDriveStatusBadge();
            SetBusy(false, Strings.T($"Backup finished: {summaryText}", $"Backup abgeschlossen: {summaryText}"));

            if (summary.FailedCount > 0)
            {
                var failures = string.Join("\n", summary.Results.Where(r => !r.Succeeded).Select(r => $"- {r.GameName}: {r.ErrorMessage}"));
                await ShowMessageAsync("Backup Completed with Errors", failures);
            }
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Backup failed: {ex.Message}");
            await ShowMessageAsync("Backup Error", ex.Message);
        }
        finally
        {
            _activeOperationCts?.Dispose();
            _activeOperationCts = null;
        }
    }

    private void DriveMonitor_ExternalDriveConnected(object? sender, string resolvedRoot)
    {
        DispatcherQueue.TryEnqueue(async () =>
        {
            LoadDrives();
            if (!_isBusy && _settings.AutoBackupOnDriveConnect)
            {
                var enabled = _settings.Games.Where(g => g.Enabled).ToList();
                await ExecuteBackupAsync(enabled, "Auto-Connect", forceSnapshot: false);
            }
        });
    }

    private void DriveComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _isUpdatingDriveUi || DriveComboBox.SelectedItem is not DriveDisplayItem item)
            return;

        SetBackupRoot(Path.Combine(item.Drive.RootPath, "Nax-GameBackups"), item.Drive);
    }

    private void BackupRootTextBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_isInitializing || string.IsNullOrWhiteSpace(BackupRootTextBox.Text))
            return;

        SetBackupRoot(BackupRootTextBox.Text);
    }

    private async void BrowseRootButton_Click(object sender, RoutedEventArgs e)
    {
        var folder = await PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(folder))
            SetBackupRoot(folder);
    }

    private void RefreshDrivesButton_Click(object sender, RoutedEventArgs e)
    {
        LoadDrives();
        StatusTextBlock.Text = $"Found {_availableDrives.Count} ready drive(s).";
    }

    private void MainPivot_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MainPivot.SelectedIndex == 1)
            _ = RefreshBackedUpGamesAsync();
        else if (MainPivot.SelectedIndex == 2)
        {
            LoadHistory();
            UpdateScheduleStatusText();
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => ApplyGameFilter();

    private async void ScanGamesButton_Click(object sender, RoutedEventArgs e) => await ScanAndMergeGamesAsync(showStatus: true);

    private void GameCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitializing)
            _settingsStore.SaveSettings(_settings);
    }

    private void BackupScope_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
            return;

        lock (_settingsSync)
        {
            _settings.BackupSaves = IncludeSavesCheckBox.IsChecked == true;
            _settings.BackupSettings = IncludeSettingsCheckBox.IsChecked == true;
            _settings.BackupMods = IncludeModsCheckBox.IsChecked == true;
        }

        _settingsStore.SaveSettings(_settings);
    }

    private async void BackupCheckedButton_Click(object sender, RoutedEventArgs e)
    {
        var enabled = _settings.Games.Where(g => g.Enabled).ToList();
        await ExecuteBackupAsync(enabled, "Manual", forceSnapshot: false);
    }

    private async void ForceSnapshotButton_Click(object sender, RoutedEventArgs e)
    {
        var enabled = _settings.Games.Where(g => g.Enabled).ToList();
        await ExecuteBackupAsync(enabled, "Manual (Forced)", forceSnapshot: true);
    }

    private async void BackupSingleGameButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
            return;

        if (sender is Button { Tag: GameRowItem row })
        {
            var wasEnabled = row.Profile.Enabled;
            row.Profile.Enabled = true;
            try
            {
                await ExecuteBackupAsync(new[] { row.Profile }, "Manual (Single)", forceSnapshot: false);
            }
            finally
            {
                row.Profile.Enabled = wasEnabled;
                _settingsStore.SaveSettings(_settings);
            }
        }
    }

    private async void AddGameButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
            return;

        var profile = new GameProfile
        {
            Name = string.Empty,
            Launcher = GameLauncher.Custom,
            IsCustom = true,
            Enabled = true
        };

        if (await ShowEditGameDialogAsync(profile, isNew: true))
        {
            _settings.Games.Add(profile);
            _settingsStore.SaveSettings(_settings);
            RebuildGameRows();
            StatusTextBlock.Text = $"Added '{profile.Name}'.";
        }
    }

    private async void EditGameButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
            return;

        if (sender is Button { Tag: GameRowItem row })
        {
            if (await ShowEditGameDialogAsync(row.Profile, isNew: false))
            {
                _settingsStore.SaveSettings(_settings);
                row.RefreshDisplay();
                StartBackgroundStatsRefresh();
                StatusTextBlock.Text = $"Updated '{row.Profile.Name}'.";
            }
        }
    }

    private void RemoveGameButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
            return;

        if (sender is Button { Tag: GameRowItem row })
        {
            _settings.Games.Remove(row.Profile);
            _settingsStore.SaveSettings(_settings);
            RebuildGameRows();
            StatusTextBlock.Text = $"Removed '{row.Profile.Name}' from backup list (existing backups on external drive are kept).";
        }
    }

    private async void RefreshBackupsButton_Click(object sender, RoutedEventArgs e) => await RefreshBackedUpGamesAsync();

    private void RestoreGamesListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RestoreGamesListView.SelectedItem is not BackedUpGameInfo selected)
        {
            SelectedRestoreGameTitle.Text = Strings.T("Select a backed-up game on the left", "Links ein gesichertes Spiel auswählen");
            SnapshotComboBox.ItemsSource = null;
            ModSnapshotComboBox.ItemsSource = null;
            RestoreNowButton.IsEnabled = false;
            OpenBackupFolderButton.IsEnabled = false;
            return;
        }

        SelectedRestoreGameTitle.Text = selected.GameName;
        var items = selected.Snapshots.Select(s => new SnapshotDisplayItem(s)).ToList();
        SnapshotComboBox.ItemsSource = items;
        SnapshotComboBox.SelectedIndex = items.Count > 0 ? 0 : -1;

        var modItems = selected.ModSnapshots.Select(s => new SnapshotDisplayItem(s)).ToList();
        ModSnapshotComboBox.ItemsSource = modItems;
        ModSnapshotComboBox.SelectedIndex = modItems.Count > 0 ? 0 : -1;

        RestoreModsCheckBox.IsEnabled = selected.HasModBackup;
        if (!selected.HasModBackup)
            RestoreModsCheckBox.IsChecked = false;

        RestoreNowButton.IsEnabled = !_isBusy && (items.Count > 0 || selected.HasModBackup);
        OpenBackupFolderButton.IsEnabled = Directory.Exists(selected.BackupFolderPath);
    }

    private async void RestoreNowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || RestoreGamesListView.SelectedItem is not BackedUpGameInfo game)
            return;

        var snapshot = (SnapshotComboBox.SelectedItem as SnapshotDisplayItem)?.Snapshot;
        var modSnapshot = (ModSnapshotComboBox.SelectedItem as SnapshotDisplayItem)?.Snapshot;
        var restoreSaves = RestoreSavesCheckBox.IsChecked == true;
        var restoreSettings = RestoreSettingsCheckBox.IsChecked == true;
        var restoreMods = RestoreModsCheckBox.IsChecked == true;

        if (!restoreSaves && !restoreSettings && !restoreMods)
        {
            await ShowMessageAsync("Nothing Selected", "Select at least one category (Saves, Settings, or Mods) to restore.");
            return;
        }

        var confirm = new ContentDialog
        {
            Title = $"Restore {game.GameName}?",
            Content = "Existing local saves and settings will be backed up to %LOCALAPPDATA%\\Nax-GameBackup\\PreRestore before files are restored.",
            PrimaryButtonText = "Restore",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
            return;

        _activeOperationCts = new CancellationTokenSource();
        SetBusy(true, $"Restoring {game.GameName}...");
        OperationProgressBar.IsIndeterminate = true;

        var progress = new Progress<BackupProgress>(p =>
        {
            StatusTextBlock.Text = $"{p.CurrentGame} — {p.CurrentAction}: {p.CurrentFile} ({p.FilesCopied} files)";
        });

        try
        {
            var ct = _activeOperationCts.Token;
            var request = new RestoreRequest
            {
                Game = game,
                Snapshot = snapshot,
                ModSnapshot = modSnapshot,
                RestoreSaves = restoreSaves,
                RestoreSettings = restoreSettings,
                RestoreMods = restoreMods
            };
            var result = await Task.Run(() => _restoreEngine.RestoreAsync(request, progress, ct), ct);

            SetBusy(false, result.Succeeded
                ? $"Restored {result.FilesRestored} files ({ExternalDriveInfo.FormatBytes(result.BytesRestored)})."
                : $"Restore failed: {result.ErrorMessage}");

            if (result.Succeeded)
            {
                var extra = string.IsNullOrWhiteSpace(result.PreRestoreBackupPath)
                    ? string.Empty
                    : $"\n\nPre-restore safety copy saved at:\n{result.PreRestoreBackupPath}";
                await ShowMessageAsync("Restore Complete", $"Restored {result.FilesRestored} files for {game.GameName}.{extra}");
            }
            else
            {
                await ShowMessageAsync("Restore Failed", result.ErrorMessage ?? "Unknown error.");
            }
        }
        finally
        {
            OperationProgressBar.IsIndeterminate = false;
            _activeOperationCts?.Dispose();
            _activeOperationCts = null;
        }
    }

    private void OpenBackupFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (RestoreGamesListView.SelectedItem is BackedUpGameInfo game && Directory.Exists(game.BackupFolderPath))
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{game.BackupFolderPath}\"") { UseShellExecute = true });
        }
    }

    private void PolicySettings_Changed(object sender, object e)
    {
        if (_isInitializing)
            return;

        lock (_settingsSync)
        {
            if (!double.IsNaN(RetentionNumberBox.Value))
                _settings.MaxSnapshotsPerGame = (int)Math.Clamp(RetentionNumberBox.Value, 1, 100);
            _settings.AutoBackupOnDriveConnect = AutoConnectToggle.IsOn;
            if (!double.IsNaN(CooldownNumberBox.Value))
                _settings.AutoBackupCooldownHours = (int)Math.Clamp(CooldownNumberBox.Value, 1, 168);
        }

        _settingsStore.SaveSettings(_settings);
    }

    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || LanguageComboBox.SelectedItem is not ComboBoxItem item)
            return;

        var lang = item.Tag?.ToString() ?? "Auto";
        lock (_settingsSync)
        {
            _settings.Language = lang;
        }
        _settingsStore.SaveSettings(_settings);
        Strings.SetLanguage(lang);
        ApplyLanguage();
    }

    private async void UpgradeFromSetupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy)
            return;

        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add(".exe");
        var hwnd = WindowNative.GetWindowHandle(this);
        InitializeWithWindow.Initialize(picker, hwnd);
        var file = await picker.PickSingleFileAsync();
        if (file is null || !File.Exists(file.Path))
            return;

        try
        {
            Process.Start(new ProcessStartInfo(file.Path, "/CLOSEAPPLICATIONS /RESTARTAPPLICATIONS")
            {
                UseShellExecute = true
            });
            Close();
        }
        catch (Exception ex)
        {
            await ShowMessageAsync(
                Strings.T("Upgrade Error", "Upgrade-Fehler"),
                ex.Message);
        }
    }

    private async void ApplyScheduleButton_Click(object sender, RoutedEventArgs e)
    {
        var freq = ScheduleFrequencyCombo.SelectedIndex == 1 ? "Weekly" : "Daily";
        var time = string.IsNullOrWhiteSpace(ScheduleTimeTextBox.Text) ? "21:00" : ScheduleTimeTextBox.Text.Trim();
        var exePath = Environment.ProcessPath ?? string.Empty;

        var (ok, message) = TaskSchedulerService.CreateOrUpdateSchedule(exePath, freq, time);
        if (ok)
        {
            _settings.ScheduledBackupEnabled = true;
            _settings.ScheduledBackupFrequency = freq;
            _settings.ScheduledBackupTime = time;
            _settingsStore.SaveSettings(_settings);
        }

        UpdateScheduleStatusText();
        StatusTextBlock.Text = message;
        if (!ok)
            await ShowMessageAsync("Task Scheduler", message);
    }

    private async void RemoveScheduleButton_Click(object sender, RoutedEventArgs e)
    {
        var (ok, message) = TaskSchedulerService.RemoveSchedule();
        if (ok)
        {
            _settings.ScheduledBackupEnabled = false;
            _settingsStore.SaveSettings(_settings);
        }

        UpdateScheduleStatusText();
        StatusTextBlock.Text = message;
        if (!ok)
            await ShowMessageAsync("Task Scheduler", message);
    }

    private void CancelOperationButton_Click(object sender, RoutedEventArgs e)
    {
        _activeOperationCts?.Cancel();
        StatusTextBlock.Text = "Cancelling...";
    }

    private async Task<bool> ShowEditGameDialogAsync(GameProfile profile, bool isNew)
    {
        var workingTargets = profile.Targets
            .Select(t => new BackupTarget
            {
                Id = t.Id,
                Category = t.Category,
                Label = t.Label,
                Path = t.Path,
                FilePattern = t.FilePattern,
                Enabled = t.Enabled,
                IsAutoDetected = t.IsAutoDetected
            })
            .ToList();

        var nameBox = new TextBox { Header = "Game Name", Text = profile.Name, PlaceholderText = "e.g. Cyberpunk 2077" };
        var targetsPanel = new StackPanel { Spacing = 8 };

        void RenderTargets()
        {
            targetsPanel.Children.Clear();
            foreach (var target in workingTargets)
            {
                var row = new Grid { ColumnSpacing = 6 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var catCombo = new ComboBox { Width = 110 };
                catCombo.Items.Add(TargetCategory.Saves);
                catCombo.Items.Add(TargetCategory.Settings);
                catCombo.Items.Add(TargetCategory.Mods);
                catCombo.SelectedItem = target.Category;
                catCombo.SelectionChanged += (_, _) =>
                {
                    if (catCombo.SelectedItem is TargetCategory c) target.Category = c;
                };

                var pathBox = new TextBox { Text = target.Path, PlaceholderText = "Folder path..." };
                pathBox.TextChanged += (_, _) => target.Path = pathBox.Text;

                var browseBtn = new Button { Content = "..." };
                browseBtn.Click += async (_, _) =>
                {
                    var picked = await PickFolderAsync();
                    if (!string.IsNullOrWhiteSpace(picked))
                    {
                        target.Path = picked;
                        pathBox.Text = picked;
                    }
                };

                var delBtn = new Button { Content = "X" };
                delBtn.Click += (_, _) =>
                {
                    workingTargets.Remove(target);
                    RenderTargets();
                };

                Grid.SetColumn(catCombo, 0);
                Grid.SetColumn(pathBox, 1);
                Grid.SetColumn(browseBtn, 2);
                Grid.SetColumn(delBtn, 3);

                row.Children.Add(catCombo);
                row.Children.Add(pathBox);
                row.Children.Add(browseBtn);
                row.Children.Add(delBtn);
                targetsPanel.Children.Add(row);
            }
        }

        if (workingTargets.Count == 0)
        {
            workingTargets.Add(new BackupTarget { Category = TargetCategory.Saves, Label = "Saves", Enabled = true });
        }

        RenderTargets();

        var addTargetBtn = new Button { Content = "+ Add Folder Target" };
        addTargetBtn.Click += (_, _) =>
        {
            workingTargets.Add(new BackupTarget { Category = TargetCategory.Mods, Label = "Custom Folder", Enabled = true });
            RenderTargets();
        };

        var rootPanel = new StackPanel { Spacing = 12, MinWidth = 520 };
        rootPanel.Children.Add(nameBox);
        rootPanel.Children.Add(new TextBlock { Text = "Folders (Saves & Settings = versioned snapshots, Mods = incremental mirror)", Style = (Style)Application.Current.Resources["MutedTextStyle"] });
        rootPanel.Children.Add(new ScrollViewer { MaxHeight = 280, Content = targetsPanel });
        rootPanel.Children.Add(addTargetBtn);

        var dialog = new ContentDialog
        {
            Title = isNew ? "Add Custom Game" : $"Edit {profile.Name}",
            Content = rootPanel,
            PrimaryButtonText = "Save",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = Content.XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            return false;

        var trimmedName = nameBox.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName))
            return false;

        profile.Name = trimmedName;
        profile.Targets = workingTargets
            .Where(t => !string.IsNullOrWhiteSpace(t.Path))
            .Select(t =>
            {
                t.Path = PathSafety.NormalizePath(t.Path);
                if (string.IsNullOrWhiteSpace(t.Label))
                    t.Label = t.Category.ToString();
                return t;
            })
            .ToList();

        return true;
    }

    private async Task<string?> PickFolderAsync()
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        var hwnd = WindowNative.GetWindowHandle(this);
        InitializeWithWindow.Initialize(picker, hwnd);
        var folder = await picker.PickSingleFolderAsync();
        return folder?.Path;
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            CloseButtonText = "OK",
            XamlRoot = Content.XamlRoot
        };
        await dialog.ShowAsync();
    }
}
