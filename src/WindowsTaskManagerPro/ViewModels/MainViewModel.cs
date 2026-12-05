using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using WindowsTaskManagerPro.Models;
using WindowsTaskManagerPro.Services;

namespace WindowsTaskManagerPro.ViewModels;

public partial class MainViewModel : ObservableObject
{
    public SecurityService Security { get; }
    public LoggingService Logging { get; }
    public SettingsService SettingsService { get; }
    public TaskSchedulerService TaskService { get; }
    public RegistryExplorerService RegistryService { get; }

    private readonly DispatcherTimer _autoRefreshTimer;
    private List<ScheduledTaskItem> _allTasksCache = new();
    private RegistryDiagnosticsResult? _lastRegistryDiagnostics;

    // Events for View layer (WebView2 updates & custom modal dialogs)
    public event Action<string>? DashboardJsonReady;
    public event Action<string>? SchedulesJsonReady;
    public event Func<string, string, string, bool, bool, (bool Confirmed, bool BackupChecked)>? ConfirmDialogRequested;
    public event Func<TaskEditorViewModel, bool>? TaskEditorDialogRequested;
    public event Func<List<string>, (bool Confirmed, string Folder, string TaskName, string XmlContent, bool Overwrite)>? ImportXmlDialogRequested;

    // Navigation
    [ObservableProperty] private string _activeSection = "Dashboard";
    [ObservableProperty] private string _globalSearchQuery = string.Empty;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyMessage = string.Empty;
    [ObservableProperty] private bool _isNotificationsOpen;

    // Header & Privilege status
    public bool IsAdministrator => Security.IsAdministrator;
    public string AdminStatusText => IsAdministrator ? "Administrador" : "Modo Padrão (Elevar UAC)";
    public string CurrentUserDisplay => Security.CurrentUserName;

    // Sidebar badges & KPI counters
    [ObservableProperty] private int _totalTasksCount;
    [ObservableProperty] private int _activeTasksCount;
    [ObservableProperty] private int _runningTasksCount;
    [ObservableProperty] private int _disabledTasksCount;
    [ObservableProperty] private int _errorTasksCount;
    [ObservableProperty] private string _schedulerStatusText = "A verificar...";
    [ObservableProperty] private bool _schedulerServiceRunning = true;
    [ObservableProperty] private string _lastUpdatedText = "--:--:--";

    // Task Explorer State
    public ObservableCollection<TaskFolderNode> FolderTree { get; } = new();
    public ObservableCollection<ScheduledTaskItem> FilteredTasks { get; } = new();
    public ObservableCollection<ScheduledTaskItem> RunningTasks { get; } = new();
    public ObservableCollection<ScheduledTaskItem> DisabledTasks { get; } = new();
    [ObservableProperty] private TaskFolderNode? _selectedFolder;
    [ObservableProperty] private ScheduledTaskItem? _selectedTask;
    [ObservableProperty] private string _taskStateFilter = "Todos";
    [ObservableProperty] private string _taskScopeFilter = "Todas";
    [ObservableProperty] private string _taskTriggerFilter = "Todos";
    [ObservableProperty] private bool _onlyErrorsFilter;
    [ObservableProperty] private bool _includeSubfolders = true;

    public IReadOnlyList<string> StateFilterOptions { get; } = new[] { "Todos", "Pronta", "Em execução", "Desativada", "Com erros" };
    public IReadOnlyList<string> ScopeFilterOptions { get; } = new[] { "Todas", "Utilizador", "Sistema" };
    public IReadOnlyList<string> TriggerFilterOptions { get; } = new[] { "Todos", "Diária", "Semanal", "Mensal", "Execução única", "Ao iniciar o Windows", "No início de sessão", "Mediante evento", "Intervalo personalizado", "Manual" };

    // Schedules Overview
    public ObservableCollection<ScheduleOverviewItem> ScheduleItems { get; } = new();
    [ObservableProperty] private string _scheduleTypeFilter = "Todos";
    [ObservableProperty] private int _selectedHourFilter = -1;

    // Registry Explorer
    public ObservableCollection<RegistryTreeNode> RegistryTreeNodes { get; } = new();
    public ObservableCollection<RegistryTreeNode> RegistryTasksNodes { get; } = new();
    public ObservableCollection<RegistryTaskLinkItem> FilteredRegistryLinks { get; } = new();
    [ObservableProperty] private RegistryTreeNode? _selectedRegistryNode;
    [ObservableProperty] private RegistryTaskLinkItem? _selectedRegistryLink;
    [ObservableProperty] private string _registrySearchQuery = string.Empty;
    [ObservableProperty] private string _registryStatusFilter = "Todos";
    [ObservableProperty] private int _regTotalTree;
    [ObservableProperty] private int _regTotalTasks;
    [ObservableProperty] private int _regConsistent;
    [ObservableProperty] private int _regIssues;
    [ObservableProperty] private string _regScanStatus = "Clique em 'Analisar Registo' para inspecionar TaskCache\\Tree e TaskCache\\Tasks.";
    [ObservableProperty] private bool _isScanningRegistry;

    public IReadOnlyList<string> RegistryStatusFilters { get; } = new[]
    {
        "Todos", "Apenas Problemas", "Consistente", "Órfã em Tree", "Órfã em Tasks", "Inconsistente", "Ausente/Restrita no Agendador"
    };

    // History & Logs
    public ObservableCollection<ActivityHistoryEntry> FilteredHistory { get; } = new();
    public ObservableCollection<AppLogEntry> FilteredLogs { get; } = new();
    [ObservableProperty] private string _historySearchQuery = string.Empty;
    [ObservableProperty] private string _historyOperationFilter = "Todas";
    [ObservableProperty] private string _historyResultFilter = "Todos";
    [ObservableProperty] private string _logSearchQuery = string.Empty;
    [ObservableProperty] private string _logLevelFilter = "Todos";

    public IReadOnlyList<string> HistoryOperationFilters { get; } = new[]
    {
        "Todas", "Criar", "Modificar", "Eliminar", "Executar", "Parar", "Ativar", "Desativar", "Registo", "Backup", "Restauro", "Permissões"
    };
    public IReadOnlyList<string> HistoryResultFilters { get; } = new[] { "Todos", "Sucesso", "Erro", "Aviso", "Bloqueado" };
    public IReadOnlyList<string> LogLevelFilters { get; } = new[] { "Todos", "INFO", "WARN", "ERROR", "SECURITY" };

    // Settings
    [ObservableProperty] private bool _isDarkTheme = true;
    [ObservableProperty] private int _autoRefreshSeconds = 30;
    [ObservableProperty] private bool _confirmBeforeDelete = true;
    [ObservableProperty] private bool _confirmBeforeStop = true;
    [ObservableProperty] private bool _protectCriticalSystemTasks = true;
    [ObservableProperty] private bool _backupXmlBeforeDelete = true;
    [ObservableProperty] private bool _showHiddenTasks = true;
    [ObservableProperty] private string _defaultBackupDirectory = string.Empty;

    // Toasts & Notifications
    public ObservableCollection<ToastNotification> ActiveToasts { get; } = new();
    public ObservableCollection<ToastNotification> NotificationFeed { get; } = new();
    [ObservableProperty] private int _unreadNotificationCount;

    public MainViewModel()
    {
        Security = new SecurityService();
        Logging = new LoggingService();
        SettingsService = new SettingsService();
        TaskService = new TaskSchedulerService(Security, Logging);
        RegistryService = new RegistryExplorerService(Logging, Security);

        LoadSettingsIntoProperties();

        Logging.LogAdded += entry => Application.Current?.Dispatcher.BeginInvoke(() => ApplyLogFilter());
        Logging.HistoryAdded += entry => Application.Current?.Dispatcher.BeginInvoke(() => ApplyHistoryFilter());

        _autoRefreshTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Max(5, AutoRefreshSeconds))
        };
        _autoRefreshTimer.Tick += async (_, _) =>
        {
            if (!IsBusy && (ActiveSection == "Dashboard" || ActiveSection == "Running"))
                await RefreshAllTasksAsync(silent: true);
        };

        Logging.LogInfo("Aplicação", $"Windows Task Manager Pro iniciado (Admin={IsAdministrator}, Utilizador={CurrentUserDisplay}).");
    }

    public async Task InitializeAsync()
    {
        SettingsService.ApplyTheme(SettingsService.Current.Theme);
        ApplyHistoryFilter();
        ApplyLogFilter();
        await RefreshAllTasksAsync(silent: false);
        _autoRefreshTimer.Start();
    }

    private void LoadSettingsIntoProperties()
    {
        var s = SettingsService.Current;
        IsDarkTheme = !string.Equals(s.Theme, "Light", StringComparison.OrdinalIgnoreCase);
        AutoRefreshSeconds = s.AutoRefreshSeconds;
        ConfirmBeforeDelete = s.ConfirmBeforeDelete;
        ConfirmBeforeStop = s.ConfirmBeforeStop;
        ProtectCriticalSystemTasks = s.ProtectCriticalSystemTasks;
        BackupXmlBeforeDelete = s.BackupXmlBeforeDelete;
        ShowHiddenTasks = s.ShowHiddenTasks;
        DefaultBackupDirectory = s.DefaultBackupDirectory;
    }

    partial void OnGlobalSearchQueryChanged(string value)
    {
        ApplyTaskFilters();
        ApplySchedulesFilter();
        if (ActiveSection == "History") { HistorySearchQuery = value; }
        else if (ActiveSection == "Logs") { LogSearchQuery = value; }
        else if (ActiveSection == "Registry") { RegistrySearchQuery = value; }
    }

    partial void OnSelectedFolderChanged(TaskFolderNode? value) => ApplyTaskFilters();
    partial void OnTaskStateFilterChanged(string value) => ApplyTaskFilters();
    partial void OnTaskScopeFilterChanged(string value) => ApplyTaskFilters();
    partial void OnTaskTriggerFilterChanged(string value) => ApplyTaskFilters();
    partial void OnOnlyErrorsFilterChanged(bool value) => ApplyTaskFilters();
    partial void OnIncludeSubfoldersChanged(bool value) => ApplyTaskFilters();
    partial void OnScheduleTypeFilterChanged(string value) => ApplySchedulesFilter();
    partial void OnSelectedHourFilterChanged(int value) => ApplySchedulesFilter();
    partial void OnRegistrySearchQueryChanged(string value) => ApplyRegistryFilter();
    partial void OnRegistryStatusFilterChanged(string value) => ApplyRegistryFilter();
    partial void OnHistorySearchQueryChanged(string value) => ApplyHistoryFilter();
    partial void OnHistoryOperationFilterChanged(string value) => ApplyHistoryFilter();
    partial void OnHistoryResultFilterChanged(string value) => ApplyHistoryFilter();
    partial void OnLogSearchQueryChanged(string value) => ApplyLogFilter();
    partial void OnLogLevelFilterChanged(string value) => ApplyLogFilter();

    [RelayCommand]
    public void Navigate(string section)
    {
        if (string.IsNullOrWhiteSpace(section)) return;
        ActiveSection = section;
        IsNotificationsOpen = false;

        if (section == "Dashboard")
            PushDashboardToWebView();
        else if (section == "Schedules")
            PushSchedulesToWebView();
        else if (section == "Registry" && _lastRegistryDiagnostics == null && !IsScanningRegistry)
            _ = ScanRegistryAsync();
    }

    public void HandleWebMessage(string type, string payload)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            switch (type)
            {
                case "ready":
                    PushDashboardToWebView();
                    PushSchedulesToWebView();
                    break;
                case "navigate":
                    Navigate(payload);
                    break;
                case "createTask":
                    _ = CreateTaskAsync();
                    break;
                case "refresh":
                    _ = RefreshAllTasksAsync(false);
                    break;
                case "filterErrors":
                    TaskStateFilter = "Com erros";
                    SelectedFolder = FolderTree.FirstOrDefault();
                    Navigate("AllTasks");
                    break;
                case "selectTask":
                    var found = _allTasksCache.FirstOrDefault(t => t.Path.Equals(payload, StringComparison.OrdinalIgnoreCase));
                    if (found != null)
                    {
                        SelectedFolder = FolderTree.FirstOrDefault();
                        TaskStateFilter = "Todos";
                        TaskScopeFilter = "Todas";
                        TaskTriggerFilter = "Todos";
                        GlobalSearchQuery = string.Empty;
                        SelectedTask = found;
                        Navigate("AllTasks");
                    }
                    break;
                case "filterHour":
                    if (int.TryParse(payload, out var hr))
                        SelectedHourFilter = SelectedHourFilter == hr ? -1 : hr;
                    break;
            }
        });
    }

    [RelayCommand]
    public async Task RefreshAllTasksAsync(bool silent = false)
    {
        if (IsBusy) return;
        try
        {
            if (!silent)
            {
                IsBusy = true;
                BusyMessage = "A carregar tarefas do Agendador do Windows...";
            }

            var (svcRunning, svcText) = TaskService.GetSchedulerServiceStatus();
            SchedulerServiceRunning = svcRunning;
            SchedulerStatusText = svcText;

            var selectedPathBefore = SelectedTask?.Path;
            var (tasks, rootFolder, warnings) = await TaskService.LoadAllAsync(ShowHiddenTasks);

            _allTasksCache = tasks;

            FolderTree.Clear();
            FolderTree.Add(rootFolder);
            if (SelectedFolder == null)
                SelectedFolder = rootFolder;

            TotalTasksCount = tasks.Count;
            ActiveTasksCount = tasks.Count(t => t.Enabled);
            DisabledTasksCount = tasks.Count(t => !t.Enabled);
            RunningTasksCount = tasks.Count(t => t.IsRunning);
            ErrorTasksCount = tasks.Count(t => t.HasError);
            LastUpdatedText = DateTime.Now.ToString("HH:mm:ss");

            ApplyTaskFilters();
            ApplySchedulesFilter();

            if (!string.IsNullOrEmpty(selectedPathBefore))
                SelectedTask = _allTasksCache.FirstOrDefault(t => t.Path.Equals(selectedPathBefore, StringComparison.OrdinalIgnoreCase));

            PushDashboardToWebView();
            PushSchedulesToWebView();

            if (warnings.Count > 0 && !silent)
            {
                Logging.LogWarn("Permissões", $"{warnings.Count} aviso(s) de leitura ao enumerar tarefas.", string.Join(" ; ", warnings.Take(5)));
            }
        }
        catch (Exception ex)
        {
            Logging.LogError("Agendador", "Erro ao carregar tarefas agendadas.", ex.Message);
            ShowToast("Erro ao Carregar Tarefas", ex.Message, "Error");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    private void ApplyTaskFilters()
    {
        IEnumerable<ScheduledTaskItem> query = _allTasksCache;

        // Running & Disabled collections
        RunningTasks.Clear();
        foreach (var r in _allTasksCache.Where(t => t.IsRunning).OrderBy(t => t.Name))
            RunningTasks.Add(r);

        DisabledTasks.Clear();
        foreach (var d in _allTasksCache.Where(t => !t.Enabled).OrderBy(t => t.Name))
            DisabledTasks.Add(d);

        // Folder filter
        if (SelectedFolder != null && SelectedFolder.Path != "\\")
        {
            var fp = SelectedFolder.Path;
            query = IncludeSubfolders
                ? query.Where(t => t.FolderPath.Equals(fp, StringComparison.OrdinalIgnoreCase) ||
                                   t.FolderPath.StartsWith(fp + "\\", StringComparison.OrdinalIgnoreCase))
                : query.Where(t => t.FolderPath.Equals(fp, StringComparison.OrdinalIgnoreCase));
        }

        // State filter
        query = TaskStateFilter switch
        {
            "Pronta" => query.Where(t => t.StateRaw == "Ready"),
            "Em execução" => query.Where(t => t.IsRunning),
            "Desativada" => query.Where(t => !t.Enabled),
            "Com erros" => query.Where(t => t.HasError),
            _ => query
        };

        // Scope filter
        query = TaskScopeFilter switch
        {
            "Utilizador" => query.Where(t => !t.IsSystemCritical),
            "Sistema" => query.Where(t => t.IsSystemCritical),
            _ => query
        };

        // Trigger filter
        if (TaskTriggerFilter != "Todos")
            query = query.Where(t => t.PrimaryScheduleType.Equals(TaskTriggerFilter, StringComparison.OrdinalIgnoreCase));

        if (OnlyErrorsFilter)
            query = query.Where(t => t.HasError);

        // Instant Search
        if (!string.IsNullOrWhiteSpace(GlobalSearchQuery))
        {
            var q = GlobalSearchQuery.Trim();
            query = query.Where(t =>
                t.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Path.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Executable.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Arguments.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.UserId.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.Description.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                t.TriggerSummary.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        FilteredTasks.Clear();
        foreach (var item in query.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
            FilteredTasks.Add(item);
    }

    private void ApplySchedulesFilter()
    {
        var items = new List<ScheduleOverviewItem>();
        foreach (var t in _allTasksCache)
        {
            if (t.Triggers.Count == 0) continue;
            foreach (var tr in t.Triggers)
            {
                items.Add(new ScheduleOverviewItem
                {
                    TaskName = t.Name,
                    TaskPath = t.Path,
                    TaskEnabled = t.Enabled,
                    TriggerType = tr.KindDisplay,
                    TriggerSummary = tr.Summary,
                    NextRunTime = t.NextRunTime,
                    NextRunDisplay = t.NextRunDisplay,
                    UserId = t.UserId,
                    IsSystemCritical = t.IsSystemCritical,
                    HourOfDay = t.NextRunTime.HasValue ? t.NextRunTime.Value.Hour : -1
                });
            }
        }

        IEnumerable<ScheduleOverviewItem> q = items;
        if (ScheduleTypeFilter != "Todos")
            q = q.Where(x => x.TriggerType.Equals(ScheduleTypeFilter, StringComparison.OrdinalIgnoreCase));
        if (SelectedHourFilter >= 0)
            q = q.Where(x => x.HourOfDay == SelectedHourFilter);
        if (!string.IsNullOrWhiteSpace(GlobalSearchQuery))
        {
            var term = GlobalSearchQuery.Trim();
            q = q.Where(x => x.TaskName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                             x.TriggerSummary.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        ScheduleItems.Clear();
        foreach (var s in q.OrderBy(x => x.NextRunTime ?? DateTime.MaxValue))
            ScheduleItems.Add(s);
    }

    [RelayCommand]
    private void ClearHourFilter() => SelectedHourFilter = -1;

    [RelayCommand]
    private void ResetTaskFilters()
    {
        GlobalSearchQuery = string.Empty;
        TaskStateFilter = "Todos";
        TaskScopeFilter = "Todas";
        TaskTriggerFilter = "Todos";
        OnlyErrorsFilter = false;
        if (FolderTree.Count > 0) SelectedFolder = FolderTree[0];
    }

    // ==================== TASK OPERATIONS ====================

    [RelayCommand]
    public async Task CreateTaskAsync()
    {
        var folders = TaskService.GetAllFolderPaths();
        var defaultFolder = SelectedFolder?.Path ?? "\\";
        var vm = new TaskEditorViewModel(folders, null, defaultFolder);

        if (TaskEditorDialogRequested?.Invoke(vm) == true)
        {
            var req = vm.BuildValidatedRequest();
            if (req == null) return;
            await ExecuteProtectedOperationAsync("Criar", req.Name, req.FolderPath, async () =>
            {
                await TaskService.CreateOrUpdateTaskAsync(req, isEdit: false);
                ShowToast("Tarefa Criada", $"A tarefa '{req.Name}' foi registada no Agendador.", "Success");
                await RefreshAllTasksAsync(false);
            });
        }
    }

    [RelayCommand]
    public async Task EditTaskAsync(ScheduledTaskItem? param)
    {
        var target = param ?? SelectedTask;
        if (target == null)
        {
            ShowToast("Nenhuma Tarefa Selecionada", "Selecione uma tarefa para editar.", "Info");
            return;
        }

        if (target.IsSystemCritical && ProtectCriticalSystemTasks)
        {
            var (confirmed, _) = ConfirmDialogRequested?.Invoke(
                "Tarefa Crítica do Windows",
                $"A tarefa '{target.Name}' é protegida pelo sistema ({target.ProtectionReason}).\n\nModificar tarefas críticas pode afetar a estabilidade do Windows. Deseja prosseguir com a edição?",
                "Abrir Editor Mesmo Assim",
                true,
                false) ?? (false, false);

            if (!confirmed)
            {
                Logging.RecordActivity("Modificar", target.Name, target.Path, "Bloqueado", "Edição de tarefa crítica cancelada pela proteção do sistema.", isElevated: IsAdministrator);
                return;
            }
        }

        var folders = TaskService.GetAllFolderPaths();
        var vm = new TaskEditorViewModel(folders, target);
        if (TaskEditorDialogRequested?.Invoke(vm) == true)
        {
            var req = vm.BuildValidatedRequest();
            if (req == null) return;
            await ExecuteProtectedOperationAsync("Modificar", req.Name, target.Path, async () =>
            {
                await TaskService.CreateOrUpdateTaskAsync(req, isEdit: true, originalTaskPath: target.Path);
                ShowToast("Tarefa Atualizada", $"As alterações em '{req.Name}' foram guardadas.", "Success");
                await RefreshAllTasksAsync(false);
            });
        }
    }

    [RelayCommand]
    public async Task EditTaskByPathAsync(string? taskPath)
    {
        if (string.IsNullOrWhiteSpace(taskPath)) return;
        var item = _allTasksCache.FirstOrDefault(t => t.Path.Equals(taskPath, StringComparison.OrdinalIgnoreCase));
        if (item != null) await EditTaskAsync(item);
    }

    [RelayCommand]
    public async Task RunTaskAsync(ScheduledTaskItem? param)
    {
        var target = param ?? SelectedTask;
        if (target == null) return;

        await ExecuteProtectedOperationAsync("Executar", target.Name, target.Path, async () =>
        {
            var msg = await TaskService.RunTaskAsync(target.Path);
            ShowToast("Tarefa Executada", $"{target.Name}: {msg}", "Success");
            await RefreshAllTasksAsync(true);
        });
    }

    [RelayCommand]
    public async Task StopTaskAsync(ScheduledTaskItem? param)
    {
        var target = param ?? SelectedTask;
        if (target == null) return;

        if (ConfirmBeforeStop || target.IsSystemCritical)
        {
            var extra = target.IsSystemCritical ? $"\n\nATENÇÃO: {target.ProtectionReason}" : string.Empty;
            var (confirmed, _) = ConfirmDialogRequested?.Invoke(
                "Interromper Tarefa em Execução",
                $"Deseja interromper imediatamente a tarefa '{target.Name}' ({target.Path})?{extra}",
                "Interromper Tarefa",
                target.IsSystemCritical,
                false) ?? (true, false);

            if (!confirmed) return;
        }

        await ExecuteProtectedOperationAsync("Parar", target.Name, target.Path, async () =>
        {
            await TaskService.StopTaskAsync(target.Path);
            ShowToast("Tarefa Interrompida", $"A tarefa '{target.Name}' foi parada.", "Info");
            await RefreshAllTasksAsync(true);
        });
    }

    [RelayCommand]
    public async Task ToggleEnableTaskAsync(ScheduledTaskItem? param)
    {
        var targets = GetBatchOrSingleTargets(param);
        if (targets.Count == 0) return;

        // If single task, toggle; if batch, enable if any disabled else disable
        bool targetState = targets.Count == 1 ? !targets[0].Enabled : targets.Any(t => !t.Enabled);
        await SetTasksEnabledBatchAsync(targets, targetState);
    }

    [RelayCommand]
    public async Task EnableSelectedTasksAsync(ScheduledTaskItem? param)
    {
        var targets = GetBatchOrSingleTargets(param);
        if (targets.Count > 0) await SetTasksEnabledBatchAsync(targets, true);
    }

    [RelayCommand]
    public async Task DisableSelectedTasksAsync(ScheduledTaskItem? param)
    {
        var targets = GetBatchOrSingleTargets(param);
        if (targets.Count > 0) await SetTasksEnabledBatchAsync(targets, false);
    }

    private async Task SetTasksEnabledBatchAsync(List<ScheduledTaskItem> targets, bool enable)
    {
        var critical = targets.Where(t => t.IsSystemCritical).ToList();
        if (!enable && critical.Count > 0 && ProtectCriticalSystemTasks)
        {
            var (confirmed, _) = ConfirmDialogRequested?.Invoke(
                "Proteção de Tarefas Críticas",
                $"A seleção inclui {critical.Count} tarefa(s) crítica(s) do Windows (ex: {critical[0].Name}).\n\nDesativar tarefas essenciais pode comprometer atualizações ou segurança do sistema. Confirma a desativação?",
                "Desativar Mesmo Assim",
                true,
                false) ?? (false, false);

            if (!confirmed)
            {
                Logging.RecordActivity("Desativar", $"{critical.Count} crítica(s)", critical[0].Path, "Bloqueado", "Desativação bloqueada pela proteção de tarefas críticas.", isElevated: IsAdministrator);
                return;
            }
        }

        int ok = 0, fail = 0;
        foreach (var t in targets)
        {
            try
            {
                await TaskService.SetTaskEnabledAsync(t.Path, enable);
                ok++;
            }
            catch (Exception ex)
            {
                fail++;
                Logging.RecordActivity(enable ? "Ativar" : "Desativar", t.Name, t.Path, "Erro", "Falha na operação.", ex.Message, IsAdministrator);
            }
        }

        ShowToast(
            enable ? "Ativação Concluída" : "Desativação Concluída",
            $"{ok} tarefa(s) {(enable ? "ativada(s)" : "desativada(s)")}" + (fail > 0 ? $" ({fail} erro(s) — verifique privilégios)." : "."),
            fail > 0 ? "Warning" : "Success");

        await RefreshAllTasksAsync(false);
    }

    [RelayCommand]
    public async Task DeleteTasksAsync(ScheduledTaskItem? param)
    {
        var targets = GetBatchOrSingleTargets(param);
        if (targets.Count == 0) return;

        var critical = targets.Where(t => t.IsSystemCritical).ToList();
        if (critical.Count > 0 && ProtectCriticalSystemTasks)
        {
            if (targets.Count > 1)
            {
                ShowToast("Eliminação em Lote Bloqueada",
                    $"A seleção contém {critical.Count} tarefa(s) crítica(s) do Windows. Remova-as da seleção ou elimine-as individualmente após validação.",
                    "Warning");
                Logging.RecordActivity("Eliminar", $"{critical.Count} tarefa(s) crítica(s)", critical[0].Path, "Bloqueado",
                    "Eliminação em lote impedida pela proteção contra operações acidentais em tarefas críticas.", isElevated: IsAdministrator);
                return;
            }

            var (critConfirmed, backupCrit) = ConfirmDialogRequested?.Invoke(
                "ALERTA — Tarefa Crítica do Windows",
                $"Está prestes a ELIMINAR uma tarefa essencial do sistema:\n• {critical[0].Name}\n• {critical[0].Path}\n\nMotivo de proteção: {critical[0].ProtectionReason}\n\nEsta ação é irreversível sem cópia XML. Deseja realmente eliminar?",
                "Eliminar Definitivamente",
                true,
                BackupXmlBeforeDelete) ?? (false, true);

            if (!critConfirmed)
            {
                Logging.RecordActivity("Eliminar", critical[0].Name, critical[0].Path, "Bloqueado", "Eliminação de tarefa crítica cancelada.", isElevated: IsAdministrator);
                return;
            }

            await PerformDeleteBatchAsync(targets, backupCrit);
            return;
        }

        bool doBackup = BackupXmlBeforeDelete;
        if (ConfirmBeforeDelete)
        {
            var msg = targets.Count == 1
                ? $"Deseja eliminar a tarefa '{targets[0].Name}' ({targets[0].Path}) através da API oficial do Agendador?"
                : $"Deseja eliminar {targets.Count} tarefa(s) selecionada(s) através da API oficial do Agendador?";

            var (confirmed, backupChecked) = ConfirmDialogRequested?.Invoke(
                "Confirmar Eliminação",
                msg,
                "Eliminar",
                false,
                BackupXmlBeforeDelete) ?? (false, true);

            if (!confirmed) return;
            doBackup = backupChecked;
        }

        await PerformDeleteBatchAsync(targets, doBackup);
    }

    private async Task PerformDeleteBatchAsync(List<ScheduledTaskItem> targets, bool backupBeforeDelete)
    {
        string? backupDir = backupBeforeDelete ? DefaultBackupDirectory : null;
        int ok = 0, fail = 0;

        foreach (var t in targets)
        {
            try
            {
                await TaskService.DeleteTaskAsync(t.Path, backupDir);
                ok++;
            }
            catch (Exception ex)
            {
                fail++;
                Logging.RecordActivity("Eliminar", t.Name, t.Path, "Erro", "Erro ao eliminar tarefa.", ex.Message, IsAdministrator);
            }
        }

        ShowToast("Eliminação Concluída",
            $"{ok} tarefa(s) eliminada(s)" + (backupBeforeDelete && ok > 0 ? " (backup XML criado)" : "") + (fail > 0 ? $" • {fail} falha(s)." : "."),
            fail > 0 ? "Warning" : "Success");

        await RefreshAllTasksAsync(false);
    }

    // ==================== BACKUP & RESTORE ====================

    [RelayCommand]
    public async Task ExportSelectedTasksAsync(ScheduledTaskItem? param)
    {
        var targets = GetBatchOrSingleTargets(param);
        if (targets.Count == 0)
        {
            ShowToast("Nada para Exportar", "Selecione pelo menos uma tarefa.", "Info");
            return;
        }

        try
        {
            if (targets.Count == 1)
            {
                var sfd = new SaveFileDialog
                {
                    Title = "Exportar Tarefa para XML",
                    FileName = $"{targets[0].Name}.xml",
                    Filter = "Ficheiro XML de Tarefa (*.xml)|*.xml"
                };
                if (sfd.ShowDialog() != true) return;
                await TaskService.ExportTaskXmlAsync(targets[0].Path, sfd.FileName);
                ShowToast("Exportação Concluída", $"Tarefa '{targets[0].Name}' exportada para XML.", "Success");
            }
            else
            {
                var sfd = new SaveFileDialog
                {
                    Title = "Exportar Tarefas em Lote (Arquivo ZIP)",
                    FileName = $"Backup_Tarefas_{DateTime.Now:yyyyMMdd_HHmm}.zip",
                    Filter = "Arquivo ZIP (*.zip)|*.zip"
                };
                if (sfd.ShowDialog() != true) return;
                int count = await TaskService.BatchExportTasksAsync(targets, sfd.FileName, asZip: true);
                ShowToast("Backup em Lote Concluído", $"{count} tarefa(s) exportadas para {Path.GetFileName(sfd.FileName)}.", "Success");
            }
        }
        catch (Exception ex)
        {
            Logging.LogError("Backup", "Erro na exportação XML.", ex.Message);
            ShowToast("Erro na Exportação", ex.Message, "Error");
        }
    }

    [RelayCommand]
    public async Task BackupAllUserTasksAsync()
    {
        var userTasks = _allTasksCache.Where(t => !t.IsSystemCritical).ToList();
        if (userTasks.Count == 0) userTasks = _allTasksCache.ToList();

        var sfd = new SaveFileDialog
        {
            Title = "Backup Completo de Tarefas de Utilizador",
            FileName = $"Backup_Utilizador_{DateTime.Now:yyyyMMdd_HHmm}.zip",
            Filter = "Arquivo ZIP (*.zip)|*.zip"
        };
        if (sfd.ShowDialog() != true) return;

        try
        {
            IsBusy = true;
            BusyMessage = "A criar backup em lote das tarefas...";
            int count = await TaskService.BatchExportTasksAsync(userTasks, sfd.FileName, asZip: true);
            ShowToast("Backup Criado", $"{count} tarefa(s) guardadas em {Path.GetFileName(sfd.FileName)}.", "Success");
        }
        catch (Exception ex)
        {
            ShowToast("Erro no Backup", ex.Message, "Error");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    public async Task ImportTaskXmlAsync()
    {
        var folders = TaskService.GetAllFolderPaths();
        var res = ImportXmlDialogRequested?.Invoke(folders);
        if (res == null || !res.Value.Confirmed) return;

        var (_, folder, taskName, xmlContent, overwrite) = res.Value;
        await ExecuteProtectedOperationAsync("Restauro", taskName, folder, async () =>
        {
            await TaskService.ImportTaskXmlAsync(folder, taskName, xmlContent, overwrite);
            ShowToast("Tarefa Restaurada", $"A tarefa '{taskName}' foi importada em '{folder}'.", "Success");
            await RefreshAllTasksAsync(false);
        });
    }

    // ==================== REGISTRY EXPLORER ====================

    [RelayCommand]
    public async Task ScanRegistryAsync()
    {
        if (IsScanningRegistry) return;
        try
        {
            IsScanningRegistry = true;
            RegScanStatus = "A inspecionar HKLM\\...\\Schedule\\TaskCache\\Tree e Tasks...";

            var diag = await RegistryService.ScanAndDiagnoseAsync(_allTasksCache);
            _lastRegistryDiagnostics = diag;

            RegistryTreeNodes.Clear();
            foreach (var r in diag.TreeRoots) RegistryTreeNodes.Add(r);

            RegistryTasksNodes.Clear();
            foreach (var r in diag.TasksRoots) RegistryTasksNodes.Add(r);

            RegTotalTree = diag.TotalTreeEntries;
            RegTotalTasks = diag.TotalTasksKeys;
            RegConsistent = diag.ConsistentCount;
            RegIssues = diag.TotalIssues;

            RegScanStatus = $"Último diagnóstico: {diag.ScannedAt:HH:mm:ss} • {diag.ConsistentCount} consistentes • {diag.TotalIssues} ocorrência(s) • {diag.AccessWarnings.Count} aviso(s) de permissão.";
            ApplyRegistryFilter();

            ShowToast("Diagnóstico do Registo Concluído",
                $"Analisadas {diag.TotalTreeEntries} entradas Tree e {diag.TotalTasksKeys} chaves Tasks.",
                diag.TotalIssues > 0 ? "Warning" : "Success");
        }
        catch (Exception ex)
        {
            RegScanStatus = $"Erro ao analisar o Registo: {ex.Message}";
            Logging.LogError("Registo", "Falha no diagnóstico do TaskCache.", ex.Message);
            ShowToast("Erro no Registry Explorer", ex.Message, "Error");
        }
        finally
        {
            IsScanningRegistry = false;
        }
    }

    private void ApplyRegistryFilter()
    {
        FilteredRegistryLinks.Clear();
        if (_lastRegistryDiagnostics == null) return;

        IEnumerable<RegistryTaskLinkItem> q = _lastRegistryDiagnostics.Links;

        q = RegistryStatusFilter switch
        {
            "Apenas Problemas" => q.Where(l => l.Status != "OK"),
            "Consistente" => q.Where(l => l.Status == "OK"),
            "Órfã em Tree" => q.Where(l => l.Status == "OrphanTree"),
            "Órfã em Tasks" => q.Where(l => l.Status == "OrphanTasks"),
            "Inconsistente" => q.Where(l => l.Status == "Inconsistent"),
            "Ausente/Restrita no Agendador" => q.Where(l => l.Status == "MissingInScheduler"),
            _ => q
        };

        if (!string.IsNullOrWhiteSpace(RegistrySearchQuery))
        {
            var term = RegistrySearchQuery.Trim();
            q = q.Where(l =>
                l.TaskPath.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                l.TaskGuid.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                l.Details.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        foreach (var item in q)
            FilteredRegistryLinks.Add(item);
    }

    [RelayCommand]
    public void ExportRegistryReport()
    {
        if (_lastRegistryDiagnostics == null)
        {
            ShowToast("Sem Diagnóstico", "Execute primeiro a análise do Registo.", "Info");
            return;
        }

        var sfd = new SaveFileDialog
        {
            Title = "Exportar Relatório de Diagnóstico do Registo",
            FileName = $"TaskCache_Diagnostico_{DateTime.Now:yyyyMMdd_HHmm}.json",
            Filter = "Relatório JSON (*.json)|*.json|Tabela CSV (*.csv)|*.csv|Relatório Texto (*.txt)|*.txt"
        };
        if (sfd.ShowDialog() != true) return;

        try
        {
            RegistryService.ExportDiagnosticsReport(_lastRegistryDiagnostics, sfd.FileName);
            ShowToast("Relatório Exportado", $"Diagnóstico guardado em {Path.GetFileName(sfd.FileName)}.", "Success");
        }
        catch (Exception ex)
        {
            ShowToast("Erro ao Exportar", ex.Message, "Error");
        }
    }

    [RelayCommand]
    public async Task DeleteRegistryTasksAsync(RegistryTaskLinkItem? param)
    {
        var checkedItems = FilteredRegistryLinks.Where(l => l.IsSelected).ToList();
        var targets = checkedItems.Count > 0
            ? checkedItems
            : (param != null ? new List<RegistryTaskLinkItem> { param }
            : (SelectedRegistryLink != null ? new List<RegistryTaskLinkItem> { SelectedRegistryLink } : new List<RegistryTaskLinkItem>()));

        if (targets.Count == 0)
        {
            ShowToast("Nenhuma Entrada Selecionada", "Selecione uma ou mais entradas na tabela do Registo para eliminar.", "Info");
            return;
        }

        if (!IsAdministrator)
        {
            ShowToast("Privilégios de Administrador Necessários",
                "Para apagar chaves do Registo (HKLM\\...\\TaskCache), clique em 'Modo Padrão (Elevar UAC)' na barra superior.", "Warning");
            Logging.RecordActivity("Registo", targets[0].TaskPath, targets[0].TaskGuid, "Bloqueado",
                "Tentativa de eliminação no Registo sem privilégios de Administrador.", isElevated: false);
            return;
        }

        var criticalCount = targets.Count(t => t.IsSystemCritical);
        var title = criticalCount > 0
            ? "ALERTA — Apagar Tarefa(s) do Registo (Sistema)"
            : "Apagar Tarefa(s) do Registo (TaskCache)";

        var desc = targets.Count == 1
            ? $"Deseja eliminar do Registo do Windows a entrada:\n• Caminho: {targets[0].TaskPath}\n• GUID: {targets[0].TaskGuid}\n• Diagnóstico: {targets[0].StatusDisplay}\n\nSerão removidas as chaves em TaskCache\\Tree, TaskCache\\Tasks e o registo associado no Agendador (se existir)."
            : $"Deseja eliminar {targets.Count} entrada(s) selecionada(s) do Registo do Windows (TaskCache\\Tree e TaskCache\\Tasks)?";

        if (criticalCount > 0)
        {
            desc += $"\n\nATENÇÃO: {criticalCount} entrada(s) pertence(m) a tarefas críticas do sistema Windows (\\Microsoft\\Windows\\*). Recomendamos manter a cópia de segurança (.reg / XML) ativada.";
        }

        var (confirmed, backupChecked) = ConfirmDialogRequested?.Invoke(
            title,
            desc,
            targets.Count == 1 ? "Apagar do Registo" : $"Apagar {targets.Count} do Registo",
            true,
            true) ?? (false, true);

        if (!confirmed) return;

        string? backupDir = backupChecked ? DefaultBackupDirectory : null;
        int ok = 0, fail = 0;
        string lastError = string.Empty;

        try
        {
            IsBusy = true;
            BusyMessage = $"A eliminar {targets.Count} entrada(s) do Registo TaskCache...";

            foreach (var item in targets)
            {
                try
                {
                    await RegistryService.DeleteTaskFromRegistryAsync(
                        item.TaskPath,
                        item.TaskGuid,
                        deleteFromSchedulerIfPresent: true,
                        backupDirectory: backupDir);
                    ok++;
                }
                catch (Exception ex)
                {
                    fail++;
                    lastError = ex.Message;
                    Logging.RecordActivity("Registo", item.TaskPath, item.TaskGuid, "Erro",
                        "Falha ao eliminar entrada do Registo.", ex.Message, IsAdministrator);
                }
            }
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }

        ShowToast(
            "Eliminação no Registo Concluída",
            $"{ok} entrada(s) eliminada(s)" +
            (backupChecked && ok > 0 ? " (backup .reg guardado)" : "") +
            (fail > 0 ? $" • {fail} falha(s): {lastError}" : "."),
            fail > 0 ? "Warning" : "Success");

        await RefreshAllTasksAsync(true);
        await ScanRegistryAsync();
    }

    [RelayCommand]
    public async Task DeleteSelectedRegistryNodeAsync()
    {
        if (SelectedRegistryNode == null)
        {
            ShowToast("Nenhuma Chave Selecionada", "Selecione uma chave em TaskCache\\Tree ou TaskCache\\Tasks no navegador.", "Info");
            return;
        }

        if (!IsAdministrator)
        {
            ShowToast("Privilégios de Administrador Necessários",
                "Execute a aplicação como Administrador para eliminar chaves do Registo.", "Warning");
            return;
        }

        var node = SelectedRegistryNode;
        var isCritical = Security.IsCriticalSystemTask(node.RelativePath, "", "");
        var (confirmed, backupChecked) = ConfirmDialogRequested?.Invoke(
            isCritical ? "ALERTA — Eliminar Chave de Sistema do Registo" : "Eliminar Chave do Registo",
            $"Deseja eliminar a chave selecionada e a respetiva associação em TaskCache?\n\nChave: {node.FullRegistryPath}" +
            (string.IsNullOrEmpty(node.TaskGuid) ? "" : $"\nGUID associado: {node.TaskGuid}"),
            "Eliminar Chave",
            true,
            true) ?? (false, true);

        if (!confirmed) return;

        try
        {
            IsBusy = true;
            BusyMessage = $"A eliminar {node.Name} do Registo...";
            var summary = await RegistryService.DeleteRegistryNodeAsync(node, backupChecked ? DefaultBackupDirectory : null);
            ShowToast("Chave Eliminada", summary, "Success");
            SelectedRegistryNode = null;
            await RefreshAllTasksAsync(true);
            await ScanRegistryAsync();
        }
        catch (Exception ex)
        {
            Logging.RecordActivity("Registo", node.Name, node.FullRegistryPath, "Erro", "Falha ao eliminar chave.", ex.Message, IsAdministrator);
            ShowToast("Erro ao Eliminar Chave", ex.Message, "Error");
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    // ==================== HISTORY & LOGS ====================

    private void ApplyHistoryFilter()
    {
        var items = Logging.GetHistory().AsEnumerable();
        if (HistoryOperationFilter != "Todas")
            items = items.Where(h => h.OperationType.Equals(HistoryOperationFilter, StringComparison.OrdinalIgnoreCase));
        if (HistoryResultFilter != "Todos")
            items = items.Where(h => h.Result.Equals(HistoryResultFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(HistorySearchQuery))
        {
            var q = HistorySearchQuery.Trim();
            items = items.Where(h =>
                h.TaskName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                h.TaskPath.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                h.Message.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                h.ErrorMessage.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        FilteredHistory.Clear();
        foreach (var h in items.Take(500))
            FilteredHistory.Add(h);
    }

    private void ApplyLogFilter()
    {
        var items = Logging.GetLogs().AsEnumerable();
        if (LogLevelFilter != "Todos")
            items = items.Where(l => l.Level.Equals(LogLevelFilter, StringComparison.OrdinalIgnoreCase));
        if (!string.IsNullOrWhiteSpace(LogSearchQuery))
        {
            var q = LogSearchQuery.Trim();
            items = items.Where(l =>
                l.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                l.Message.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                l.Details.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        FilteredLogs.Clear();
        foreach (var l in items.Take(600))
            FilteredLogs.Add(l);
    }

    [RelayCommand]
    private void ExportHistory()
    {
        var sfd = new SaveFileDialog
        {
            Title = "Exportar Histórico de Atividades",
            FileName = $"Historico_Tarefas_{DateTime.Now:yyyyMMdd_HHmm}.csv",
            Filter = "CSV (*.csv)|*.csv|JSON (*.json)|*.json"
        };
        if (sfd.ShowDialog() != true) return;
        try
        {
            Logging.ExportHistory(sfd.FileName);
            ShowToast("Histórico Exportado", Path.GetFileName(sfd.FileName), "Success");
        }
        catch (Exception ex) { ShowToast("Erro", ex.Message, "Error"); }
    }

    [RelayCommand]
    private void ExportLogs()
    {
        var sfd = new SaveFileDialog
        {
            Title = "Exportar Logs da Aplicação",
            FileName = $"Logs_WindowsTaskManagerPro_{DateTime.Now:yyyyMMdd_HHmm}.txt",
            Filter = "Ficheiro de Log (*.txt;*.log)|*.txt;*.log"
        };
        if (sfd.ShowDialog() != true) return;
        try
        {
            Logging.ExportLogs(sfd.FileName);
            ShowToast("Logs Exportados", Path.GetFileName(sfd.FileName), "Success");
        }
        catch (Exception ex) { ShowToast("Erro", ex.Message, "Error"); }
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = Logging.LogsDirectory, UseShellExecute = true });
        }
        catch (Exception ex) { ShowToast("Erro", ex.Message, "Error"); }
    }

    [RelayCommand]
    private void ClearLogsView()
    {
        Logging.ClearInMemoryLogs();
        ApplyLogFilter();
        ShowToast("Vista de Logs Limpa", "Os ficheiros em disco foram preservados.", "Info");
    }

    // ==================== SETTINGS & UAC ====================

    [RelayCommand]
    public void ToggleTheme()
    {
        IsDarkTheme = !IsDarkTheme;
        SaveSettings();
    }

    [RelayCommand]
    public void SaveSettings()
    {
        var s = SettingsService.Current;
        s.Theme = IsDarkTheme ? "Dark" : "Light";
        s.AutoRefreshSeconds = Math.Clamp(AutoRefreshSeconds, 5, 3600);
        s.ConfirmBeforeDelete = ConfirmBeforeDelete;
        s.ConfirmBeforeStop = ConfirmBeforeStop;
        s.ProtectCriticalSystemTasks = ProtectCriticalSystemTasks;
        s.BackupXmlBeforeDelete = BackupXmlBeforeDelete;
        s.ShowHiddenTasks = ShowHiddenTasks;
        if (!string.IsNullOrWhiteSpace(DefaultBackupDirectory))
            s.DefaultBackupDirectory = DefaultBackupDirectory.Trim();

        SettingsService.Save();
        SettingsService.ApplyTheme(s.Theme);
        _autoRefreshTimer.Interval = TimeSpan.FromSeconds(s.AutoRefreshSeconds);

        PushDashboardToWebView();
        PushSchedulesToWebView();
        ShowToast("Definições Guardadas", $"Tema: {(IsDarkTheme ? "Dark Mode" : "Light Mode")} • Atualização: {s.AutoRefreshSeconds}s.", "Success");
    }

    [RelayCommand]
    private void BackupSettingsFile()
    {
        var sfd = new SaveFileDialog
        {
            Title = "Backup das Definições",
            FileName = $"WindowsTaskManagerPro_Settings_{DateTime.Now:yyyyMMdd}.json",
            Filter = "JSON (*.json)|*.json"
        };
        if (sfd.ShowDialog() != true) return;
        try
        {
            SettingsService.BackupSettings(sfd.FileName);
            Logging.RecordActivity("Backup", "Definições da Aplicação", sfd.FileName, "Sucesso", "Backup das definições guardado.", isElevated: IsAdministrator);
            ShowToast("Backup Guardado", "Definições exportadas com sucesso.", "Success");
        }
        catch (Exception ex) { ShowToast("Erro", ex.Message, "Error"); }
    }

    [RelayCommand]
    private void RestoreSettingsFile()
    {
        var ofd = new OpenFileDialog
        {
            Title = "Restaurar Definições",
            Filter = "JSON (*.json)|*.json"
        };
        if (ofd.ShowDialog() != true) return;
        try
        {
            SettingsService.RestoreSettings(ofd.FileName);
            LoadSettingsIntoProperties();
            PushDashboardToWebView();
            PushSchedulesToWebView();
            Logging.RecordActivity("Restauro", "Definições da Aplicação", ofd.FileName, "Sucesso", "Definições restauradas com sucesso.", isElevated: IsAdministrator);
            ShowToast("Definições Restauradas", "As preferências foram aplicadas.", "Success");
        }
        catch (Exception ex) { ShowToast("Erro ao Restaurar", ex.Message, "Error"); }
    }

    [RelayCommand]
    public void RequestElevation()
    {
        if (IsAdministrator)
        {
            ShowToast("Privilégios Elevados", "A aplicação já está em execução como Administrador.", "Info");
            return;
        }

        if (Security.TryRestartAsAdministrator(out var error))
        {
            Logging.RecordActivity("Permissões", "Elevação UAC", "", "Sucesso", "Reinício com privilégios de Administrador iniciado.", isElevated: false);
            Application.Current.Shutdown();
        }
        else if (!string.IsNullOrEmpty(error))
        {
            Logging.RecordActivity("Permissões", "Elevação UAC", "", "Aviso", error, isElevated: false);
            ShowToast("Elevação UAC", error, "Warning");
        }
    }

    [RelayCommand]
    private void ToggleNotifications()
    {
        IsNotificationsOpen = !IsNotificationsOpen;
        if (IsNotificationsOpen) UnreadNotificationCount = 0;
    }

    [RelayCommand]
    private void DismissToast(ToastNotification? toast)
    {
        if (toast != null) ActiveToasts.Remove(toast);
    }

    [RelayCommand]
    private void CopyTaskXml()
    {
        if (SelectedTask != null && !string.IsNullOrEmpty(SelectedTask.RawXml))
        {
            Clipboard.SetText(SelectedTask.RawXml);
            ShowToast("XML Copiado", $"Definição XML de '{SelectedTask.Name}' copiada.", "Info");
        }
    }

    // ==================== HELPERS ====================

    private List<ScheduledTaskItem> GetBatchOrSingleTargets(ScheduledTaskItem? param)
    {
        var checkedItems = FilteredTasks.Where(t => t.IsSelected)
            .Concat(DisabledTasks.Where(t => t.IsSelected))
            .Concat(RunningTasks.Where(t => t.IsSelected))
            .DistinctBy(t => t.Path)
            .ToList();

        if (checkedItems.Count > 0) return checkedItems;
        if (param != null) return new List<ScheduledTaskItem> { param };
        if (SelectedTask != null) return new List<ScheduledTaskItem> { SelectedTask };
        return new List<ScheduledTaskItem>();
    }

    private async Task ExecuteProtectedOperationAsync(string operation, string taskName, string taskPath, Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (UnauthorizedAccessException ex)
        {
            Logging.RecordActivity(operation, taskName, taskPath, "Erro",
                "Acesso negado. Execute como Administrador para modificar esta tarefa.", ex.Message, IsAdministrator);
            ShowToast("Permissões Insuficientes",
                "Acesso negado pelo Windows. Clique em 'Modo Padrão (Elevar UAC)' no topo para elevar privilégios.", "Warning");
        }
        catch (Exception ex)
        {
            Logging.RecordActivity(operation, taskName, taskPath, "Erro", "Falha ao executar operação.", ex.Message, IsAdministrator);
            ShowToast($"Erro em {operation}", ex.Message, "Error");
        }
    }

    public void ShowToast(string title, string message, string severity = "Info")
    {
        var toast = new ToastNotification { Title = title, Message = message, Severity = severity };
        Application.Current?.Dispatcher.Invoke(() =>
        {
            ActiveToasts.Insert(0, toast);
            NotificationFeed.Insert(0, toast);
            if (NotificationFeed.Count > 40) NotificationFeed.RemoveAt(NotificationFeed.Count - 1);
            if (!IsNotificationsOpen) UnreadNotificationCount++;

            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.8) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                ActiveToasts.Remove(toast);
            };
            timer.Start();
        });
    }

    public void PushDashboardToWebView()
    {
        var palette = new[] { "#38BDF8", "#818CF8", "#10B981", "#F59E0B", "#F43F5E", "#A78BFA" };

        var folderGroups = _allTasksCache
            .GroupBy(t => string.IsNullOrEmpty(t.FolderPath) ? "\\" : t.FolderPath)
            .OrderByDescending(g => g.Count())
            .Take(6)
            .Select((g, i) => new DashboardChartSlice { Label = g.Key, Count = g.Count(), Color = palette[i % palette.Length] })
            .ToList();

        var trigGroups = _allTasksCache
            .GroupBy(t => t.PrimaryScheduleType)
            .OrderByDescending(g => g.Count())
            .Take(6)
            .Select((g, i) => new DashboardChartSlice { Label = g.Key, Count = g.Count(), Color = palette[(i + 2) % palette.Length] })
            .ToList();

        var recent = _allTasksCache
            .Where(t => t.LastRunTime.HasValue)
            .OrderByDescending(t => t.LastRunTime)
            .Take(8)
            .Select(t => new DashboardTaskSummary
            {
                Name = t.Name,
                Path = t.Path,
                State = t.StateDisplay,
                Time = t.LastRunDisplay,
                ResultHex = t.LastResultHex,
                ResultDesc = t.LastResultDescription,
                HasError = t.HasError,
                IsRunning = t.IsRunning,
                IsSystem = t.IsSystemCritical,
                ScheduleType = t.PrimaryScheduleType
            }).ToList();

        var upcoming = _allTasksCache
            .Where(t => t.NextRunTime.HasValue && t.Enabled && t.NextRunTime.Value >= DateTime.Now.AddMinutes(-1))
            .OrderBy(t => t.NextRunTime)
            .Take(8)
            .Select(t => new DashboardTaskSummary
            {
                Name = t.Name,
                Path = t.Path,
                State = t.StateDisplay,
                Time = t.NextRunDisplay,
                ResultHex = t.LastResultHex,
                ResultDesc = t.LastResultDescription,
                HasError = t.HasError,
                IsRunning = t.IsRunning,
                IsSystem = t.IsSystemCritical,
                ScheduleType = t.PrimaryScheduleType
            }).ToList();

        var payload = new DashboardPayload
        {
            Theme = IsDarkTheme ? "Dark" : "Light",
            TotalTasks = TotalTasksCount,
            ActiveTasks = ActiveTasksCount,
            DisabledTasks = DisabledTasksCount,
            RunningTasks = RunningTasksCount,
            ErrorTasks = ErrorTasksCount,
            SystemTasks = _allTasksCache.Count(t => t.IsSystemCritical),
            UserTasks = _allTasksCache.Count(t => !t.IsSystemCritical),
            SchedulerServiceState = SchedulerStatusText,
            SchedulerServiceRunning = SchedulerServiceRunning,
            IsAdministrator = IsAdministrator,
            LastUpdated = LastUpdatedText,
            RecentExecutions = recent,
            UpcomingExecutions = upcoming,
            FolderDistribution = folderGroups,
            TriggerDistribution = trigGroups
        };

        var json = JsonSerializer.Serialize(payload);
        DashboardJsonReady?.Invoke(json);
    }

    public void PushSchedulesToWebView()
    {
        var hourCounts = new int[24];
        foreach (var t in _allTasksCache)
        {
            if (t.Enabled && t.NextRunTime.HasValue)
            {
                int h = t.NextRunTime.Value.Hour;
                if (h >= 0 && h < 24) hourCounts[h]++;
            }
        }

        var payload = new
        {
            Theme = IsDarkTheme ? "Dark" : "Light",
            HourCounts = hourCounts
        };
        SchedulesJsonReady?.Invoke(JsonSerializer.Serialize(payload));
    }
}
