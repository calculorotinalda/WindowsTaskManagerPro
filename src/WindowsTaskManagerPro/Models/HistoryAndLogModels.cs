namespace WindowsTaskManagerPro.Models;

public class ActivityHistoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string OperationType { get; set; } = string.Empty; // Criar, Modificar, Eliminar, Executar, Parar, Ativar, Desativar, Registo, Backup, Restauro, Permissões, Erro
    public string TaskName { get; set; } = string.Empty;
    public string TaskPath { get; set; } = string.Empty;
    public string Result { get; set; } = "Sucesso"; // Sucesso, Erro, Aviso, Bloqueado
    public string Message { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public string UserName { get; set; } = Environment.UserName;
    public bool IsElevated { get; set; }

    public string TimestampDisplay => Timestamp.ToString("dd/MM/yyyy HH:mm:ss");
}

public class AppLogEntry
{
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public string Level { get; set; } = "INFO"; // INFO, WARN, ERROR, SECURITY
    public string Category { get; set; } = "Sistema";
    public string Message { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;

    public string TimestampDisplay => Timestamp.ToString("dd/MM/yyyy HH:mm:ss.fff");
}

public class ToastNotification
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string Severity { get; set; } = "Info"; // Success, Info, Warning, Error
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public class AppSettings
{
    public string Theme { get; set; } = "Dark"; // Dark or Light
    public int AutoRefreshSeconds { get; set; } = 30;
    public bool ConfirmBeforeDelete { get; set; } = true;
    public bool ConfirmBeforeStop { get; set; } = true;
    public bool ProtectCriticalSystemTasks { get; set; } = true;
    public bool BackupXmlBeforeDelete { get; set; } = true;
    public bool ShowHiddenTasks { get; set; } = true;
    public string DefaultBackupDirectory { get; set; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WindowsTaskManagerPro_Backups");
}

public class XmlValidationResult
{
    public bool IsValid { get; set; }
    public string ErrorMessage { get; set; } = string.Empty;
    public string SuggestedName { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int ActionCount { get; set; }
    public int TriggerCount { get; set; }
}

public class DashboardPayload
{
    public string Theme { get; set; } = "Dark";
    public int TotalTasks { get; set; }
    public int ActiveTasks { get; set; }
    public int DisabledTasks { get; set; }
    public int RunningTasks { get; set; }
    public int ErrorTasks { get; set; }
    public int SystemTasks { get; set; }
    public int UserTasks { get; set; }
    public string SchedulerServiceState { get; set; } = "Desconhecido";
    public bool SchedulerServiceRunning { get; set; }
    public bool IsAdministrator { get; set; }
    public string LastUpdated { get; set; } = string.Empty;
    public List<DashboardTaskSummary> RecentExecutions { get; set; } = new();
    public List<DashboardTaskSummary> UpcomingExecutions { get; set; } = new();
    public List<DashboardChartSlice> FolderDistribution { get; set; } = new();
    public List<DashboardChartSlice> TriggerDistribution { get; set; } = new();
}

public class DashboardTaskSummary
{
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string State { get; set; } = string.Empty;
    public string Time { get; set; } = string.Empty;
    public string ResultHex { get; set; } = string.Empty;
    public string ResultDesc { get; set; } = string.Empty;
    public bool HasError { get; set; }
    public bool IsRunning { get; set; }
    public bool IsSystem { get; set; }
    public string ScheduleType { get; set; } = string.Empty;
}

public class DashboardChartSlice
{
    public string Label { get; set; } = string.Empty;
    public int Count { get; set; }
    public string Color { get; set; } = "#38BDF8";
}

public class ScheduleOverviewItem
{
    public string TaskName { get; set; } = string.Empty;
    public string TaskPath { get; set; } = string.Empty;
    public bool TaskEnabled { get; set; }
    public string TriggerType { get; set; } = string.Empty;
    public string TriggerSummary { get; set; } = string.Empty;
    public string NextRunDisplay { get; set; } = string.Empty;
    public DateTime? NextRunTime { get; set; }
    public string UserId { get; set; } = string.Empty;
    public bool IsSystemCritical { get; set; }
    public int HourOfDay { get; set; } = -1;
}
