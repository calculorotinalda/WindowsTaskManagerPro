using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WindowsTaskManagerPro.Models;

public class RegistryValueItem
{
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string DataDisplay { get; set; } = string.Empty;
}

public partial class RegistryTreeNode : ObservableObject
{
    public string Name { get; set; } = string.Empty;
    public string RelativePath { get; set; } = string.Empty;
    public string FullRegistryPath { get; set; } = string.Empty;
    public string Section { get; set; } = "Tree"; // "Tree" or "Tasks"
    public string? TaskGuid { get; set; }
    public bool HasDiagnosticIssue { get; set; }
    public string DiagnosticBadge { get; set; } = string.Empty;

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSelected;

    public List<RegistryValueItem> Values { get; set; } = new();
    public ObservableCollection<RegistryTreeNode> Children { get; set; } = new();

    public string DisplayTitle => string.IsNullOrEmpty(TaskGuid)
        ? Name
        : $"{Name}  [{TaskGuid}]";
}

public partial class RegistryTaskLinkItem : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public string TaskPath { get; set; } = string.Empty;
    public string TaskGuid { get; set; } = string.Empty;
    public bool TreeKeyExists { get; set; }
    public bool TasksKeyExists { get; set; }
    public bool SchedulerExists { get; set; }
    public bool IsSystemCritical { get; set; }
    public string SchedulerState { get; set; } = "—";
    public string Status { get; set; } = "OK"; // OK, OrphanTree, OrphanTasks, MissingInScheduler, MissingInRegistry, Inconsistent
    public string StatusDisplay { get; set; } = "Consistente";
    public string Details { get; set; } = string.Empty;
}

public class RegistryDiagnosticsResult
{
    public DateTime ScannedAt { get; set; } = DateTime.Now;
    public int TotalTreeEntries { get; set; }
    public int TotalTasksKeys { get; set; }
    public int ConsistentCount { get; set; }
    public int OrphanTreeCount { get; set; }
    public int OrphanTasksCount { get; set; }
    public int MissingInSchedulerCount { get; set; }
    public int MissingInRegistryCount { get; set; }
    public int InconsistentCount { get; set; }
    public int TotalIssues => OrphanTreeCount + OrphanTasksCount + MissingInSchedulerCount + MissingInRegistryCount + InconsistentCount;
    public List<string> AccessWarnings { get; set; } = new();
    public ObservableCollection<RegistryTreeNode> TreeRoots { get; set; } = new();
    public ObservableCollection<RegistryTreeNode> TasksRoots { get; set; } = new();
    public List<RegistryTaskLinkItem> Links { get; set; } = new();
}
