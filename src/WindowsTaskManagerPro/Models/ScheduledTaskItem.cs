using CommunityToolkit.Mvvm.ComponentModel;

namespace WindowsTaskManagerPro.Models;

public partial class ScheduledTaskItem : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string FolderPath { get; set; } = "\\";
    public string Description { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string StateRaw { get; set; } = "Unknown";
    public string StateDisplay { get; set; } = "Desconhecido";
    public bool Enabled { get; set; }
    public bool IsRunning { get; set; }
    public bool IsHidden { get; set; }
    public bool IsSystemCritical { get; set; }
    public string ProtectionReason { get; set; } = string.Empty;

    public DateTime? LastRunTime { get; set; }
    public DateTime? NextRunTime { get; set; }
    public int LastTaskResult { get; set; }
    public string LastResultHex => $"0x{LastTaskResult:X}";
    public string LastResultDescription { get; set; } = string.Empty;
    public bool HasError { get; set; }

    public string Executable { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string ActionsSummary { get; set; } = string.Empty;
    public List<TaskActionModel> Actions { get; set; } = new();

    public string UserId { get; set; } = string.Empty;
    public bool RunWithHighestPrivileges { get; set; }
    public string LogonTypeDisplay { get; set; } = string.Empty;
    public bool RunWhetherLoggedOn { get; set; }

    public string TriggerSummary { get; set; } = string.Empty;
    public string PrimaryScheduleType { get; set; } = "Sem agendamento";
    public List<TaskTriggerModel> Triggers { get; set; } = new();

    public TaskConditionsModel Conditions { get; set; } = new();
    public TaskSettingsModel Settings { get; set; } = new();

    public string RawXml { get; set; } = string.Empty;

    public string LastRunDisplay =>
        LastRunTime.HasValue && LastRunTime.Value.Year > 1999
            ? LastRunTime.Value.ToString("dd/MM/yyyy HH:mm:ss")
            : "Nunca executada";

    public string NextRunDisplay =>
        NextRunTime.HasValue && NextRunTime.Value.Year > 1999
            ? NextRunTime.Value.ToString("dd/MM/yyyy HH:mm:ss")
            : "—";

    public string CategoryBadge => IsSystemCritical ? "Sistema" : "Utilizador";
}
