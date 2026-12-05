using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace WindowsTaskManagerPro.Models;

public partial class TaskFolderNode : ObservableObject
{
    public string Name { get; set; } = "\\";
    public string Path { get; set; } = "\\";
    public int DirectTaskCount { get; set; }
    public int TotalTaskCount { get; set; }
    public bool IsSystemFolder { get; set; }

    [ObservableProperty]
    private bool _isExpanded;

    [ObservableProperty]
    private bool _isSelected;

    public ObservableCollection<TaskFolderNode> Children { get; set; } = new();

    public string DisplayLabel => $"{Name} ({TotalTaskCount})";
}
