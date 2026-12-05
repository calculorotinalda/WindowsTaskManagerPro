using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using WindowsTaskManagerPro.Models;

namespace WindowsTaskManagerPro.Services;

public class SettingsService
{
    private readonly string _settingsFile;
    private readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };

    public AppSettings Current { get; private set; } = new();

    public event Action<string>? ThemeChanged;

    public SettingsService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowsTaskManagerPro");
        Directory.CreateDirectory(dir);
        _settingsFile = Path.Combine(dir, "settings.json");
        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsFile))
            {
                var json = File.ReadAllText(_settingsFile, Encoding.UTF8);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null)
                {
                    Current = loaded;
                }
            }
        }
        catch
        {
            Current = new AppSettings();
        }
    }

    public void Save()
    {
        var json = JsonSerializer.Serialize(Current, _jsonOptions);
        File.WriteAllText(_settingsFile, json, Encoding.UTF8);
    }

    public void BackupSettings(string destinationPath)
    {
        var json = JsonSerializer.Serialize(Current, _jsonOptions);
        File.WriteAllText(destinationPath, json, Encoding.UTF8);
    }

    public void RestoreSettings(string sourcePath)
    {
        var json = File.ReadAllText(sourcePath, Encoding.UTF8);
        var restored = JsonSerializer.Deserialize<AppSettings>(json)
            ?? throw new InvalidDataException("O ficheiro de definições está vazio ou inválido.");

        if (restored.Theme != "Dark" && restored.Theme != "Light")
            restored.Theme = "Dark";
        if (restored.AutoRefreshSeconds < 5 || restored.AutoRefreshSeconds > 3600)
            restored.AutoRefreshSeconds = 30;

        Current = restored;
        Save();
        ApplyTheme(Current.Theme);
    }

    public void ApplyTheme(string themeName)
    {
        var normalized = string.Equals(themeName, "Light", StringComparison.OrdinalIgnoreCase) ? "Light" : "Dark";
        Current.Theme = normalized;

        var app = Application.Current;
        if (app == null) return;

        var targetUri = new Uri($"Styles/{normalized}Theme.xaml", UriKind.Relative);
        var merged = app.Resources.MergedDictionaries;

        var existingTheme = merged.FirstOrDefault(d =>
            d.Source != null &&
            (d.Source.OriginalString.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
             d.Source.OriginalString.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase)));

        var newDict = new ResourceDictionary { Source = targetUri };
        if (existingTheme != null)
        {
            var idx = merged.IndexOf(existingTheme);
            merged[idx] = newDict;
        }
        else
        {
            merged.Insert(0, newDict);
        }

        ThemeChanged?.Invoke(normalized);
    }
}
