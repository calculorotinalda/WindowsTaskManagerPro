using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using WindowsTaskManagerPro.Services;

namespace WindowsTaskManagerPro.Views.Dialogs;

public partial class ImportTaskDialog : Window
{
    private readonly TaskSchedulerService _taskService;
    private bool _xmlIsValid;

    public string SelectedFolder => string.IsNullOrWhiteSpace(FolderCombo.Text) ? "\\" : FolderCombo.Text.Trim();
    public string SelectedTaskName => TaskNameBox.Text.Trim();
    public string XmlContent { get; private set; } = string.Empty;
    public bool OverwriteExisting => OverwriteCheck.IsChecked == true;

    public ImportTaskDialog(TaskSchedulerService taskService, List<string> folders)
    {
        InitializeComponent();
        _taskService = taskService;
        foreach (var f in folders) FolderCombo.Items.Add(f);
        FolderCombo.Text = "\\";
    }

    private void BrowseXml_Click(object sender, RoutedEventArgs e)
    {
        var ofd = new OpenFileDialog
        {
            Title = "Selecionar Ficheiro XML de Tarefa",
            Filter = "Ficheiros XML (*.xml)|*.xml|Todos os ficheiros (*.*)|*.*"
        };
        if (ofd.ShowDialog() != true) return;

        FilePathBox.Text = ofd.FileName;
        try
        {
            XmlContent = File.ReadAllText(ofd.FileName);
            var res = _taskService.ValidateTaskXml(XmlContent, Path.GetFileName(ofd.FileName));
            _xmlIsValid = res.IsValid;

            if (res.IsValid)
            {
                ValidationBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(16, 185, 129));
                ValidationTitle.Text = "XML Validado com Sucesso";
                ValidationTitle.Foreground = new SolidColorBrush(Color.FromRgb(52, 211, 153));
                ValidationDetails.Text = $"Autor: {res.Author}  •  Ações: {res.ActionCount}  •  Acionadores: {res.TriggerCount}" +
                                         (string.IsNullOrWhiteSpace(res.Description) ? "" : $"\nDescrição: {res.Description}");

                if (string.IsNullOrWhiteSpace(TaskNameBox.Text))
                    TaskNameBox.Text = res.SuggestedName;
            }
            else
            {
                ValidationBanner.BorderBrush = new SolidColorBrush(Color.FromRgb(244, 63, 94));
                ValidationTitle.Text = "Falha na Validação XML";
                ValidationTitle.Foreground = new SolidColorBrush(Color.FromRgb(251, 113, 133));
                ValidationDetails.Text = res.ErrorMessage;
            }
        }
        catch (Exception ex)
        {
            _xmlIsValid = false;
            ValidationTitle.Text = "Erro ao ler ficheiro";
            ValidationTitle.Foreground = new SolidColorBrush(Color.FromRgb(251, 113, 133));
            ValidationDetails.Text = ex.Message;
        }

        UpdateImportState();
    }

    private void TargetChanged(object sender, RoutedEventArgs e) => UpdateImportState();

    private void UpdateImportState()
    {
        if (!_xmlIsValid || string.IsNullOrWhiteSpace(TaskNameBox.Text))
        {
            ConflictPanel.Visibility = Visibility.Collapsed;
            ImportBtn.IsEnabled = false;
            return;
        }

        bool exists = false;
        try
        {
            exists = _taskService.TaskExists(SelectedFolder, SelectedTaskName);
        }
        catch
        {
        }

        ConflictPanel.Visibility = exists ? Visibility.Visible : Visibility.Collapsed;
        ImportBtn.IsEnabled = !exists || OverwriteCheck.IsChecked == true;
    }

    private void Import_Click(object sender, RoutedEventArgs e)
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
