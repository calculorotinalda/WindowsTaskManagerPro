using System.Windows;
using System.Windows.Media;

namespace WindowsTaskManagerPro.Views.Dialogs;

public partial class ConfirmDialog : Window
{
    public bool BackupSelected => BackupCheckBox.IsChecked == true;

    public ConfirmDialog(string title, string message, string confirmLabel, bool isCriticalWarning, bool showBackupOption)
    {
        InitializeComponent();
        TitleBlock.Text = title;
        MessageBlock.Text = message;
        ConfirmBtn.Content = string.IsNullOrWhiteSpace(confirmLabel) ? "Confirmar" : confirmLabel;

        if (isCriticalWarning)
        {
            IconBadge.Background = new SolidColorBrush(Color.FromArgb(46, 244, 63, 94));
            IconText.Text = "!";
            IconText.Foreground = new SolidColorBrush(Color.FromRgb(251, 113, 133));
            ConfirmBtn.Style = (Style)FindResource("DangerButtonStyle");
        }

        if (showBackupOption)
        {
            BackupBoxPanel.Visibility = Visibility.Visible;
            BackupCheckBox.IsChecked = true;
        }
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
