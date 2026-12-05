using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace DespaiR.Installer;

public partial class MainWindow : Window
{
    private bool busy;
    private CancellationTokenSource? cancellation;
    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Engine Setup", "settings.json");

    public MainWindow()
    {
        InitializeComponent();
        LocationText.Text = LoadInstallDirectory() ?? Program.DefaultDirectory;
        Closing += (_, e) => { if (busy) { cancellation?.Cancel(); e.Cancel = true; } };
    }

    private void BrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Выберите папку установки", InitialDirectory = LocationText.Text };
        if (dialog.ShowDialog(this) == true) LocationText.Text = dialog.FolderName;
    }

    private static string? LoadInstallDirectory()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return null;
            var settings = JsonSerializer.Deserialize<InstallerSettings>(File.ReadAllText(SettingsPath));
            string? path = settings?.InstallDirectory;
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)) return null;
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return Path.GetDirectoryName(path) is null ? null : path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static void SaveInstallDirectory(string path)
    {
        string settingsPath = SettingsPath;
        string directory = Path.GetDirectoryName(settingsPath)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, ".settings-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new InstallerSettings(path), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, settingsPath, true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
    }

    private async void CheckClick(object sender, RoutedEventArgs e) => await Run("--check");
    private async void UpdateClick(object sender, RoutedEventArgs e) => await Run("--update");
    private async void LaunchClick(object sender, RoutedEventArgs e) => await Run("--launch");
    private void CancelClick(object sender, RoutedEventArgs e) => cancellation?.Cancel();

    private async Task Run(string mode)
    {
        busy = true;
        BrowseButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = LaunchButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        CancelButton.Visibility = Visibility.Visible;
        StatusText.Foreground = System.Windows.Media.Brushes.White;
        StatusText.Text = "Working…";
        try
        {
            string installDirectory = LocationText.Text;
            IProgress<string> progress = new Progress<string>(message => StatusText.Text = message);
            var selection = new ComponentSelection(HubCheck.IsChecked == true, EditorCheck.IsChecked == true, RuntimeCheck.IsChecked == true);
            cancellation = new CancellationTokenSource();
            int result = await Program.RunAsync(mode, installDirectory, selection, ShortcutCheck.IsChecked == true, progress.Report, cancellation.Token);
            if (mode == "--update" && result == 0)
            {
                try { SaveInstallDirectory(Path.TrimEndingDirectorySeparator(Path.GetFullPath(installDirectory))); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or System.Security.SecurityException)
                {
                    StatusText.Text = "Установка выполнена, но не удалось сохранить путь: " + ex.Message;
                }
            }
            if (mode == "--launch") StatusText.Text = "Hub launched.";
        }
        catch (Exception ex)
        {
            StatusText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 157, 157));
            StatusText.Text = "Error: " + ex.Message;
        }
        finally
        {
            cancellation?.Dispose();
            cancellation = null;
            busy = false;
            Progress.Visibility = Visibility.Collapsed;
            CancelButton.Visibility = Visibility.Collapsed;
            BrowseButton.IsEnabled = CheckButton.IsEnabled = UpdateButton.IsEnabled = LaunchButton.IsEnabled = true;
        }
    }

    private sealed record InstallerSettings(string InstallDirectory);
}
