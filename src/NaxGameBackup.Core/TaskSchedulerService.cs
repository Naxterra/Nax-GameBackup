using System.Diagnostics;

namespace NaxGameBackup.Core;

public static class TaskSchedulerService
{
    public const string TaskName = "Nax-GameBackup-Scheduled";

    public static bool IsScheduledTaskInstalled()
    {
        var (exitCode, _) = RunSchtasks($"/Query /TN \"{TaskName}\"");
        return exitCode == 0;
    }

    public static (bool Success, string Message) CreateOrUpdateSchedule(string executablePath, string frequency, string timeHHmm)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            return (false, $"Executable not found: {executablePath}");

        var scheduleType = string.Equals(frequency, "Weekly", StringComparison.OrdinalIgnoreCase)
            ? "WEEKLY /D SUN"
            : "DAILY";

        var parsedTime = TimeOnly.TryParse(timeHHmm, out var t) ? t.ToString("HH:mm") : "21:00";
        var taskRun = $"\\\"{executablePath}\\\" --backup-all --quiet";
        var args = $"/Create /F /TN \"{TaskName}\" /SC {scheduleType} /ST {parsedTime} /TR \"{taskRun}\"";

        var (exitCode, output) = RunSchtasks(args);
        return exitCode == 0
            ? (true, $"Scheduled {frequency.ToLowerInvariant()} backup at {parsedTime}.")
            : (false, $"Task Scheduler error: {output.Trim()}");
    }

    public static (bool Success, string Message) RemoveSchedule()
    {
        if (!IsScheduledTaskInstalled())
            return (true, "No scheduled backup task was registered.");

        var (exitCode, output) = RunSchtasks($"/Delete /F /TN \"{TaskName}\"");
        return exitCode == 0
            ? (true, "Scheduled backup task removed.")
            : (false, $"Task Scheduler error: {output.Trim()}");
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "schtasks.exe",
                    Arguments = arguments,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };

            process.Start();
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit(10000);
            var combined = string.IsNullOrWhiteSpace(stderr) ? stdout : $"{stdout}\n{stderr}";
            return (process.ExitCode, combined);
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }
}
