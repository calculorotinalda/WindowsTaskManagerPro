using System.Windows;
using System.Windows.Input;
using WindowsTaskManagerPro.ViewModels;

namespace WindowsTaskManagerPro.Views.Dialogs;

public partial class TaskEditorDialog : Window
{
    public TaskEditorViewModel ViewModel { get; }

    public TaskEditorDialog(TaskEditorViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = viewModel;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var req = ViewModel.BuildValidatedRequest();
        if (req == null) return;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
