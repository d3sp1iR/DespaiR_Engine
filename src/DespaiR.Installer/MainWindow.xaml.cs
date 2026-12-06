using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace DespaiR.Installer;

public partial class MainWindow : Window
{
    private bool busy;
    private CancellationTokenSource? cancellation;
    private string packagePath = Program.LocalPackagePath;
    private string? installedDirectory;
    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Engine Setup", "settings.json");

    public MainWindow()
    {
        InitializeComponent();
        LocationText.Text = LoadInstallDirectory() ?? Program.DefaultDirectory;
        var art = new Uri("pack://application:,,,/assets/eclipse.jpg");
        if (Application.GetResourceStream(art) is not null) Artwork.Source = new System.Windows.Media.Imaging.BitmapImage(art);
        Closing += (_, e) => { if (busy) { e.Cancel = true; ConfirmCancel(); } };
        SetStep(1);
        PreviewPackage();
    }

    private void BrowseClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Выберите папку установки", InitialDirectory = LocationText.Text };
        if (dialog.ShowDialog(this) == true) { LocationText.Text = dialog.FolderName; PreviewPackage(); }
    }

    private void PackageClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Выберите автономный пакет DespaiR", Filter = "Автономный пакет|*.zip", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) { packagePath = dialog.FileName; PreviewPackage(); }
    }

    private ComponentSelection Selection => new(Sample: SampleCheck.IsChecked == true, Symbols: SymbolsCheck.IsChecked == true);
    private void ParametersChanged(object sender, RoutedEventArgs e) => PreviewPackage();

    private void PreviewPackage()
    {
        if (busy || UpdateButton is null) return;
        PackageText.Text = File.Exists(packagePath) ? Path.GetFileName(packagePath) : "Положите ZIP рядом с Setup или выберите его вручную.";
        VersionText.Text = "Windows x64";
        SpaceText.Text = "";
        UpdateButton.Content = "Установить  →";
        UpdateButton.IsEnabled = false;
        StatusText.Text = "";
        try
        {
            if (!File.Exists(packagePath)) return;
            var (version, size) = Program.InspectPackage(packagePath, Selection);
            VersionText.Text = $"DespaiR Engine {version}  ·  Windows x64";
            var directory = Program.ResolveInstallDirectory(Path.GetFullPath(LocationText.Text), "--update", _ => {});
            var root = Path.GetPathRoot(directory)!;
            SpaceText.Text = $"Компоненты: {size / 1048576d:N1} МБ    ·    Свободно: {new DriveInfo(root).AvailableFreeSpace / 1073741824d:N1} ГБ";
            if (File.Exists(Path.Combine(directory, "Engines", version, "win-x64", "DespaiR.Editor.exe")))
                UpdateButton.Content = "Восстановить  →";
            if (!string.Equals(directory, LocationText.Text, StringComparison.OrdinalIgnoreCase)) StatusText.Text = "Папка назначения: " + directory;
            UpdateButton.IsEnabled = true;
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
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

    private async void UpdateClick(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        try { installedDirectory = Program.ResolveInstallDirectory(Path.GetFullPath(LocationText.Text), "--update", _ => {}); }
        catch (Exception ex) { StatusText.Text = ex.Message; return; }
        busy = true;
        var selection = Selection;
        bool shortcut = ShortcutCheck.IsChecked == true;
        SetStep(2);
        Heading.Text = "Установка движка";
        StatusText.Text = "Подготовка…";
        Parameters.Visibility = UpdateButton.Visibility = Visibility.Collapsed;
        Progress.Visibility = LogPanel.Visibility = Visibility.Visible;
        LogText.Clear();
        cancellation = new CancellationTokenSource();
        try
        {
            IProgress<string> progress = new Progress<string>(message =>
            {
                StatusText.Text = message;
                LogText.AppendText(message + Environment.NewLine);
                LogText.ScrollToEnd();
            });
            await Program.RunAsync("--update", installedDirectory, selection, shortcut, progress.Report, cancellation.Token, packagePath);
            SetStep(3);
            Heading.Text = "Установка завершена";
            LaunchButton.Visibility = Visibility.Visible;
            CancelButton.Content = "Закрыть";
            try { SaveInstallDirectory(installedDirectory); }
            catch (Exception ex) { LogText.AppendText("Не удалось запомнить папку: " + ex.Message); }
        }
        catch (Exception ex)
        {
            SetStep(1);
            Heading.Text = ex is OperationCanceledException ? "Установка отменена" : "Установка прервана";
            StatusText.Text = ex is OperationCanceledException ? "Можно изменить параметры и повторить установку." : ex.Message + "\nПапка: " + installedDirectory;
            LogText.AppendText(StatusText.Text + Environment.NewLine);
            Parameters.Visibility = UpdateButton.Visibility = Visibility.Visible;
            UpdateButton.Content = "Повторить  →";
        }
        finally
        {
            busy = false;
            cancellation.Dispose();
            cancellation = null;
            Progress.Visibility = Visibility.Collapsed;
        }
    }

    private async void LaunchClick(object sender, RoutedEventArgs e)
    {
        try { await Program.RunAsync("--launch", installedDirectory!); Close(); }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void CancelClick(object sender, RoutedEventArgs e)
    {
        if (busy) ConfirmCancel();
        else Close();
    }

    private void ConfirmCancel()
    {
        if (cancellation?.IsCancellationRequested == false &&
            MessageBox.Show(this, "Отменить установку?", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            cancellation.Cancel();
    }

    private void SetStep(int step)
    {
        var steps = new[] { ParametersStep, InstallStep, CompleteStep };
        for (int i = 0; i < steps.Length; i++)
            steps[i].Foreground = i + 1 == step ? System.Windows.Media.Brushes.Salmon : System.Windows.Media.Brushes.LightGray;
    }

    private sealed record InstallerSettings(string InstallDirectory);
}
