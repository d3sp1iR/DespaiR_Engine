using DespaiR.Distribution;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;

namespace DespaiR.Installer;

public partial class MainWindow : Window
{
    private bool busy;
    private CancellationTokenSource? cancellation;
    private string? packagePath;
    private readonly bool onlineOnly;
    private readonly ComponentSelection components;
    private CancellationTokenSource? catalogCancellation;
    private bool checkingCatalog;
    private string? installedDirectory;
    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Engine Setup", "settings.json");

    public MainWindow(string? directory = null, ComponentSelection? components = null, bool onlineOnly = false)
    {
        this.components = components ?? new();
        this.onlineOnly = onlineOnly;
        InitializeComponent();
        LocationText.Text = directory ?? LoadInstallDirectory() ?? Program.DefaultDirectory;
        ComponentText.Text = string.Join(", ", new[] { this.components.Hub ? "Hub" : null, this.components.Editor ? "Editor" : null, this.components.Runtime ? "Runtime" : null }.OfType<string>());
        if (onlineOnly)
        {
            SampleCheck.IsChecked = false;
            ShortcutCheck.IsChecked = false;
        }
        if (!this.components.Editor) SampleCheck.Visibility = Visibility.Collapsed;
        if (!this.components.Hub) ShortcutCheck.Visibility = Visibility.Collapsed;
        if (packagePath is null) Loaded += async (_, _) => await LoadOnline();
        Closed += (_, _) => catalogCancellation?.Cancel();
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
        if (dialog.ShowDialog(this) == true)
        {
            catalogCancellation?.Cancel();
            packagePath = dialog.FileName;
            ReleaseChoices.Visibility = ReleaseNotes.Visibility = Visibility.Collapsed;
            PreviewPackage();
        }
    }

    private async void OnlineClick(object sender, RoutedEventArgs e) => await LoadOnline();

    private async Task LoadOnline()
    {
        if (busy) return;
        catalogCancellation?.Cancel();
        using var request = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        catalogCancellation = request;
        packagePath = null;
        checkingCatalog = true;
        ReleaseChoices.Visibility = ReleaseNotes.Visibility = Visibility.Collapsed;
        ReleaseChoices.ItemsSource = null;
        PreviewPackage();
        try
        {
            using var catalog = new OnlineReleases();
            var releases = await catalog.ListAsync(request.Token);
            if (!ReferenceEquals(catalogCancellation, request) || packagePath is not null) return;
            checkingCatalog = false;
            ReleaseChoices.ItemsSource = releases;
            ReleaseChoices.Visibility = ReleaseNotes.Visibility = Visibility.Visible;
            ReleaseChoices.SelectedIndex = 0;
            PreviewPackage();
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(catalogCancellation, request) && packagePath is null)
            {
                checkingCatalog = false;
                if (!onlineOnly && File.Exists(Program.LocalPackagePath))
                    packagePath = Program.LocalPackagePath;
                PreviewPackage();
                var error = ex is OperationCanceledException ? "Проверка GitHub прервана. Нажмите GitHub для повтора." : ex.Message;
                StatusText.Text = packagePath is null ? error : error + " Доступен ZIP рядом с Setup.";
            }
        }
        finally { if (ReferenceEquals(catalogCancellation, request)) catalogCancellation = null; }
    }

    private void ReleaseChanged(object sender, RoutedEventArgs e) => PreviewPackage();

    private ComponentSelection Selection => components with { Sample = components.Editor && SampleCheck.IsChecked == true, Symbols = SymbolsCheck.IsChecked == true };
    private void ParametersChanged(object sender, RoutedEventArgs e) => PreviewPackage();

    private void PreviewPackage()
    {
        if (busy || UpdateButton is null) return;
        var release = packagePath is null ? ReleaseChoices.SelectedItem as OnlineRelease : null;
        PackageText.Text = packagePath is not null ? Path.GetFileName(packagePath) :
            checkingCatalog ? "Проверка GitHub Releases…" : "GitHub Releases";
        ReleaseNotes.Text = release is null ? "" : $"Формат проекта {release.ProjectFormat}    ·    {release.Notes}";
        VersionText.Text = "Windows x64";
        SpaceText.Text = "";
        UpdateButton.Content = "Установить  →";
        UpdateButton.IsEnabled = false;
        StatusText.Text = "";
        try
        {
            if (packagePath is null && release is null) return;
            var (version, size) = release is not null ? (release.Version, release.Size) : Program.InspectPackage(packagePath!, Selection);
            VersionText.Text = $"DespaiR Engine {version}  ·  Windows x64";
            var directory = Program.ResolveInstallDirectory(Path.GetFullPath(LocationText.Text), "--update", _ => {});
            var root = Path.GetPathRoot(directory)!;
            SpaceText.Text = $"{(release is null ? "Компоненты" : "Загрузка")}: {size / 1048576d:N1} МБ    ·    Свободно: {new DriveInfo(root).AvailableFreeSpace / 1073741824d:N1} ГБ";
            if (release is not null && components.Hub && Version.TryParse(Program.ReadHubVersion(directory), out var hub) && Version.Parse(release.Version) < hub)
            {
                StatusText.Text = $"Hub {hub} уже новее выбранного выпуска. Выберите более новый пакет.";
                return;
            }
            if ((!components.Editor && components.Hub && Program.ReadHubVersion(directory) == version) ||
                (components.Editor && File.Exists(Path.Combine(directory, "Engines", version, "win-x64", "DespaiR.Editor.exe"))))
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
        var release = packagePath is null ? ReleaseChoices.SelectedItem as OnlineRelease : null;
        if (release is null && packagePath is null) return;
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
            await Program.RunAsync("--update", installedDirectory, selection, shortcut, progress.Report, cancellation.Token, packagePath, release: release);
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
            Heading.Text = ex is OperationCanceledException && cancellation.IsCancellationRequested ? "Установка отменена" : "Установка прервана";
            StatusText.Text = ex is OperationCanceledException ? (cancellation.IsCancellationRequested ? "Можно изменить параметры и повторить установку." : "Сетевой запрос не завершился вовремя. Повторите установку.") : ex.Message + "\nПапка: " + installedDirectory;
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
