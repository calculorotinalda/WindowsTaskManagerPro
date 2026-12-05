namespace WindowsTaskManagerPro.Models;

public enum TaskTriggerKind
{
    Once,
    Daily,
    Weekly,
    Monthly,
    AtStartup,
    AtLogon,
    OnEvent,
    CustomInterval
}

public class TaskActionModel
{
    public string Executable { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;

    public string DisplayText => string.IsNullOrWhiteSpace(Arguments)
        ? Executable
        : $"{Executable} {Arguments}";
}

public class TaskTriggerModel
{
    public TaskTriggerKind Kind { get; set; } = TaskTriggerKind.Daily;
    public bool Enabled { get; set; } = true;
    public DateTime StartBoundary { get; set; } = DateTime.Now.AddMinutes(5);
    public bool HasEndBoundary { get; set; }
    public DateTime EndBoundary { get; set; } = DateTime.Now.AddYears(1);

    // Daily
    public short DaysInterval { get; set; } = 1;

    // Weekly
    public short WeeksInterval { get; set; } = 1;
    public bool Sunday { get; set; }
    public bool Monday { get; set; } = true;
    public bool Tuesday { get; set; }
    public bool Wednesday { get; set; }
    public bool Thursday { get; set; }
    public bool Friday { get; set; }
    public bool Saturday { get; set; }

    // Monthly
    public string DaysOfMonthCsv { get; set; } = "1";
    public bool RunOnLastDayOfMonth { get; set; }

    // Boot / Logon
    public int DelaySeconds { get; set; }
    public string LogonUserId { get; set; } = string.Empty;

    // Event
    public string EventLogName { get; set; } = "System";
    public string EventSource { get; set; } = string.Empty;
    public int? EventId { get; set; }
    public string CustomEventSubscription { get; set; } = string.Empty;

    // Repetition / Custom Interval
    public bool RepeatEnabled { get; set; }
    public int RepeatIntervalMinutes { get; set; } = 30;
    public int RepeatDurationHours { get; set; } = 24;
    public bool RepeatIndefinitely { get; set; }
    public bool StopAtDurationEnd { get; set; }

    public string KindDisplay => Kind switch
    {
        TaskTriggerKind.Once => "Execução única",
        TaskTriggerKind.Daily => "Diária",
        TaskTriggerKind.Weekly => "Semanal",
        TaskTriggerKind.Monthly => "Mensal",
        TaskTriggerKind.AtStartup => "Ao iniciar o Windows",
        TaskTriggerKind.AtLogon => "No início de sessão",
        TaskTriggerKind.OnEvent => "Mediante evento",
        TaskTriggerKind.CustomInterval => "Intervalo personalizado",
        _ => "Outro"
    };

    public string Summary
    {
        get
        {
            var baseText = Kind switch
            {
                TaskTriggerKind.Once => $"Uma vez em {StartBoundary:dd/MM/yyyy HH:mm}",
                TaskTriggerKind.Daily => $"Diariamente (cada {Math.Max(1, (int)DaysInterval)} dia(s)) às {StartBoundary:HH:mm}",
                TaskTriggerKind.Weekly => $"Semanalmente (cada {Math.Max(1, (int)WeeksInterval)} sem.) às {StartBoundary:HH:mm}",
                TaskTriggerKind.Monthly => $"Mensalmente (dias: {DaysOfMonthCsv}) às {StartBoundary:HH:mm}",
                TaskTriggerKind.AtStartup => DelaySeconds > 0 ? $"Ao iniciar o Windows (+{DelaySeconds}s)" : "Ao iniciar o Windows",
                TaskTriggerKind.AtLogon => string.IsNullOrWhiteSpace(LogonUserId) ? "No início de sessão (qualquer utilizador)" : $"No início de sessão ({LogonUserId})",
                TaskTriggerKind.OnEvent => EventId.HasValue ? $"Evento {EventLogName} (ID {EventId})" : $"Evento em {EventLogName}",
                TaskTriggerKind.CustomInterval => $"A cada {Math.Max(1, RepeatIntervalMinutes)} min desde {StartBoundary:dd/MM/yyyy HH:mm}",
                _ => KindDisplay
            };

            if (RepeatEnabled && Kind != TaskTriggerKind.CustomInterval)
            {
                var dur = RepeatIndefinitely ? "indefinidamente" : $"durante {RepeatDurationHours}h";
                baseText += $" • Repetir cada {RepeatIntervalMinutes}m ({dur})";
            }

            if (!Enabled)
            {
                baseText += " [Desativado]";
            }

            return baseText;
        }
    }
}

public class TaskConditionsModel
{
    public bool DisallowStartIfOnBatteries { get; set; }
    public bool StopIfGoingOnBatteries { get; set; }
    public bool WakeToRun { get; set; }
    public bool RunOnlyIfIdle { get; set; }
    public int IdleDurationMinutes { get; set; } = 10;
    public int IdleWaitTimeoutMinutes { get; set; } = 60;
    public bool StopOnIdleEnd { get; set; } = true;
    public bool RunOnlyIfNetworkAvailable { get; set; }
}

public class TaskSettingsModel
{
    public bool AllowDemandStart { get; set; } = true;
    public bool StartWhenAvailable { get; set; } = true;
    public bool RestartOnFailure { get; set; }
    public int RestartIntervalMinutes { get; set; } = 1;
    public int RestartCount { get; set; } = 3;
    public int ExecutionTimeLimitHours { get; set; } = 72;
    public bool AllowHardTerminate { get; set; } = true;
    public bool Hidden { get; set; }
    public string MultipleInstancesPolicy { get; set; } = "IgnoreNew";
    public int Priority { get; set; } = 7;
}

public class TaskDefinitionRequest
{
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = "\\";
    public string Description { get; set; } = string.Empty;
    public string Author { get; set; } = Environment.UserName;
    public bool Enabled { get; set; } = true;
    public string UserId { get; set; } = $"{Environment.UserDomainName}\\{Environment.UserName}";
    public string? Password { get; set; }
    public bool RunWhetherUserIsLoggedOn { get; set; }
    public bool DoNotStorePassword { get; set; } = true;
    public bool RunWithHighestPrivileges { get; set; }
    public List<TaskActionModel> Actions { get; set; } = new();
    public List<TaskTriggerModel> Triggers { get; set; } = new();
    public TaskConditionsModel Conditions { get; set; } = new();
    public TaskSettingsModel Settings { get; set; } = new();
}
