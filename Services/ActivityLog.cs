using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using MonitorWizard.Configuration;

namespace MonitorWizard.Services;

public enum LogLevel
{
    Debug,
    Info,
    Warning,
    Error
}

public sealed record LogEntry(DateTime Time, LogLevel Level, string Message)
{
    // Get-only: the XAML compiler cannot handle init-only properties.
    public DateTime Time { get; } = Time;

    public LogLevel Level { get; } = Level;

    public string Message { get; } = Message;

    public string TimeText => Time.ToString("HH:mm:ss");

    public string Glyph => Level switch
    {
        LogLevel.Error => "\uEA39",
        LogLevel.Warning => "\uE7BA",
        _ => "\uE946"
    };
}

/// <summary>
/// Info, warnings and errors are shown in the app. Everything, including debug detail, also goes
/// to a file, but only while <see cref="AppSettings.DebugFileLogging"/> is on.
/// </summary>
public sealed class ActivityLog(SettingsStore settings, DispatcherQueue dispatcher)
{
    private const int MaxVisibleEntries = 200;
    private const long MaxFileBytes = 512 * 1024;

    private readonly object _fileLock = new();

    public static string LogFolder { get; } = Path.Combine(SettingsStore.DataFolder, "logs");

    private static readonly string LogPath = Path.Combine(LogFolder, "debug.log");
    private static readonly string PreviousLogPath = Path.Combine(LogFolder, "debug.previous.log");

    public ObservableCollection<LogEntry> Entries { get; } = [];

    public void Debug(string message) => Write(LogLevel.Debug, message);

    public void Info(string message) => Write(LogLevel.Info, message);

    public void Warning(string message) => Write(LogLevel.Warning, message);

    public void Error(string message) => Write(LogLevel.Error, message);

    public long GetFileSize()
    {
        lock (_fileLock)
        {
            return new[] { LogPath, PreviousLogPath }
                .Select(path => new FileInfo(path))
                .Where(file => file.Exists)
                .Sum(file => file.Length);
        }
    }

    public void DeleteFiles()
    {
        lock (_fileLock)
        {
            File.Delete(LogPath);
            File.Delete(PreviousLogPath);
        }
    }

    private void Write(LogLevel level, string message)
    {
        var entry = new LogEntry(DateTime.Now, level, message);

        if (settings.Current.DebugFileLogging)
        {
            WriteToFile(entry);
        }

        if (level == LogLevel.Debug)
        {
            return;
        }

        if (dispatcher.HasThreadAccess)
        {
            Show(entry);
        }
        else
        {
            dispatcher.TryEnqueue(() => Show(entry));
        }
    }

    private void Show(LogEntry entry)
    {
        Entries.Insert(0, entry);

        while (Entries.Count > MaxVisibleEntries)
        {
            Entries.RemoveAt(Entries.Count - 1);
        }
    }

    private void WriteToFile(LogEntry entry)
    {
        try
        {
            lock (_fileLock)
            {
                Directory.CreateDirectory(LogFolder);

                var file = new FileInfo(LogPath);
                if (file.Exists && file.Length > MaxFileBytes)
                {
                    File.Move(LogPath, PreviousLogPath, overwrite: true);
                }

                File.AppendAllText(
                    LogPath,
                    $"{entry.Time:yyyy-MM-dd HH:mm:ss.fff} [{entry.Level}] {entry.Message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Diagnostics must never break switching.
        }
    }
}
