using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace DespaiR.Hub;

public partial class MainWindow : Window
{
    private readonly ProjectLibrary library = new();

    public MainWindow()
    {
        InitializeComponent();
        library.Load();
        RefreshProjects();
    }

    private void SearchChanged(object sender, TextChangedEventArgs e) => RefreshProjects();

    private void RefreshProjects()
    {
        var query = SearchBox?.Text?.Trim() ?? "";
        ProjectList.ItemsSource = library.Projects
            .Where(p => query.Length == 0 || p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || p.Path.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(p => p.LastOpened ?? DateTime.MinValue).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        StatusText.Text = library.Projects.Count == 0 ? "В библиотеке пока пусто" : $"Проектов: {library.Projects.Count}";
    }

    private void OpenProjectClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Открыть локальный project.json", Filter = "Проект DespaiR (project.json)|project.json|Все файлы|*.*", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return;
        try { library.Add(dialog.FileName); RefreshProjects(); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void CreateProjectClick(object sender, RoutedEventArgs e)
    {
        var folderDialog = new OpenFolderDialog { Title = "Выберите пустую папку проекта" };
        if (folderDialog.ShowDialog(this) != true) return;
        if (!ProjectLibrary.IsEmptyOrMissing(folderDialog.FolderName)) { ShowError("Папка не пуста. Выберите пустую или несуществующую папку."); return; }
        var name = Prompt("Имя проекта", Path.GetFileName(Path.TrimEndingDirectorySeparator(folderDialog.FolderName)));
        if (string.IsNullOrWhiteSpace(name)) return;
        try { library.AddCreated(folderDialog.FolderName, name, "0.1"); RefreshProjects(); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void LaunchClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is not HubProject project) return;
        if (!File.Exists(project.Path)) { ShowError("Файл project.json больше не найден."); return; }
        var editor = FindEditor(project.EngineVersion);
        if (editor is null) { ShowError("DespaiR.Editor.exe не найден рядом с Hub или в папке Engines."); return; }
        try { Process.Start(new ProcessStartInfo(editor, $"--project \"{project.Path}\"") { UseShellExecute = true }); library.MarkOpened(project); RefreshProjects(); }
        catch (Exception ex) { ShowError("Не удалось запустить редактор: " + ex.Message); }
    }

    private void ExplorerClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is HubProject project && Directory.Exists(Path.GetDirectoryName(project.Path)))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{project.Path}\"") { UseShellExecute = true });
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is HubProject project && MessageBox.Show($"Убрать «{project.Name}» из списка? Файлы не будут удалены.", "Убрать проект", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) { library.Remove(project); RefreshProjects(); }
    }

    private static string? FindEditor(string? preferredVersion)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(preferredVersion))
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "Engines", preferredVersion, "win-x64", "DespaiR.Editor.exe"));
        candidates.Add(Path.Combine(AppContext.BaseDirectory, "DespaiR.Editor.exe"));
        string engines = Path.Combine(AppContext.BaseDirectory, "Engines");
        if (Directory.Exists(engines))
        {
            candidates.AddRange(Directory.EnumerateDirectories(engines)
                .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(version => Path.Combine(version, "win-x64", "DespaiR.Editor.exe")));
            candidates.AddRange(Directory.EnumerateDirectories(engines)
                .OrderByDescending(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .Select(version => Path.Combine(version, "DespaiR.Editor.exe")));
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? Prompt(string title, string initial)
    {
        var dialog = new Window { Title = title, Width = 390, Height = 145, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
        var box = new TextBox { Text = initial, Margin = new Thickness(12) }; var ok = new Button { Content = "Создать", IsDefault = true, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(12, 0, 12, 12) }; ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Content = new StackPanel { Children = { box, ok } }; return dialog.ShowDialog() == true ? box.Text.Trim() : null;
    }

    private void ShowError(string message) => MessageBox.Show(this, message, "DespaiR Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
}
