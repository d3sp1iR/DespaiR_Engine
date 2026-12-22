using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace DespaiR.Hub;

public partial class MainWindow
{
    private static void StartRuntime(HubProject project, string executable)
    {
        var start = new System.Diagnostics.ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable)!, UseShellExecute = false };
        start.ArgumentList.Add("--project");
        start.ArgumentList.Add(project.Path);
        using var process = System.Diagnostics.Process.Start(start) ?? throw new IOException("Не удалось запустить Runtime.");
    }

    private void AddGameTemplate(ProjectTemplate template, string title, string description, string resource)
    {
        var row = new DockPanel();
        using var input = typeof(MainWindow).Assembly.GetManifestResourceStream(template + "/" + resource);
        if (input != null)
        {
            var sprite = new BitmapImage();
            sprite.BeginInit();
            sprite.CacheOption = BitmapCacheOption.OnLoad;
            sprite.StreamSource = input;
            sprite.EndInit();
            row.Children.Add(new Image { Source = sprite, Width = 104, Height = 96, Margin = new(14, 0, 38, 0) });
        }
        var body = new StackPanel();
        body.Children.Add(Label(title, 22));
        body.Children.Add(Label(description, 15, true));
        var button = ActionButton("Создать демо", () => CreateProject(false, template), true);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        body.Children.Add(button);
        row.Children.Add(body);
        PageContent.Children.Add(Card(row));
    }

    private void RenameProject(HubProject project)
    {
        var body = new StackPanel();
        body.Children.Add(Label("Название проекта", 15));
        var name = Field("Название", project.Name, 0);
        body.Children.Add(name);
        var move = new CheckBox { Content = "Переименовать и папку проекта", Margin = new(0, 10, 0, 12) };
        body.Children.Add(move);
        body.Children.Add(Label(Path.GetDirectoryName(project.Path)!, 13, true));
        Dialog("Переименовать проект", body, "Сохранить", () =>
            library.Rename(project, name.Text, move.IsChecked == true, ProjectsRoot, InstallRoot));
        query = "";
        Render();
    }

    private string AvailableCopy(HubProject project, string suffix)
    {
        var path = Path.Combine(ProjectsRoot, Path.GetFileName(Path.GetDirectoryName(project.Path)) + suffix);
        var candidate = path;
        for (int i = 2; Directory.Exists(candidate) || File.Exists(candidate); i++) candidate = path + " " + i;
        return candidate;
    }

    private void DuplicateProject(HubProject project)
    {
        if (project.EngineVersion == null) { ChooseVersion(project); return; }
        var body = new StackPanel();
        var name = Field("Имя копии", Path.GetFileName(AvailableCopy(project, " (копия)")), 0);
        body.Children.Add(Label("Название и папка копии", 15));
        body.Children.Add(name);
        body.Children.Add(Label(ProjectsRoot, 13, true));
        Dialog("Дублировать проект", body, "Создать копию", () =>
        {
            var title = ProjectLibrary.FolderName(name.Text);
            library.CopyForVersion(project, Path.Combine(ProjectsRoot, title), project.EngineVersion, title);
        });
        query = ""; Render();
    }

    private void ChooseVersion(HubProject project)
    {
        var versions = InstalledVersions().Where(v => v.Editor != null).Select(v => v.Version).ToArray();
        if (versions.Length == 0) { page = "versions"; Render(); return; }
        var choices = new ComboBox { ItemsSource = versions, SelectedIndex = 0, Margin = new(0, 8, 0, 14) };
        var copy = new CheckBox { Content = "Создать копию для выбранной версии", IsChecked = true, Margin = new(0, 0, 0, 12) };
        var body = new StackPanel();
        body.Children.Add(Label(project.Name, 21));
        body.Children.Add(Label("Текущий редактор   " + (project.EngineVersion ?? "не указан"), 15, true));
        body.Children.Add(choices);
        body.Children.Add(copy);
        var note = Label("", 14, true);
        body.Children.Add(note);
        void Preview()
        {
            var version = (string)choices.SelectedItem;
            bool older = Version.TryParse(project.EngineVersion, out var old) && Version.TryParse(version, out var next) && next < old;
            if (older) copy.IsChecked = true;
            copy.IsEnabled = !older;
            note.Text = copy.IsChecked == true
                ? (older ? "Старый редактор может не поддерживать новые компоненты.\n" : "") + "Папка копии\n" + AvailableCopy(project, "-" + version)
                : "Версия изменится в project.json исходного проекта. Ресурсы и сцены останутся в текущей папке.";
        }
        choices.SelectionChanged += (_, _) => Preview();
        copy.Click += (_, _) => Preview();
        Preview();
        Dialog("Сменить версию редактора", body, "Применить", () =>
        {
            var version = (string)choices.SelectedItem;
            if (version == project.EngineVersion) return;
            if (copy.IsChecked == true) library.CopyForVersion(project, AvailableCopy(project, "-" + version), version);
            else library.PinVersion(project, version);
        });
        Render();
    }

    private void TrashProject(HubProject project)
    {
        var folder = Path.GetDirectoryName(project.Path)!;
        if (MessageBox.Show(this, $"Переместить «{project.Name}» в корзину Hub?\n\nВся папка вместе с файлами будет перемещена\n{folder}\n\nВосстановить проект можно через «Настройки → Корзина проектов».",
            "Удалить проект", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        library.MoveToTrash(project, ProjectsRoot, InstallRoot);
        Render();
    }

    private void RenderTrash()
    {
        HeaderActions.Children.Add(ActionButton("К проектам", () => { page = "projects"; Render(); }));
        PageContent.Children.Add(Label("Проекты остаются на диске в .DespaiR-Trash рядом с исходной папкой. Восстановление возвращает их по прежнему пути.", 15, true));
        if (library.Settings.Trash.Count == 0) PageContent.Children.Add(Label("Корзина пуста", 19));
        foreach (var entry in library.Settings.Trash.AsEnumerable().Reverse())
        {
            var body = new StackPanel();
            body.Children.Add(Label(entry.Original.Name, 20));
            body.Children.Add(Label(Path.GetDirectoryName(entry.Original.Path)!, 14, true));
            var buttons = new WrapPanel();
            buttons.Children.Add(ActionButton("Восстановить", () => { library.Restore(entry); page = "projects"; query = ""; Render(); }, true));
            buttons.Children.Add(ActionButton("Показать в проводнике", () => OpenShell(entry.Folder)));
            body.Children.Add(buttons);
            PageContent.Children.Add(Card(body));
        }
    }
}
