using System.IO;
using System.Text;
using System.Text.Json;
using WindowsTaskManagerPro.Models;

namespace WindowsTaskManagerPro.Services;

public class LoggingService
{
    private readonly object _lock = new();
    private readonly string _appDataDir;
    private readonly string _logsDir;
    private readonly string _historyFile;
    private readonly List<AppLogEntry> _recentLogs = new();
    private readonly List<ActivityHistoryEntry> _history = new();
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public event Action<AppLogEntry>? LogAdded;
    public event Action<ActivityHistoryEntry>? HistoryAdded;

    public string LogsDirectory => _logsDir;
    public string AppDataDirectory => _appDataDir;

    public LoggingService()
    {
        _appDataDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsTaskManagerPro");
        _logsDir = Path.Combine(_appDataDir, "logs");
        _historyFile = Path.Combine(_appDataDir, "history.json");

        Directory.CreateDirectory(_appDataDir);
        Directory.CreateDirectory(_logsDir);

        LoadHistoryFromDisk();
        LoadTodayLogsFromDisk();
    }

    public IReadOnlyList<AppLogEntry> GetLogs()
    {
        lock (_lock)
        {
            return _recentLogs.ToList();
        }
    }

    public IReadOnlyList<ActivityHistoryEntry> GetHistory()
    {
        lock (_lock)
        {
            return _history.ToList();
        }
    }

    public void Log(string level, string category, string message, string details = "")
    {
        var entry = new AppLogEntry
        {
            Timestamp = DateTime.Now,
            Level = level.ToUpperInvariant(),
            Category = category,
            Message = message,
            Details = details
        };

        lock (_lock)
        {
            _recentLogs.Insert(0, entry);
            if (_recentLogs.Count > 2000)
                _recentLogs.RemoveRange(2000, _recentLogs.Count - 2000);

            try
            {
                var logFile = Path.Combine(_logsDir, $"app_{DateTime.Now:yyyyMMdd}.log");
                var line = $"[{entry.Timestamp:yyyy-MM-dd HH:mm:ss.fff}] [{entry.Level}] [{entry.Category}] {entry.Message}";
                if (!string.IsNullOrWhiteSpace(entry.Details))
                    line += $" | {entry.Details.Replace(Environment.NewLine, " ")}";
                File.AppendAllText(logFile, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // Avoid recursive failure if disk write is temporarily locked
            }
        }

        LogAdded?.Invoke(entry);
    }

    public void LogInfo(string category, string message, string details = "") => Log("INFO", category, message, details);
    public void LogWarn(string category, string message, string details = "") => Log("WARN", category, message, details);
    public void LogError(string category, string message, string details = "") => Log("ERROR", category, message, details);
    public void LogSecurity(string category, string message, string details = "") => Log("SECURITY", category, message, details);

    public void RecordActivity(
        string operationType,
        string taskName,
        string taskPath,
        string result,
        string message,
        string errorMessage = "",
        bool isElevated = false)
    {
        var entry = new ActivityHistoryEntry
        {
            Timestamp = DateTime.Now,
            OperationType = operationType,
            TaskName = taskName,
            TaskPath = taskPath,
            Result = result,
            Message = message,
            ErrorMessage = errorMessage,
            UserName = Environment.UserName,
            IsElevated = isElevated
        };

        lock (_lock)
        {
            _history.Insert(0, entry);
            if (_history.Count > 3000)
                _history.RemoveRange(3000, _history.Count - 3000);
            SaveHistoryToDiskLocked();
        }

        var logLevel = result switch
        {
            "Erro" => "ERROR",
            "Bloqueado" => "SECURITY",
            "Aviso" => "WARN",
            _ => "INFO"
        };
        Log(logLevel, operationType, $"{taskName}: {message}", errorMessage);
        HistoryAdded?.Invoke(entry);
    }

    public void ExportHistory(string filePath)
    {
        List<ActivityHistoryEntry> snapshot;
        lock (_lock) { snapshot = _history.ToList(); }

        if (filePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            File.WriteAllText(filePath, JsonSerializer.Serialize(snapshot, _jsonOptions), Encoding.UTF8);
        }
        else
        {
            var sb = new StringBuilder();
            sb.AppendLine("DataHora;Operacao;Tarefa;Caminho;Resultado;Mensagem;Erro;Utilizador;Admin");
            foreach (var h in snapshot)
            {
                sb.AppendLine(string.Join(";",
                    EscapeCsv(h.TimestampDisplay),
                    EscapeCsv(h.OperationType),
                    EscapeCsv(h.TaskName),
                    EscapeCsv(h.TaskPath),
                    EscapeCsv(h.Result),
                    EscapeCsv(h.Message),
                    EscapeCsv(h.ErrorMessage),
                    EscapeCsv(h.UserName),
                    h.IsElevated ? "Sim" : "Nao"));
            }
            File.WriteAllText(filePath, sb.ToString(), new UTF8Encoding(true));
        }
    }

    public void ExportLogs(string filePath)
    {
        List<AppLogEntry> snapshot;
        lock (_lock) { snapshot = _recentLogs.ToList(); }

        var sb = new StringBuilder();
        foreach (var l in snapshot)
        {
            sb.AppendLine($"[{l.TimestampDisplay}] [{l.Level}] [{l.Category}] {l.Message}" +
                          (string.IsNullOrWhiteSpace(l.Details) ? "" : $" | {l.Details}"));
        }
        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }

    public void ClearInMemoryLogs()
    {
        lock (_lock)
        {
            _recentLogs.Clear();
        }
    }

    private void LoadHistoryFromDisk()
    {
        try
        {
            if (File.Exists(_historyFile))
            {
                var json = File.ReadAllText(_historyFile, Encoding.UTF8);
                var items = JsonSerializer.Deserialize<List<ActivityHistoryEntry>>(json);
                if (items != null)
                {
                    _history.AddRange(items.OrderByDescending(i => i.Timestamp).Take(3000));
                }
            }
        }
        catch
        {
            // Corrupted file fallback
        }
    }

    private void SaveHistoryToDiskLocked()
    {
        try
        {
            var json = JsonSerializer.Serialize(_history, _jsonOptions);
            File.WriteAllText(_historyFile, json, Encoding.UTF8);
        }
        catch
        {
        }
    }

    private void LoadTodayLogsFromDisk()
    {
        try
        {
            var logFile = Path.Combine(_logsDir, $"app_{DateTime.Now:yyyyMMdd}.log");
            if (!File.Exists(logFile)) return;

            var lines = Enumerable.Reverse(File.ReadAllLines(logFile, Encoding.UTF8)).Take(300);
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                _recentLogs.Add(ParseLogLine(line));
            }
        }
        catch
        {
        }
    }

    private static AppLogEntry ParseLogLine(string line)
    {
        try
        {
            // Format: [yyyy-MM-dd HH:mm:ss.fff] [LEVEL] [Category] Message | Details
            if (line.StartsWith("["))
            {
                var p1 = line.IndexOf(']');
                var p2 = line.IndexOf('[', p1 + 1);
                var p3 = line.IndexOf(']', p2 + 1);
                var p4 = line.IndexOf('[', p3 + 1);
                var p5 = line.IndexOf(']', p4 + 1);
                if (p1 > 0 && p3 > p2 && p5 > p4)
                {
                    var tsStr = line.Substring(1, p1 - 1);
                    var level = line.Substring(p2 + 1, p3 - p2 - 1);
                    var cat = line.Substring(p4 + 1, p5 - p4 - 1);
                    var rest = line.Substring(p5 + 1).Trim();
                    var parts = rest.Split(" | ", 2, StringSplitOptions.None);
                    DateTime.TryParse(tsStr, out var ts);
                    return new AppLogEntry
                    {
                        Timestamp = ts == default ? DateTime.Now : ts,
                        Level = level,
                        Category = cat,
                        Message = parts[0],
                        Details = parts.Length > 1 ? parts[1] : ""
                    };
                }
            }
        }
        catch
        {
        }

        return new AppLogEntry { Timestamp = DateTime.Now, Level = "INFO", Category = "Sistema", Message = line };
    }

    private static string EscapeCsv(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        if (value.Contains(';') || value.Contains('"') || value.Contains('\n'))
            return $"\"{value.Replace("\"", "\"\"")}\"";
        return value;
    }
}
