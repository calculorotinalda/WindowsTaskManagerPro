using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using WindowsTaskManagerPro.Helpers;
using WindowsTaskManagerPro.Models;
using WindowsTaskManagerPro.ViewModels;
using WindowsTaskManagerPro.Views.Dialogs;

namespace WindowsTaskManagerPro.Views;

public partial class MainWindow : Window
{
    public MainViewModel ViewModel { get; }
    private bool _dashboardWebReady;
    private bool _schedulesWebReady;
    private string? _pendingDashboardJson;
    private string? _pendingSchedulesJson;

    public MainWindow()
    {
        InitializeComponent();
        ViewModel = new MainViewModel();
        DataContext = ViewModel;

        WireViewModelEvents();
        Loaded += MainWindow_Loaded;
    }

    private void WireViewModelEvents()
    {
        ViewModel.DashboardJsonReady += json =>
        {
            _pendingDashboardJson = json;
            PushJsonToWebView(DashboardWebView, _dashboardWebReady, "updateDashboard", json);
        };

        ViewModel.SchedulesJsonReady += json =>
        {
            _pendingSchedulesJson = json;
            PushJsonToWebView(SchedulesWebView, _schedulesWebReady, "updateSchedules", json);
        };

        ViewModel.ConfirmDialogRequested += (title, message, confirmText, isCritical, showBackup) =>
        {
            var dlg = new ConfirmDialog(title, message, confirmText, isCritical, showBackup) { Owner = this };
            bool ok = dlg.ShowDialog() == true;
            return (ok, dlg.BackupSelected);
        };

        ViewModel.TaskEditorDialogRequested += editorVm =>
        {
            var dlg = new TaskEditorDialog(editorVm) { Owner = this };
            return dlg.ShowDialog() == true;
        };

        ViewModel.ImportXmlDialogRequested += folders =>
        {
            var dlg = new ImportTaskDialog(ViewModel.TaskService, folders) { Owner = this };
            bool ok = dlg.ShowDialog() == true;
            return (ok, dlg.SelectedFolder, dlg.SelectedTaskName, dlg.XmlContent, dlg.OverwriteExisting);
        };
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        // Initialize WebView2 surfaces concurrently with data load
        var dashTask = InitializeDashboardWebViewAsync();
        var schedTask = InitializeSchedulesWebViewAsync();
        var dataTask = ViewModel.InitializeAsync();

        await Task.WhenAll(dashTask, schedTask, dataTask);
    }

    private async Task InitializeDashboardWebViewAsync()
    {
        bool ok = await WebViewHelper.InitializeAsync(DashboardWebView, "dashboard.html");
        if (!ok)
        {
            DashboardWebView.Visibility = Visibility.Collapsed;
            DashboardFallbackPanel.Visibility = Visibility.Visible;
            ViewModel.Logging.LogWarn("WebView2", "Runtime WebView2 indisponível; ativado painel WPF nativo de recurso.");
            return;
        }

        DashboardWebView.CoreWebView2.WebMessageReceived += WebView_WebMessageReceived;
        DashboardWebView.NavigationCompleted += (_, _) =>
        {
            _dashboardWebReady = true;
            if (_pendingDashboardJson != null)
                PushJsonToWebView(DashboardWebView, true, "updateDashboard", _pendingDashboardJson);
        };
    }

    private async Task InitializeSchedulesWebViewAsync()
    {
        bool ok = await WebViewHelper.InitializeAsync(SchedulesWebView, "schedules.html");
        if (!ok)
        {
            SchedulesWebView.Visibility = Visibility.Collapsed;
            return;
        }

        SchedulesWebView.CoreWebView2.WebMessageReceived += WebView_WebMessageReceived;
        SchedulesWebView.NavigationCompleted += (_, _) =>
        {
            _schedulesWebReady = true;
            if (_pendingSchedulesJson != null)
                PushJsonToWebView(SchedulesWebView, true, "updateSchedules", _pendingSchedulesJson);
        };
    }

    private void WebView_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            var payload = root.TryGetProperty("payload", out var p) ? p.GetString() ?? "" : "";
            ViewModel.HandleWebMessage(type, payload);
        }
        catch
        {
        }
    }

    private void PushJsonToWebView(Microsoft.Web.WebView2.Wpf.WebView2 wv, bool isReady, string jsFunc, string json)
    {
        if (!isReady || wv.CoreWebView2 == null) return;
        Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                await wv.CoreWebView2.ExecuteScriptAsync($"if (window.{jsFunc}) window.{jsFunc}({json});");
            }
            catch
            {
            }
        });
    }

    private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is TaskFolderNode node)
            ViewModel.SelectedFolder = node;
    }

    private void RegistryTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (e.NewValue is RegistryTreeNode node)
            ViewModel.SelectedRegistryNode = node;
    }

    private void TasksGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel.SelectedTask != null)
            _ = ViewModel.EditTaskAsync(ViewModel.SelectedTask);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            RootGrid.Margin = new Thickness(7);
            MaxIconText.Text = "❐";
        }
        else
        {
            RootGrid.Margin = new Thickness(0);
            MaxIconText.Text = "☐";
        }
    }
}
