using System.IO;
using System.IO.Compression;
using System.ServiceProcess;
using System.Text;
using System.Xml.Linq;
using Microsoft.Win32.TaskScheduler;
using WindowsTaskManagerPro.Models;
using Task = System.Threading.Tasks.Task;
using WinTask = Microsoft.Win32.TaskScheduler.Task;

namespace WindowsTaskManagerPro.Services;

public class TaskSchedulerService
{
    private readonly SecurityService _security;
    private readonly LoggingService _logging;

    public TaskSchedulerService(SecurityService security, LoggingService logging)
    {
        _security = security;
        _logging = logging;
    }

    public (bool IsRunning, string StatusText) GetSchedulerServiceStatus()
    {
        try
        {
            using var sc = new ServiceController("Schedule");
            return sc.Status switch
            {
                ServiceControllerStatus.Running => (true, "Ativo (Em execução)"),
                ServiceControllerStatus.Stopped => (false, "Parado"),
                ServiceControllerStatus.Paused => (false, "Em pausa"),
                ServiceControllerStatus.StartPending => (false, "A iniciar..."),
                ServiceControllerStatus.StopPending => (false, "A parar..."),
                _ => (false, sc.Status.ToString())
            };
        }
        catch (Exception ex)
        {
            _logging.LogWarn("Agendador", "Não foi possível consultar o estado do serviço Schedule.", ex.Message);
            return (true, "Operacional (Acesso limitado)");
        }
    }

    public Task<(List<ScheduledTaskItem> Tasks, TaskFolderNode RootFolder, List<string> Warnings)> LoadAllAsync(bool includeHidden = true)
    {
        return Task.Run(() =>
        {
            var allTasks = new List<ScheduledTaskItem>();
            var warnings = new List<string>();
            TaskFolderNode rootNode;

            using var ts = new TaskService();
            rootNode = TraverseFolder(ts.RootFolder, allTasks, warnings, includeHidden);
            rootNode.IsExpanded = true;

            return (allTasks, rootNode, warnings);
        });
    }

    public List<string> GetAllFolderPaths()
    {
        var folders = new List<string>();
        try
        {
            using var ts = new TaskService();
            CollectFolderPaths(ts.RootFolder, folders);
        }
        catch (Exception ex)
        {
            _logging.LogWarn("Agendador", "Erro ao listar pastas do Agendador.", ex.Message);
        }
        if (folders.Count == 0) folders.Add("\\");
        return folders;
    }

    private void CollectFolderPaths(TaskFolder folder, List<string> paths)
    {
        paths.Add(folder.Path);
        try
        {
            foreach (var sub in folder.SubFolders)
            {
                CollectFolderPaths(sub, paths);
            }
        }
        catch
        {
        }
    }

    private TaskFolderNode TraverseFolder(TaskFolder folder, List<ScheduledTaskItem> collector, List<string> warnings, bool includeHidden)
    {
        var node = new TaskFolderNode
        {
            Name = string.IsNullOrEmpty(folder.Name) || folder.Path == "\\" ? "Biblioteca do Agendador (\\)" : folder.Name,
            Path = folder.Path,
            IsSystemFolder = folder.Path.StartsWith(@"\Microsoft", StringComparison.OrdinalIgnoreCase)
        };

        int directCount = 0;
        try
        {
            foreach (var task in folder.Tasks)
            {
                try
                {
                    if (!includeHidden && task.Definition.Settings.Hidden)
                        continue;

                    var mapped = MapTask(task, folder.Path);
                    collector.Add(mapped);
                    directCount++;
                }
                catch (UnauthorizedAccessException)
                {
                    warnings.Add($"Sem permissão para ler tarefa em {folder.Path}");
                }
                catch (Exception ex)
                {
                    warnings.Add($"Erro ao ler tarefa '{task.Name}': {ex.Message}");
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            warnings.Add($"Acesso negado às tarefas da pasta {folder.Path}");
        }
        catch (Exception ex)
        {
            warnings.Add($"Erro ao enumerar pasta {folder.Path}: {ex.Message}");
        }

        node.DirectTaskCount = directCount;
        int totalCount = directCount;

        try
        {
            foreach (var sub in folder.SubFolders.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var childNode = TraverseFolder(sub, collector, warnings, includeHidden);
                    node.Children.Add(childNode);
                    totalCount += childNode.TotalTaskCount;
                }
                catch (UnauthorizedAccessException)
                {
                    warnings.Add($"Acesso negado à subpasta {sub.Path}");
                }
                catch (Exception ex)
                {
                    warnings.Add($"Erro ao abrir subpasta {sub.Path}: {ex.Message}");
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            warnings.Add($"Acesso negado às subpastas de {folder.Path}");
        }

        node.TotalTaskCount = totalCount;
        return node;
    }

    private ScheduledTaskItem MapTask(WinTask task, string folderPath)
    {
        var def = task.Definition;
        var author = def.RegistrationInfo.Author ?? string.Empty;
        var userId = def.Principal.UserId ?? def.Principal.GroupId ?? "N/D";
        var isCritical = _security.IsCriticalSystemTask(task.Path, author, userId);

        var actions = new List<TaskActionModel>();
        foreach (var act in def.Actions)
        {
            if (act is ExecAction exec)
            {
                actions.Add(new TaskActionModel
                {
                    Executable = exec.Path ?? string.Empty,
                    Arguments = exec.Arguments ?? string.Empty,
                    WorkingDirectory = exec.WorkingDirectory ?? string.Empty
                });
            }
            else
            {
                actions.Add(new TaskActionModel
                {
                    Executable = $"[{act.ActionType}] {act}",
                    Arguments = string.Empty,
                    WorkingDirectory = string.Empty
                });
            }
        }

        var triggers = new List<TaskTriggerModel>();
        foreach (var trig in def.Triggers)
        {
            triggers.Add(MapTrigger(trig));
        }

        var state = task.State;
        var stateDisplay = state switch
        {
            TaskState.Ready => "Pronta",
            TaskState.Running => "Em execução",
            TaskState.Disabled => "Desativada",
            TaskState.Queued => "Em fila",
            _ => "Desconhecido"
        };

        var primaryExec = actions.FirstOrDefault();
        var lastResult = task.LastTaskResult;
        var lastRun = task.LastRunTime;
        var nextRun = task.NextRunTime;

        string xml = string.Empty;
        try { xml = task.Xml; } catch { }

        return new ScheduledTaskItem
        {
            Name = task.Name,
            Path = task.Path,
            FolderPath = folderPath,
            Description = def.RegistrationInfo.Description ?? string.Empty,
            Author = author,
            StateRaw = state.ToString(),
            StateDisplay = stateDisplay,
            Enabled = task.Enabled,
            IsRunning = state == TaskState.Running,
            IsHidden = def.Settings.Hidden,
            IsSystemCritical = isCritical,
            ProtectionReason = isCritical ? _security.GetProtectionReason(task.Path, author, userId) : string.Empty,
            LastRunTime = lastRun.Year > 1999 ? lastRun : null,
            NextRunTime = nextRun.Year > 1999 ? nextRun : null,
            LastTaskResult = lastResult,
            LastResultDescription = _security.ExplainTaskResultCode(lastResult),
            HasError = lastRun.Year > 1999 && _security.IsErrorResultCode(lastResult),
            Executable = primaryExec?.Executable ?? "(Sem ação executável)",
            Arguments = primaryExec?.Arguments ?? string.Empty,
            WorkingDirectory = primaryExec?.WorkingDirectory ?? string.Empty,
            ActionsSummary = actions.Count == 0
                ? "Sem ações"
                : actions.Count == 1 ? actions[0].DisplayText : $"{actions[0].DisplayText} (+{actions.Count - 1})",
            Actions = actions,
            UserId = userId,
            RunWithHighestPrivileges = def.Principal.RunLevel == TaskRunLevel.Highest,
            LogonTypeDisplay = def.Principal.LogonType.ToString(),
            RunWhetherLoggedOn = def.Principal.LogonType is TaskLogonType.S4U or TaskLogonType.Password or TaskLogonType.ServiceAccount,
            Triggers = triggers,
            TriggerSummary = triggers.Count == 0
                ? "Manual / Sem agendamento"
                : string.Join(" | ", triggers.Select(t => t.Summary)),
            PrimaryScheduleType = triggers.Count == 0 ? "Manual" : triggers[0].KindDisplay,
            Conditions = new TaskConditionsModel
            {
                DisallowStartIfOnBatteries = def.Settings.DisallowStartIfOnBatteries,
                StopIfGoingOnBatteries = def.Settings.StopIfGoingOnBatteries,
                WakeToRun = def.Settings.WakeToRun,
                RunOnlyIfIdle = def.Settings.RunOnlyIfIdle,
                IdleDurationMinutes = Math.Max(1, (int)def.Settings.IdleSettings.IdleDuration.TotalMinutes),
                IdleWaitTimeoutMinutes = Math.Max(1, (int)def.Settings.IdleSettings.WaitTimeout.TotalMinutes),
                StopOnIdleEnd = def.Settings.IdleSettings.StopOnIdleEnd,
                RunOnlyIfNetworkAvailable = def.Settings.RunOnlyIfNetworkAvailable
            },
            Settings = new TaskSettingsModel
            {
                AllowDemandStart = def.Settings.AllowDemandStart,
                StartWhenAvailable = def.Settings.StartWhenAvailable,
                RestartOnFailure = def.Settings.RestartCount > 0,
                RestartIntervalMinutes = Math.Max(1, (int)def.Settings.RestartInterval.TotalMinutes),
                RestartCount = def.Settings.RestartCount,
                ExecutionTimeLimitHours = def.Settings.ExecutionTimeLimit == TimeSpan.Zero
                    ? 0
                    : Math.Max(1, (int)def.Settings.ExecutionTimeLimit.TotalHours),
                AllowHardTerminate = def.Settings.AllowHardTerminate,
                Hidden = def.Settings.Hidden,
                MultipleInstancesPolicy = def.Settings.MultipleInstances.ToString(),
                Priority = (int)def.Settings.Priority
            },
            RawXml = xml
        };
    }

    private static TaskTriggerModel MapTrigger(Trigger trig)
    {
        var model = new TaskTriggerModel
        {
            Enabled = trig.Enabled,
            StartBoundary = trig.StartBoundary.Year > 1999 ? trig.StartBoundary : DateTime.Now,
            HasEndBoundary = trig.EndBoundary.Year > 1999 && trig.EndBoundary.Year < 9999,
            EndBoundary = trig.EndBoundary.Year > 1999 && trig.EndBoundary.Year < 9999 ? trig.EndBoundary : DateTime.Now.AddYears(1),
            RepeatEnabled = trig.Repetition.Interval > TimeSpan.Zero,
            RepeatIntervalMinutes = trig.Repetition.Interval > TimeSpan.Zero ? Math.Max(1, (int)trig.Repetition.Interval.TotalMinutes) : 30,
            RepeatIndefinitely = trig.Repetition.Duration == TimeSpan.Zero,
            RepeatDurationHours = trig.Repetition.Duration > TimeSpan.Zero ? Math.Max(1, (int)trig.Repetition.Duration.TotalHours) : 24,
            StopAtDurationEnd = trig.Repetition.StopAtDurationEnd
        };

        switch (trig)
        {
            case DailyTrigger dt:
                model.Kind = TaskTriggerKind.Daily;
                model.DaysInterval = dt.DaysInterval;
                break;
            case WeeklyTrigger wt:
                model.Kind = TaskTriggerKind.Weekly;
                model.WeeksInterval = wt.WeeksInterval;
                model.Sunday = wt.DaysOfWeek.HasFlag(DaysOfTheWeek.Sunday);
                model.Monday = wt.DaysOfWeek.HasFlag(DaysOfTheWeek.Monday);
                model.Tuesday = wt.DaysOfWeek.HasFlag(DaysOfTheWeek.Tuesday);
                model.Wednesday = wt.DaysOfWeek.HasFlag(DaysOfTheWeek.Wednesday);
                model.Thursday = wt.DaysOfWeek.HasFlag(DaysOfTheWeek.Thursday);
                model.Friday = wt.DaysOfWeek.HasFlag(DaysOfTheWeek.Friday);
                model.Saturday = wt.DaysOfWeek.HasFlag(DaysOfTheWeek.Saturday);
                break;
            case MonthlyTrigger mt:
                model.Kind = TaskTriggerKind.Monthly;
                model.DaysOfMonthCsv = mt.DaysOfMonth.Length > 0 ? string.Join(",", mt.DaysOfMonth) : "1";
                model.RunOnLastDayOfMonth = mt.RunOnLastDayOfMonth;
                break;
            case BootTrigger bt:
                model.Kind = TaskTriggerKind.AtStartup;
                model.DelaySeconds = (int)bt.Delay.TotalSeconds;
                break;
            case LogonTrigger lt:
                model.Kind = TaskTriggerKind.AtLogon;
                model.DelaySeconds = (int)lt.Delay.TotalSeconds;
                model.LogonUserId = lt.UserId ?? string.Empty;
                break;
            case EventTrigger et:
                model.Kind = TaskTriggerKind.OnEvent;
                model.CustomEventSubscription = et.Subscription ?? string.Empty;
                ParseEventSubscription(et.Subscription, model);
                break;
            case TimeTrigger:
                model.Kind = model.RepeatEnabled ? TaskTriggerKind.CustomInterval : TaskTriggerKind.Once;
                break;
            default:
                model.Kind = TaskTriggerKind.Once;
                break;
        }

        return model;
    }

    private static void ParseEventSubscription(string? subscription, TaskTriggerModel model)
    {
        if (string.IsNullOrWhiteSpace(subscription)) return;
        try
        {
            var doc = XDocument.Parse(subscription);
            var selectEl = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Select");
            if (selectEl != null)
            {
                model.EventLogName = selectEl.Attribute("Path")?.Value ?? "System";
                var text = selectEl.Value;
                var idx = text.IndexOf("EventID=", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                {
                    var numStr = new string(text.Substring(idx + 8).TakeWhile(char.IsDigit).ToArray());
                    if (int.TryParse(numStr, out var eid))
                        model.EventId = eid;
                }
            }
        }
        catch
        {
        }
    }

    public Task<ScheduledTaskItem?> GetTaskAsync(string taskPath)
    {
        return Task.Run(() =>
        {
            using var ts = new TaskService();
            var t = ts.GetTask(taskPath);
            if (t == null) return null;
            return MapTask(t, t.Folder.Path);
        });
    }

    public bool TaskExists(string folderPath, string taskName)
    {
        using var ts = new TaskService();
        var normalizedFolder = NormalizeFolderPath(folderPath);
        var fullPath = normalizedFolder == "\\" ? $"\\{taskName}" : $"{normalizedFolder}\\{taskName}";
        return ts.GetTask(fullPath) != null;
    }

    public Task CreateOrUpdateTaskAsync(TaskDefinitionRequest req, bool isEdit, string? originalTaskPath = null)
    {
        return Task.Run(() =>
        {
            if (string.IsNullOrWhiteSpace(req.Name))
                throw new ArgumentException("O nome da tarefa é obrigatório.");
            if (req.Actions.Count == 0 || req.Actions.All(a => string.IsNullOrWhiteSpace(a.Executable)))
                throw new ArgumentException("É obrigatório definir pelo menos uma ação executável.");

            using var ts = new TaskService();
            var targetFolderPath = NormalizeFolderPath(req.FolderPath);
            var targetFolder = EnsureFolder(ts, targetFolderPath);

            var td = ts.NewTask();
            td.RegistrationInfo.Description = req.Description ?? string.Empty;
            td.RegistrationInfo.Author = string.IsNullOrWhiteSpace(req.Author) ? _security.CurrentUserName : req.Author;
            td.RegistrationInfo.Date = DateTime.Now;

            // Principal / Security context
            var userId = string.IsNullOrWhiteSpace(req.UserId) ? _security.CurrentUserName : req.UserId.Trim();
            bool isServiceAcct = userId.Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) ||
                                 userId.Equals("NT AUTHORITY\\SYSTEM", StringComparison.OrdinalIgnoreCase) ||
                                 userId.Equals("NT AUTHORITY\\LOCAL SERVICE", StringComparison.OrdinalIgnoreCase) ||
                                 userId.Equals("NT AUTHORITY\\NETWORK SERVICE", StringComparison.OrdinalIgnoreCase);

            td.Principal.UserId = userId;
            td.Principal.RunLevel = req.RunWithHighestPrivileges ? TaskRunLevel.Highest : TaskRunLevel.LUA;

            TaskLogonType logonType;
            string? password = null;
            if (isServiceAcct)
            {
                logonType = TaskLogonType.ServiceAccount;
            }
            else if (req.RunWhetherUserIsLoggedOn)
            {
                if (!req.DoNotStorePassword && !string.IsNullOrEmpty(req.Password))
                {
                    logonType = TaskLogonType.Password;
                    password = req.Password;
                }
                else
                {
                    logonType = TaskLogonType.S4U;
                }
            }
            else
            {
                logonType = TaskLogonType.InteractiveToken;
            }
            td.Principal.LogonType = logonType;

            // Actions
            foreach (var act in req.Actions.Where(a => !string.IsNullOrWhiteSpace(a.Executable)))
            {
                td.Actions.Add(new ExecAction(
                    act.Executable.Trim(),
                    string.IsNullOrWhiteSpace(act.Arguments) ? null : act.Arguments.Trim(),
                    string.IsNullOrWhiteSpace(act.WorkingDirectory) ? null : act.WorkingDirectory.Trim()));
            }

            // Triggers
            foreach (var tm in req.Triggers)
            {
                td.Triggers.Add(BuildTrigger(tm));
            }

            // Conditions
            td.Settings.DisallowStartIfOnBatteries = req.Conditions.DisallowStartIfOnBatteries;
            td.Settings.StopIfGoingOnBatteries = req.Conditions.StopIfGoingOnBatteries;
            td.Settings.WakeToRun = req.Conditions.WakeToRun;
            td.Settings.RunOnlyIfIdle = req.Conditions.RunOnlyIfIdle;
            if (req.Conditions.RunOnlyIfIdle)
            {
                td.Settings.IdleSettings.IdleDuration = TimeSpan.FromMinutes(Math.Max(1, req.Conditions.IdleDurationMinutes));
                td.Settings.IdleSettings.WaitTimeout = TimeSpan.FromMinutes(Math.Max(1, req.Conditions.IdleWaitTimeoutMinutes));
                td.Settings.IdleSettings.StopOnIdleEnd = req.Conditions.StopOnIdleEnd;
            }
            td.Settings.RunOnlyIfNetworkAvailable = req.Conditions.RunOnlyIfNetworkAvailable;

            // Settings & Failure Recovery
            td.Settings.Enabled = req.Enabled;
            td.Settings.AllowDemandStart = req.Settings.AllowDemandStart;
            td.Settings.StartWhenAvailable = req.Settings.StartWhenAvailable;
            td.Settings.AllowHardTerminate = req.Settings.AllowHardTerminate;
            td.Settings.Hidden = req.Settings.Hidden;
            td.Settings.ExecutionTimeLimit = req.Settings.ExecutionTimeLimitHours <= 0
                ? TimeSpan.Zero
                : TimeSpan.FromHours(req.Settings.ExecutionTimeLimitHours);

            if (req.Settings.RestartOnFailure && req.Settings.RestartCount > 0)
            {
                td.Settings.RestartInterval = TimeSpan.FromMinutes(Math.Max(1, req.Settings.RestartIntervalMinutes));
                td.Settings.RestartCount = Math.Clamp(req.Settings.RestartCount, 1, 999);
            }
            else
            {
                td.Settings.RestartCount = 0;
            }

            if (Enum.TryParse<TaskInstancesPolicy>(req.Settings.MultipleInstancesPolicy, out var mip))
                td.Settings.MultipleInstances = mip;

            if (Enum.IsDefined(typeof(System.Diagnostics.ProcessPriorityClass), req.Settings.Priority))
            {
                // TaskScheduler Priority is System.Diagnostics.ProcessPriorityClass? No, it's ProcessPriorityClass in TaskScheduler 2.x!
            }
            td.Settings.Priority = MapPriority(req.Settings.Priority);

            // Register task via official API
            targetFolder.RegisterTaskDefinition(
                req.Name.Trim(),
                td,
                TaskCreation.CreateOrUpdate,
                isServiceAcct ? userId : (logonType == TaskLogonType.Password ? userId : null),
                password,
                logonType);

            // If edited and renamed/moved, remove original task after successful registration
            var newFullPath = targetFolderPath == "\\" ? $"\\{req.Name.Trim()}" : $"{targetFolderPath}\\{req.Name.Trim()}";
            if (isEdit && !string.IsNullOrWhiteSpace(originalTaskPath) &&
                !originalTaskPath.Equals(newFullPath, StringComparison.OrdinalIgnoreCase))
            {
                var origTask = ts.GetTask(originalTaskPath);
                origTask?.Folder.DeleteTask(origTask.Name, false);
            }

            _logging.RecordActivity(
                isEdit ? "Modificar" : "Criar",
                req.Name.Trim(),
                newFullPath,
                "Sucesso",
                isEdit ? "Tarefa atualizada com sucesso." : "Nova tarefa criada com sucesso.",
                isElevated: _security.IsAdministrator);
        });
    }

    private static System.Diagnostics.ProcessPriorityClass MapPriority(int priority) => priority switch
    {
        <= 1 => System.Diagnostics.ProcessPriorityClass.RealTime,
        2 or 3 => System.Diagnostics.ProcessPriorityClass.High,
        4 or 5 => System.Diagnostics.ProcessPriorityClass.AboveNormal,
        6 or 7 => System.Diagnostics.ProcessPriorityClass.Normal,
        8 => System.Diagnostics.ProcessPriorityClass.BelowNormal,
        _ => System.Diagnostics.ProcessPriorityClass.Idle
    };

    private static Trigger BuildTrigger(TaskTriggerModel m)
    {
        Trigger trigger = m.Kind switch
        {
            TaskTriggerKind.Once => new TimeTrigger(m.StartBoundary),
            TaskTriggerKind.CustomInterval => new TimeTrigger(m.StartBoundary),
            TaskTriggerKind.Daily => new DailyTrigger((short)Math.Max(1, (int)m.DaysInterval)) { StartBoundary = m.StartBoundary },
            TaskTriggerKind.Weekly => new WeeklyTrigger(BuildDaysOfWeek(m), (short)Math.Max(1, (int)m.WeeksInterval)) { StartBoundary = m.StartBoundary },
            TaskTriggerKind.Monthly => new MonthlyTrigger
            {
                StartBoundary = m.StartBoundary,
                DaysOfMonth = ParseDaysOfMonth(m.DaysOfMonthCsv),
                RunOnLastDayOfMonth = m.RunOnLastDayOfMonth
            },
            TaskTriggerKind.AtStartup => new BootTrigger
            {
                Delay = m.DelaySeconds > 0 ? TimeSpan.FromSeconds(m.DelaySeconds) : TimeSpan.Zero
            },
            TaskTriggerKind.AtLogon => new LogonTrigger
            {
                UserId = string.IsNullOrWhiteSpace(m.LogonUserId) ? null : m.LogonUserId.Trim(),
                Delay = m.DelaySeconds > 0 ? TimeSpan.FromSeconds(m.DelaySeconds) : TimeSpan.Zero
            },
            TaskTriggerKind.OnEvent => BuildEventTrigger(m),
            _ => new TimeTrigger(m.StartBoundary)
        };

        trigger.Enabled = m.Enabled;

        if (m.HasEndBoundary && m.EndBoundary > m.StartBoundary)
            trigger.EndBoundary = m.EndBoundary;

        if (m.Kind == TaskTriggerKind.CustomInterval || m.RepeatEnabled)
        {
            trigger.Repetition.Interval = TimeSpan.FromMinutes(Math.Max(1, m.RepeatIntervalMinutes));
            trigger.Repetition.Duration = m.RepeatIndefinitely
                ? TimeSpan.Zero
                : TimeSpan.FromHours(Math.Max(1, m.RepeatDurationHours));
            trigger.Repetition.StopAtDurationEnd = m.StopAtDurationEnd;
        }

        return trigger;
    }

    private static EventTrigger BuildEventTrigger(TaskTriggerModel m)
    {
        var et = new EventTrigger();
        if (!string.IsNullOrWhiteSpace(m.CustomEventSubscription))
        {
            et.Subscription = m.CustomEventSubscription;
        }
        else
        {
            var log = string.IsNullOrWhiteSpace(m.EventLogName) ? "System" : m.EventLogName.Trim();
            et.SetBasic(log, string.IsNullOrWhiteSpace(m.EventSource) ? null : m.EventSource.Trim(), m.EventId);
        }
        return et;
    }

    private static DaysOfTheWeek BuildDaysOfWeek(TaskTriggerModel m)
    {
        DaysOfTheWeek d = 0;
        if (m.Sunday) d |= DaysOfTheWeek.Sunday;
        if (m.Monday) d |= DaysOfTheWeek.Monday;
        if (m.Tuesday) d |= DaysOfTheWeek.Tuesday;
        if (m.Wednesday) d |= DaysOfTheWeek.Wednesday;
        if (m.Thursday) d |= DaysOfTheWeek.Thursday;
        if (m.Friday) d |= DaysOfTheWeek.Friday;
        if (m.Saturday) d |= DaysOfTheWeek.Saturday;
        return d == 0 ? DaysOfTheWeek.Monday : d;
    }

    private static int[] ParseDaysOfMonth(string csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return new[] { 1 };
        var parsed = csv.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s.Trim(), out var v) ? v : -1)
            .Where(v => v >= 1 && v <= 31)
            .Distinct()
            .OrderBy(v => v)
            .ToArray();
        return parsed.Length > 0 ? parsed : new[] { 1 };
    }

    public Task<string> RunTaskAsync(string taskPath)
    {
        return Task.Run(() =>
        {
            using var ts = new TaskService();
            var task = ts.GetTask(taskPath) ?? throw new FileNotFoundException($"Tarefa não encontrada: {taskPath}");
            var running = task.Run();
            Thread.Sleep(250);
            var state = task.State;
            var msg = $"Execução iniciada (Instância: {running?.InstanceGuid.ToString() ?? "N/D"}, Estado: {state}).";
            _logging.RecordActivity("Executar", task.Name, task.Path, "Sucesso", msg, isElevated: _security.IsAdministrator);
            return msg;
        });
    }

    public Task StopTaskAsync(string taskPath)
    {
        return Task.Run(() =>
        {
            using var ts = new TaskService();
            var task = ts.GetTask(taskPath) ?? throw new FileNotFoundException($"Tarefa não encontrada: {taskPath}");
            task.Stop();
            _logging.RecordActivity("Parar", task.Name, task.Path, "Sucesso", "Tarefa interrompida com sucesso.", isElevated: _security.IsAdministrator);
        });
    }

    public Task SetTaskEnabledAsync(string taskPath, bool enabled)
    {
        return Task.Run(() =>
        {
            using var ts = new TaskService();
            var task = ts.GetTask(taskPath) ?? throw new FileNotFoundException($"Tarefa não encontrada: {taskPath}");
            task.Enabled = enabled;
            _logging.RecordActivity(
                enabled ? "Ativar" : "Desativar",
                task.Name,
                task.Path,
                "Sucesso",
                enabled ? "Tarefa ativada com sucesso." : "Tarefa desativada com sucesso.",
                isElevated: _security.IsAdministrator);
        });
    }

    public Task DeleteTaskAsync(string taskPath, string? backupDirectory = null)
    {
        return Task.Run(() =>
        {
            using var ts = new TaskService();
            var task = ts.GetTask(taskPath) ?? throw new FileNotFoundException($"Tarefa não encontrada: {taskPath}");
            var taskName = task.Name;

            if (!string.IsNullOrWhiteSpace(backupDirectory))
            {
                Directory.CreateDirectory(backupDirectory);
                var safeName = SanitizeFileName($"{taskName}_{DateTime.Now:yyyyMMdd_HHmmss}.xml");
                var backupFile = Path.Combine(backupDirectory, safeName);
                File.WriteAllText(backupFile, task.Xml, Encoding.Unicode);
                _logging.RecordActivity("Backup", taskName, taskPath, "Sucesso", $"Backup pré-eliminação guardado em {backupFile}", isElevated: _security.IsAdministrator);
            }

            // Official API deletion only (never direct TaskCache registry deletion!)
            task.Folder.DeleteTask(taskName, false);
            _logging.RecordActivity("Eliminar", taskName, taskPath, "Sucesso", "Tarefa eliminada através da API oficial do Agendador.", isElevated: _security.IsAdministrator);
        });
    }

    public Task ExportTaskXmlAsync(string taskPath, string outputFile)
    {
        return Task.Run(() =>
        {
            using var ts = new TaskService();
            var task = ts.GetTask(taskPath) ?? throw new FileNotFoundException($"Tarefa não encontrada: {taskPath}");
            File.WriteAllText(outputFile, task.Xml, Encoding.Unicode);
            _logging.RecordActivity("Backup", task.Name, task.Path, "Sucesso", $"XML exportado para {outputFile}", isElevated: _security.IsAdministrator);
        });
    }

    public Task<int> BatchExportTasksAsync(IEnumerable<ScheduledTaskItem> tasks, string destinationPath, bool asZip)
    {
        return Task.Run(() =>
        {
            var list = tasks.ToList();
            if (list.Count == 0) return 0;

            int exported = 0;
            using var ts = new TaskService();

            if (asZip)
            {
                var dir = Path.GetDirectoryName(destinationPath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                if (File.Exists(destinationPath)) File.Delete(destinationPath);

                using var zip = ZipFile.Open(destinationPath, ZipArchiveMode.Create);
                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var item in list)
                {
                    try
                    {
                        var task = ts.GetTask(item.Path);
                        if (task == null) continue;

                        var relFolder = item.FolderPath.Trim('\\');
                        var entryName = string.IsNullOrEmpty(relFolder)
                            ? $"{SanitizeFileName(item.Name)}.xml"
                            : $"{relFolder.Replace('\\', '/')}/{SanitizeFileName(item.Name)}.xml";

                        if (!usedNames.Add(entryName))
                            entryName = $"{Path.GetFileNameWithoutExtension(entryName)}_{exported}.xml";

                        var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                        using var writer = new StreamWriter(entry.Open(), Encoding.Unicode);
                        writer.Write(task.Xml);
                        exported++;
                    }
                    catch (Exception ex)
                    {
                        _logging.LogWarn("Backup", $"Falha ao exportar {item.Path}", ex.Message);
                    }
                }
            }
            else
            {
                Directory.CreateDirectory(destinationPath);
                foreach (var item in list)
                {
                    try
                    {
                        var task = ts.GetTask(item.Path);
                        if (task == null) continue;
                        var filePath = Path.Combine(destinationPath, $"{SanitizeFileName(item.Name)}.xml");
                        if (File.Exists(filePath))
                            filePath = Path.Combine(destinationPath, $"{SanitizeFileName(item.Name)}_{exported}.xml");
                        File.WriteAllText(filePath, task.Xml, Encoding.Unicode);
                        exported++;
                    }
                    catch (Exception ex)
                    {
                        _logging.LogWarn("Backup", $"Falha ao exportar {item.Path}", ex.Message);
                    }
                }
            }

            _logging.RecordActivity("Backup", $"{exported} tarefa(s)", destinationPath, "Sucesso",
                $"Exportação em lote concluída ({exported}/{list.Count} tarefas).", isElevated: _security.IsAdministrator);
            return exported;
        });
    }

    public XmlValidationResult ValidateTaskXml(string xmlContent, string? fileName = null)
    {
        var result = new XmlValidationResult
        {
            SuggestedName = string.IsNullOrWhiteSpace(fileName) ? "TarefaImportada" : Path.GetFileNameWithoutExtension(fileName)
        };

        if (string.IsNullOrWhiteSpace(xmlContent))
        {
            result.ErrorMessage = "O conteúdo XML está vazio.";
            return result;
        }

        try
        {
            var doc = XDocument.Parse(xmlContent);
            var root = doc.Root;
            if (root == null || !root.Name.LocalName.Equals("Task", StringComparison.OrdinalIgnoreCase))
            {
                result.ErrorMessage = "Elemento raiz inválido. Esperado elemento <Task>.";
                return result;
            }

            var ns = root.Name.NamespaceName;
            if (!string.IsNullOrEmpty(ns) && !ns.Contains("mit/task", StringComparison.OrdinalIgnoreCase))
            {
                result.ErrorMessage = $"Namespace XML inesperado: {ns}. Esperado esquema do Agendador de Tarefas do Windows.";
                return result;
            }

            var actionsEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Actions");
            var triggersEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Triggers");
            var regEl = root.Elements().FirstOrDefault(e => e.Name.LocalName == "RegistrationInfo");

            result.ActionCount = actionsEl?.Elements().Count() ?? 0;
            result.TriggerCount = triggersEl?.Elements().Count() ?? 0;
            result.Author = regEl?.Elements().FirstOrDefault(e => e.Name.LocalName == "Author")?.Value ?? "Desconhecido";
            result.Description = regEl?.Elements().FirstOrDefault(e => e.Name.LocalName == "Description")?.Value ?? string.Empty;

            if (result.ActionCount == 0)
            {
                result.ErrorMessage = "O XML da tarefa não contém nenhuma ação definida em <Actions>.";
                return result;
            }

            // Additional validation using TaskService parser
            using var ts = new TaskService();
            var td = ts.NewTask();
            td.XmlText = xmlContent;

            result.IsValid = true;
            return result;
        }
        catch (Exception ex)
        {
            result.IsValid = false;
            result.ErrorMessage = $"XML inválido para o Agendador de Tarefas: {ex.Message}";
            return result;
        }
    }

    public Task ImportTaskXmlAsync(string folderPath, string taskName, string xmlContent, bool overwrite)
    {
        return Task.Run(() =>
        {
            var validation = ValidateTaskXml(xmlContent, taskName);
            if (!validation.IsValid)
                throw new InvalidDataException(validation.ErrorMessage);

            using var ts = new TaskService();
            var normalizedFolder = NormalizeFolderPath(folderPath);
            var folder = EnsureFolder(ts, normalizedFolder);

            var fullPath = normalizedFolder == "\\" ? $"\\{taskName.Trim()}" : $"{normalizedFolder}\\{taskName.Trim()}";
            if (!overwrite && ts.GetTask(fullPath) != null)
                throw new InvalidOperationException($"Já existe uma tarefa com o nome '{taskName}' na pasta '{normalizedFolder}'.");

            var td = ts.NewTask();
            td.XmlText = xmlContent;

            folder.RegisterTaskDefinition(
                taskName.Trim(),
                td,
                overwrite ? TaskCreation.CreateOrUpdate : TaskCreation.Create,
                null,
                null,
                td.Principal.LogonType);

            _logging.RecordActivity("Restauro", taskName.Trim(), fullPath, "Sucesso",
                "Tarefa restaurada/importada a partir de ficheiro XML validado.", isElevated: _security.IsAdministrator);
        });
    }

    private static TaskFolder EnsureFolder(TaskService ts, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || folderPath == "\\")
            return ts.RootFolder;

        var existing = ts.GetFolder(folderPath);
        if (existing != null) return existing;

        var segments = folderPath.Trim('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var current = ts.RootFolder;
        foreach (var seg in segments)
        {
            var sub = current.SubFolders.FirstOrDefault(f => f.Name.Equals(seg, StringComparison.OrdinalIgnoreCase));
            current = sub ?? current.CreateFolder(seg);
        }
        return current;
    }

    private static string NormalizeFolderPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Trim() == "\\")
            return "\\";
        var cleaned = "\\" + path.Trim().Trim('\\');
        return cleaned;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }
}
