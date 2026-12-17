using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using MuGenAI.Core.Paths;

namespace MuGenAI.Core.Services;

public sealed record LogEntry(DateTimeOffset Timestamp, string Level, string Message)
{
    public string Formatted => $"[{Timestamp:HH:mm:ss}] [{Level}] {Message}";
}

// Pencatat log terpusat (ring-buffer memori + file harian di data/logs/) dengan redaksi otomatis nilai sensitif.
public sealed partial class LogHub
{
    private readonly PortablePaths _paths;
    private readonly object _sync = new();
    private readonly int _maxEntries;

    public LogHub(PortablePaths paths, int maxEntries = 500)
    {
        _paths = paths;
        _maxEntries = Math.Max(1, maxEntries);
    }

    public ObservableCollection<LogEntry> Entries { get; } = [];

    public event EventHandler<LogEntry>? EntryAdded;
    public event EventHandler? Cleared;

    public void Info(string message) => Write("INFO", message);
    public void Warn(string message) => Write("WARN", message);
    public void Error(string message) => Write("ERROR", message);

    public IReadOnlyList<LogEntry> GetSnapshot()
    {
        lock (_sync)
        {
            return [.. Entries];
        }
    }

    public void Clear()
    {
        lock (_sync)
        {
            Entries.Clear();
        }

        Cleared?.Invoke(this, EventArgs.Empty);
    }

    public static string RedactSensitive(string? input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var result = BearerTokenRegex().Replace(input, "$1[REDACTED]");
        result = KeyValueSecretRegex().Replace(result, "$1=[REDACTED]");
        return result;
    }

    private void Write(string level, string message)
    {
        var safeMessage = RedactSensitive(message);
        var entry = new LogEntry(DateTimeOffset.Now, level, safeMessage);

        lock (_sync)
        {
            if (Entries.Count >= _maxEntries)
                Entries.RemoveAt(0);

            Entries.Add(entry);

            try
            {
                Directory.CreateDirectory(_paths.LogsDirectory);
                var logFile = Path.Combine(_paths.LogsDirectory, $"mugenai-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(logFile, entry.Formatted + Environment.NewLine);
            }
            catch
            {
                // Abaikan kegagalan I/O log agar tidak mengganggu alur utama aplikasi
            }
        }

        EntryAdded?.Invoke(this, entry);
    }

    [GeneratedRegex(@"(?i)(Bearer\s+)[A-Za-z0-9\-._~+/]+=*")]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)\b(access_token|refresh_token|id_token|api_key|apikey|token|secret|password|cookie|authorization)\s*[:=]\s*([^\s;&,]+)")]
    private static partial Regex KeyValueSecretRegex();
}
