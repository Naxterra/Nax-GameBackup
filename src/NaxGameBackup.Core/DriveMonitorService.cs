namespace NaxGameBackup.Core;

public sealed class DriveMonitorService : IDisposable
{
    private readonly Func<AppSettings> _getSettings;
    private readonly PeriodicTimer _timer;
    private CancellationTokenSource? _cts;
    private Task? _loopTask;
    private bool _wasConnected;

    public event EventHandler<string>? ExternalDriveConnected;

    public DriveMonitorService(Func<AppSettings> getSettings, TimeSpan? pollInterval = null)
    {
        _getSettings = getSettings;
        _timer = new PeriodicTimer(pollInterval ?? TimeSpan.FromSeconds(5));
    }

    public void Start()
    {
        if (_cts is not null)
            return;

        _wasConnected = DriveService.ResolveBackupRoot(_getSettings()) is not null;
        _cts = new CancellationTokenSource();
        _loopTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        try
        {
            while (await _timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                var settings = _getSettings();
                var resolved = DriveService.ResolveBackupRoot(settings);
                var isConnected = resolved is not null;

                if (isConnected && !_wasConnected && settings.AutoBackupOnDriveConnect)
                {
                    var cooldown = TimeSpan.FromHours(Math.Max(1, settings.AutoBackupCooldownHours));
                    var now = DateTimeOffset.UtcNow;
                    if (settings.LastAutoBackupUtc is null || (now - settings.LastAutoBackupUtc.Value) >= cooldown)
                    {
                        ExternalDriveConnected?.Invoke(this, resolved!);
                    }
                }

                _wasConnected = isConnected;
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _timer.Dispose();
        _cts?.Dispose();
    }
}
