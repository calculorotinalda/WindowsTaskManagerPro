using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WindowsTaskManagerPro.Models;

namespace WindowsTaskManagerPro.ViewModels;

public partial class TaskEditorViewModel : ObservableObject
{
    public bool IsEditMode { get; }
    public string? OriginalTaskPath { get; }
    public string DialogTitle => IsEditMode ? $"Editar Tarefa — {TaskName}" : "Criar Nova Tarefa Agendada";

    // General
    [ObservableProperty] private string _taskName = string.Empty;
    [ObservableProperty] private string _folderPath = "\\";
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private string _author = Environment.UserName;
    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private string _userId = $"{Environment.UserDomainName}\\{Environment.UserName}";
    [ObservableProperty] private string _password = string.Empty;
    [ObservableProperty] private bool _runWhetherUserIsLoggedOn;
    [ObservableProperty] private bool _doNotStorePassword = true;
    [ObservableProperty] private bool _runWithHighestPrivileges;

    public ObservableCollection<string> AvailableFolders { get; } = new();

    // Actions
    public ObservableCollection<TaskActionModel> Actions { get; } = new();
    [ObservableProperty] private TaskActionModel? _selectedAction;
    [ObservableProperty] private string _newActionExecutable = string.Empty;
    [ObservableProperty] private string _newActionArguments = string.Empty;
    [ObservableProperty] private string _newActionWorkingDir = string.Empty;

    // Triggers (Visual Schedule Editor)
    public ObservableCollection<TaskTriggerModel> Triggers { get; } = new();
    [ObservableProperty] private TaskTriggerModel? _selectedTrigger;

    [ObservableProperty] private TaskTriggerKind _editorTriggerKind = TaskTriggerKind.Daily;
    [ObservableProperty] private bool _editorTriggerEnabled = true;
    [ObservableProperty] private DateTime _editorStartDate = DateTime.Today;
    [ObservableProperty] private string _editorStartTime = DateTime.Now.AddMinutes(5).ToString("HH:mm");
    [ObservableProperty] private bool _editorHasEndBoundary;
    [ObservableProperty] private DateTime _editorEndDate = DateTime.Today.AddMonths(6);
    [ObservableProperty] private int _editorDaysInterval = 1;
    [ObservableProperty] private int _editorWeeksInterval = 1;
    [ObservableProperty] private bool _daySun;
    [ObservableProperty] private bool _dayMon = true;
    [ObservableProperty] private bool _dayTue;
    [ObservableProperty] private bool _dayWed;
    [ObservableProperty] private bool _dayThu;
    [ObservableProperty] private bool _dayFri;
    [ObservableProperty] private bool _daySat;
    [ObservableProperty] private string _editorDaysOfMonth = "1";
    [ObservableProperty] private bool _editorRunLastDayOfMonth;
    [ObservableProperty] private int _editorDelaySeconds;
    [ObservableProperty] private string _editorLogonUser = string.Empty;
    [ObservableProperty] private string _editorEventLog = "System";
    [ObservableProperty] private string _editorEventSource = string.Empty;
    [ObservableProperty] private string _editorEventIdText = string.Empty;
    [ObservableProperty] private bool _editorRepeatEnabled;
    [ObservableProperty] private int _editorRepeatIntervalMinutes = 30;
    [ObservableProperty] private int _editorRepeatDurationHours = 24;
    [ObservableProperty] private bool _editorRepeatIndefinitely;
    [ObservableProperty] private bool _editorStopAtDurationEnd;

    // Conditions
    [ObservableProperty] private bool _disallowStartIfOnBatteries;
    [ObservableProperty] private bool _stopIfGoingOnBatteries;
    [ObservableProperty] private bool _wakeToRun;
    [ObservableProperty] private bool _runOnlyIfIdle;
    [ObservableProperty] private int _idleDurationMinutes = 10;
    [ObservableProperty] private int _idleWaitTimeoutMinutes = 60;
    [ObservableProperty] private bool _stopOnIdleEnd = true;
    [ObservableProperty] private bool _runOnlyIfNetworkAvailable;

    // Settings & Failure Recovery
    [ObservableProperty] private bool _allowDemandStart = true;
    [ObservableProperty] private bool _startWhenAvailable = true;
    [ObservableProperty] private bool _restartOnFailure;
    [ObservableProperty] private int _restartIntervalMinutes = 5;
    [ObservableProperty] private int _restartCount = 3;
    [ObservableProperty] private int _executionTimeLimitHours = 72;
    [ObservableProperty] private bool _allowHardTerminate = true;
    [ObservableProperty] private bool _hidden;
    [ObservableProperty] private string _multipleInstancesPolicy = "IgnoreNew";
    [ObservableProperty] private int _priority = 7;

    [ObservableProperty] private string _validationError = string.Empty;

    public IReadOnlyList<KeyValuePair<TaskTriggerKind, string>> TriggerKindOptions { get; } = new[]
    {
        new KeyValuePair<TaskTriggerKind, string>(TaskTriggerKind.Once, "Execução única"),
        new KeyValuePair<TaskTriggerKind, string>(TaskTriggerKind.Daily, "Diária"),
        new KeyValuePair<TaskTriggerKind, string>(TaskTriggerKind.Weekly, "Semanal"),
        new KeyValuePair<TaskTriggerKind, string>(TaskTriggerKind.Monthly, "Mensal"),
        new KeyValuePair<TaskTriggerKind, string>(TaskTriggerKind.AtStartup, "Ao iniciar o Windows"),
        new KeyValuePair<TaskTriggerKind, string>(TaskTriggerKind.AtLogon, "No início de sessão"),
        new KeyValuePair<TaskTriggerKind, string>(TaskTriggerKind.OnEvent, "Mediante evento"),
        new KeyValuePair<TaskTriggerKind, string>(TaskTriggerKind.CustomInterval, "Intervalo personalizado")
    };

    public IReadOnlyList<string> MultipleInstancePolicies { get; } = new[]
    {
        "IgnoreNew", "Parallel", "Queue", "StopExisting"
    };

    public IReadOnlyList<string> EventLogOptions { get; } = new[]
    {
        "System", "Application", "Security", "Microsoft-Windows-TaskScheduler/Operational"
    };

    public TaskEditorViewModel(IEnumerable<string> folders, ScheduledTaskItem? existing = null, string? defaultFolder = null)
    {
        foreach (var f in folders)
            AvailableFolders.Add(f);
        if (AvailableFolders.Count == 0)
            AvailableFolders.Add("\\");

        if (existing != null)
        {
            IsEditMode = true;
            OriginalTaskPath = existing.Path;
            TaskName = existing.Name;
            FolderPath = string.IsNullOrWhiteSpace(existing.FolderPath) ? "\\" : existing.FolderPath;
            if (!AvailableFolders.Contains(FolderPath)) AvailableFolders.Add(FolderPath);
            Description = existing.Description;
            Author = existing.Author;
            Enabled = existing.Enabled;
            UserId = string.IsNullOrWhiteSpace(existing.UserId) ? $"{Environment.UserDomainName}\\{Environment.UserName}" : existing.UserId;
            RunWithHighestPrivileges = existing.RunWithHighestPrivileges;
            RunWhetherUserIsLoggedOn = existing.RunWhetherLoggedOn;

            foreach (var a in existing.Actions)
            {
                Actions.Add(new TaskActionModel
                {
                    Executable = a.Executable,
                    Arguments = a.Arguments,
                    WorkingDirectory = a.WorkingDirectory
                });
            }

            foreach (var t in existing.Triggers)
            {
                Triggers.Add(t);
            }

            DisallowStartIfOnBatteries = existing.Conditions.DisallowStartIfOnBatteries;
            StopIfGoingOnBatteries = existing.Conditions.StopIfGoingOnBatteries;
            WakeToRun = existing.Conditions.WakeToRun;
            RunOnlyIfIdle = existing.Conditions.RunOnlyIfIdle;
            IdleDurationMinutes = existing.Conditions.IdleDurationMinutes;
            IdleWaitTimeoutMinutes = existing.Conditions.IdleWaitTimeoutMinutes;
            StopOnIdleEnd = existing.Conditions.StopOnIdleEnd;
            RunOnlyIfNetworkAvailable = existing.Conditions.RunOnlyIfNetworkAvailable;

            AllowDemandStart = existing.Settings.AllowDemandStart;
            StartWhenAvailable = existing.Settings.StartWhenAvailable;
            RestartOnFailure = existing.Settings.RestartOnFailure;
            RestartIntervalMinutes = existing.Settings.RestartIntervalMinutes;
            RestartCount = existing.Settings.RestartCount;
            ExecutionTimeLimitHours = existing.Settings.ExecutionTimeLimitHours;
            AllowHardTerminate = existing.Settings.AllowHardTerminate;
            Hidden = existing.Settings.Hidden;
            MultipleInstancesPolicy = existing.Settings.MultipleInstancesPolicy;
            Priority = existing.Settings.Priority;
        }
        else
        {
            IsEditMode = false;
            FolderPath = !string.IsNullOrWhiteSpace(defaultFolder) ? defaultFolder : "\\";
            if (!AvailableFolders.Contains(FolderPath)) AvailableFolders.Add(FolderPath);
        }
    }

    [RelayCommand]
    private void BrowseExecutable()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Selecionar Executável ou Script",
            Filter = "Executáveis e Scripts (*.exe;*.bat;*.cmd;*.ps1;*.vbs)|*.exe;*.bat;*.cmd;*.ps1;*.vbs|Todos os ficheiros (*.*)|*.*"
        };
        if (dlg.ShowDialog() == true)
        {
            NewActionExecutable = dlg.FileName;
            if (string.IsNullOrWhiteSpace(NewActionWorkingDir))
                NewActionWorkingDir = System.IO.Path.GetDirectoryName(dlg.FileName) ?? string.Empty;
        }
    }

    [RelayCommand]
    private void AddAction()
    {
        if (string.IsNullOrWhiteSpace(NewActionExecutable))
        {
            ValidationError = "Indique o caminho do executável ou script antes de adicionar a ação.";
            return;
        }
        ValidationError = string.Empty;
        Actions.Add(new TaskActionModel
        {
            Executable = NewActionExecutable.Trim(),
            Arguments = NewActionArguments.Trim(),
            WorkingDirectory = NewActionWorkingDir.Trim()
        });
        NewActionExecutable = string.Empty;
        NewActionArguments = string.Empty;
        NewActionWorkingDir = string.Empty;
    }

    [RelayCommand]
    private void RemoveAction(TaskActionModel? action)
    {
        var target = action ?? SelectedAction;
        if (target != null) Actions.Remove(target);
    }

    [RelayCommand]
    private void AddTrigger()
    {
        ValidationError = string.Empty;
        if (!TimeSpan.TryParse(EditorStartTime, out var tod))
            tod = DateTime.Now.TimeOfDay;

        var startBoundary = EditorStartDate.Date + tod;
        int? parsedEventId = int.TryParse(EditorEventIdText.Trim(), out var eid) ? eid : null;

        var trigger = new TaskTriggerModel
        {
            Kind = EditorTriggerKind,
            Enabled = EditorTriggerEnabled,
            StartBoundary = startBoundary,
            HasEndBoundary = EditorHasEndBoundary,
            EndBoundary = EditorEndDate.Date + new TimeSpan(23, 59, 0),
            DaysInterval = (short)Math.Clamp(EditorDaysInterval, 1, 365),
            WeeksInterval = (short)Math.Clamp(EditorWeeksInterval, 1, 52),
            Sunday = DaySun,
            Monday = DayMon,
            Tuesday = DayTue,
            Wednesday = DayWed,
            Thursday = DayThu,
            Friday = DayFri,
            Saturday = DaySat,
            DaysOfMonthCsv = string.IsNullOrWhiteSpace(EditorDaysOfMonth) ? "1" : EditorDaysOfMonth.Trim(),
            RunOnLastDayOfMonth = EditorRunLastDayOfMonth,
            DelaySeconds = Math.Max(0, EditorDelaySeconds),
            LogonUserId = EditorLogonUser.Trim(),
            EventLogName = string.IsNullOrWhiteSpace(EditorEventLog) ? "System" : EditorEventLog.Trim(),
            EventSource = EditorEventSource.Trim(),
            EventId = parsedEventId,
            RepeatEnabled = EditorRepeatEnabled || EditorTriggerKind == TaskTriggerKind.CustomInterval,
            RepeatIntervalMinutes = Math.Max(1, EditorRepeatIntervalMinutes),
            RepeatDurationHours = Math.Max(1, EditorRepeatDurationHours),
            RepeatIndefinitely = EditorRepeatIndefinitely,
            StopAtDurationEnd = EditorStopAtDurationEnd
        };

        Triggers.Add(trigger);
    }

    [RelayCommand]
    private void RemoveTrigger(TaskTriggerModel? trigger)
    {
        var target = trigger ?? SelectedTrigger;
        if (target != null) Triggers.Remove(target);
    }

    [RelayCommand]
    private void SetSystemUser() => UserId = "NT AUTHORITY\\SYSTEM";

    [RelayCommand]
    private void SetCurrentUser() => UserId = $"{Environment.UserDomainName}\\{Environment.UserName}";

    public TaskDefinitionRequest? BuildValidatedRequest()
    {
        ValidationError = string.Empty;
        if (string.IsNullOrWhiteSpace(TaskName))
        {
            ValidationError = "O nome da tarefa é obrigatório.";
            return null;
        }

        if (TaskName.IndexOfAny(new[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
        {
            ValidationError = "O nome da tarefa contém caracteres inválidos (\\ / : * ? \" < > |).";
            return null;
        }

        // If user typed an executable into the input box without clicking "+ Adicionar Ação", include it automatically!
        if (!string.IsNullOrWhiteSpace(NewActionExecutable))
        {
            AddAction();
        }

        if (Actions.Count == 0)
        {
            ValidationError = "Adicione pelo menos uma ação executável (separador 'Ações').";
            return null;
        }

        return new TaskDefinitionRequest
        {
            Name = TaskName.Trim(),
            FolderPath = string.IsNullOrWhiteSpace(FolderPath) ? "\\" : FolderPath.Trim(),
            Description = Description.Trim(),
            Author = Author.Trim(),
            Enabled = Enabled,
            UserId = UserId.Trim(),
            Password = string.IsNullOrEmpty(Password) ? null : Password,
            RunWhetherUserIsLoggedOn = RunWhetherUserIsLoggedOn,
            DoNotStorePassword = DoNotStorePassword,
            RunWithHighestPrivileges = RunWithHighestPrivileges,
            Actions = Actions.ToList(),
            Triggers = Triggers.ToList(),
            Conditions = new TaskConditionsModel
            {
                DisallowStartIfOnBatteries = DisallowStartIfOnBatteries,
                StopIfGoingOnBatteries = StopIfGoingOnBatteries,
                WakeToRun = WakeToRun,
                RunOnlyIfIdle = RunOnlyIfIdle,
                IdleDurationMinutes = IdleDurationMinutes,
                IdleWaitTimeoutMinutes = IdleWaitTimeoutMinutes,
                StopOnIdleEnd = StopOnIdleEnd,
                RunOnlyIfNetworkAvailable = RunOnlyIfNetworkAvailable
            },
            Settings = new TaskSettingsModel
            {
                AllowDemandStart = AllowDemandStart,
                StartWhenAvailable = StartWhenAvailable,
                RestartOnFailure = RestartOnFailure,
                RestartIntervalMinutes = RestartIntervalMinutes,
                RestartCount = RestartCount,
                ExecutionTimeLimitHours = ExecutionTimeLimitHours,
                AllowHardTerminate = AllowHardTerminate,
                Hidden = Hidden,
                MultipleInstancesPolicy = MultipleInstancesPolicy,
                Priority = Priority
            }
        };
    }
}
