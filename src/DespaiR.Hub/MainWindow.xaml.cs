using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace DespaiR.Hub;

public partial class MainWindow : Window
{
    private readonly ProjectLibrary library = new();
    private readonly HashSet<string> launching = new(StringComparer.OrdinalIgnoreCase);
    private string page = "projects";
    private string query = "";
    private Panel? projectCards;
    private static readonly Uri Artwork = new("pack://application:,,,/assets/eclipse.jpg");

    private string NativeRoot
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            return directory.Name.Equals("Hub", StringComparison.OrdinalIgnoreCase) && directory.Parent is not null
                ? directory.Parent.FullName : directory.FullName;
        }
    }

    private string InstallRoot => library.Settings.InstallDirectory ?? NativeRoot;
    private string ProjectsRoot => library.Settings.ProjectsDirectory ?? Path.Combine(InstallRoot, "Projects");
    private string SetupPath => Path.Combine(InstallRoot, "Setup", "DespaiR.Installer.exe");

    public MainWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => Safe(Render);
        try { library.Load(); }
        catch (Exception ex) { LogError("Не удалось прочитать библиотеку проектов: " + ex.Message); }
        Render();
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        page = (string)((Button)sender).Tag;
        Safe(Render);
    }

    private void Render()
    {
        PageContent.Children.Clear();
        HeaderActions.Children.Clear();
        foreach (var button in FindNavigationButtons(this))
            button.Background = (string)button.Tag == page ? Brush("AccentDark") : Brushes.Transparent;
        var versions = InstalledVersions();
        StatusText.Text = $"Hub {typeof(MainWindow).Assembly.GetName().Version?.ToString(2)}   ·   Версий с Editor: {versions.Length}   ·   {InstallRoot}";
        PageTitle.Text = page switch
        {
            "versions" => "Версии движка", "templates" => "Шаблоны", "docs" => "Документация",
            "settings" => "Настройки", _ => "Проекты"
        };
        switch (page)
        {
            case "versions": RenderVersions(versions); break;
            case "templates":
                AddTemplate("Пустой 2D", "Чистая сцена для нового проекта.", false);
                AddTemplate("2D Изометрия", "Стартовая сцена с объектом на изометрической сетке.", true);
                break;
            case "docs":
                PageContent.Children.Add(ActionButton("Руководство по установке", () => OpenShell(Path.Combine(InstallRoot, "Hub", "INSTALLER.md"))));
                PageContent.Children.Add(ActionButton("Папка проектов", () => { Directory.CreateDirectory(ProjectsRoot); OpenShell(ProjectsRoot); }));
                PageContent.Children.Add(ActionButton("Журнал ошибок Hub", () => {
                    Directory.CreateDirectory(ProjectLibrary.Profile);
                    var path = Path.Combine(ProjectLibrary.Profile, "hub.log");
                    using (File.Open(path, FileMode.OpenOrCreate)) { }
                    OpenShell(path);
                }));
                break;
            case "settings": RenderSettings(); break;
            default: RenderProjects(); break;
        }
    }

    private static IEnumerable<Button> FindNavigationButtons(DependencyObject parent)
    {
        if (parent is Button { Tag: string } button) yield return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            foreach (var child in FindNavigationButtons(VisualTreeHelper.GetChild(parent, i))) yield return child;
    }

    private void RenderProjects()
    {
        var last = library.Projects.Where(p => p.LastOpened.HasValue && File.Exists(p.Path)).MaxBy(p => p.LastOpened);
        var open = new Button { Content = "Открыть…" };
        var openMenu = new ContextMenu();
        openMenu.Items.Add(Menu("Файл project.json…", () => Import(false)));
        openMenu.Items.Add(Menu("Папка проекта…", () => Import(true)));
        open.Click += (_, _) => { openMenu.PlacementTarget = open; openMenu.IsOpen = true; };
        HeaderActions.Children.Add(open);
        HeaderActions.Children.Add(ActionButton("+ Создать проект", () => CreateProject(), true));

        var hero = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(22, 16, 22, 16) };
        if (last is not null) hero.Children.Add(Label("ПОСЛЕДНИЙ ПРОЕКТ", 12, true));
        var title = Label(last is null ? "Начните новый проект" : last.Name, 33);
        title.FontFamily = new FontFamily("Georgia");
        hero.Children.Add(title);
        hero.Children.Add(Label(last is null ? ProjectsRoot : $"DespaiR Engine {last.EngineVersion} · {last.LastOpenedText}", 14, true));
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        if (last is not null)
        {
            var resume = AsyncButton("▶  Продолжить", () => Launch(last));
            resume.Background = Brush("TextPrimary");
            resume.Foreground = Brush("Graphite");
            actions.Children.Add(resume);
        }
        else
        {
            actions.Children.Add(ActionButton("Создать проект", () => CreateProject(), true));
            actions.Children.Add(ActionButton("Открыть папку…", () => Import(true)));
        }
        hero.Children.Add(actions);
        var scene = LoadImage(last?.BannerPath) ?? new BitmapImage(Artwork);
        var layers = new Grid { MinHeight = 198, Background = new ImageBrush(scene) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Center } };
        layers.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(245, 9, 9, 10), Color.FromArgb(34, 9, 9, 10), 0) });
        layers.Children.Add(hero);
        var banner = Card(layers);
        banner.ClipToBounds = true;
        banner.Padding = new Thickness(0);
        PageContent.Children.Add(banner);

        var toolbar = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
        var all = Label("Все проекты", 22);
        all.FontWeight = FontWeights.SemiBold;
        all.Margin = new Thickness(0, 0, 16, 8);
        toolbar.Children.Add(all);
        var search = Field("Поиск по имени или пути", query, 194);
        toolbar.Children.Add(search);
        var sort = new ComboBox { ItemsSource = new[] { "Последний запуск", "Имя" }, SelectedIndex = library.Settings.SortByName ? 1 : 0, Margin = new Thickness(8, 0, 8, 6), VerticalAlignment = VerticalAlignment.Bottom, MinHeight = 32 };
        AutomationName(sort, "Сортировка");
        toolbar.Children.Add(sort);
        toolbar.Children.Add(ActionButton("▦", () => { library.Settings.Tiles = true; library.Save(); Render(); }, library.Settings.Tiles));
        toolbar.Children.Add(ActionButton("☰", () => { library.Settings.Tiles = false; library.Save(); Render(); }, !library.Settings.Tiles));
        AutomationName(toolbar.Children[^2], "Плитки");
        AutomationName(toolbar.Children[^1], "Список");
        PageContent.Children.Add(toolbar);
        projectCards = library.Settings.Tiles ? new WrapPanel() : new StackPanel();
        PageContent.Children.Add(projectCards);
        search.TextChanged += (_, _) => { query = search.Text; DrawProjects(); };
        sort.SelectionChanged += (_, _) => Safe(() => { library.Settings.SortByName = sort.SelectedIndex == 1; library.Save(); DrawProjects(); });
        DrawProjects();
    }

    private void DrawProjects()
    {
        projectCards!.Children.Clear();
        var filtered = library.Projects.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || p.Path.Contains(query, StringComparison.OrdinalIgnoreCase));
        var sorted = library.Settings.SortByName ? filtered.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            : filtered.OrderByDescending(p => p.LastOpened).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
        if (!library.Settings.Tiles && sorted.Any())
        {
            var headings = ProjectColumns();
            Put(headings, Label("Название", 13, true), 0);
            Put(headings, Label("Версия", 13, true), 1);
            Put(headings, Label("Последний запуск", 13, true), 2);
            projectCards.Children.Add(headings);
        }
        foreach (var p in sorted)
        {
            if (!library.Settings.Tiles)
            {
                projectCards.Children.Add(ProjectRow(p));
                continue;
            }
            var details = new StackPanel();
            if (LoadImage(p.CoverPath) is { } cover)
                details.Children.Add(new Image { Source = cover, Height = library.Settings.Tiles ? 96 : 56, Stretch = Stretch.UniformToFill, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left, Width = library.Settings.Tiles ? 232 : 100 });
            details.Children.Add(Label(p.Name, 19));
            details.Children.Add(Label(p.Path, 12, true));
            bool exists = File.Exists(p.Path);
            details.Children.Add(Label(exists ? $"Версия {p.EngineVersion ?? "не указана"} · {p.LastOpenedText}" : "Папка проекта недоступна", 12, true));
            var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
            if (exists)
            {
                buttons.Children.Add(AsyncButton("Открыть", () => Launch(p)));
                buttons.Children.Add(ActionButton("Проводник", () => OpenShell(Path.GetDirectoryName(p.Path)!)));
                buttons.Children.Add(ActionButton("Обложка…", () => { if (PickImage() is { } image) { library.ChangeProject(p, "cover", image); Render(); } }));
                buttons.Children.Add(ActionButton("Версия…", () => ChooseVersion(p)));
            }
            else buttons.Children.Add(ActionButton("Указать новый путь…", () => Import(true, p)));
            buttons.Children.Add(ActionButton("Убрать", () => { if (Confirm($"Убрать «{p.Name}» из библиотеки? Файлы сохранятся.")) { library.Remove(p); Render(); } }));
            details.Children.Add(buttons);
            var card = Card(details);
            if (library.Settings.Tiles) { card.Width = 270; card.Margin = new Thickness(0, 0, 10, 10); }
            projectCards.Children.Add(card);
        }
        if (projectCards.Children.Count == 0) projectCards.Children.Add(Label(query.Length == 0 ? "В библиотеке пока нет проектов." : "По вашему запросу ничего не найдено.", 14, true));
    }

    private FrameworkElement ProjectRow(HubProject project)
    {
        var row = ProjectColumns();
        bool exists = File.Exists(project.Path);
        var summary = new DockPanel { Margin = new Thickness(0, 0, 12, 0) };
        var picture = new Image { Width = 96, Height = 50, Stretch = Stretch.UniformToFill, ClipToBounds = true,
            Source = LoadImage(project.CoverPath) ?? new BitmapImage(Artwork), Margin = new Thickness(0, 0, 12, 0) };
        summary.Children.Add(picture);
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(AsyncButton(project.Name, () => Launch(project)));
        var path = Label(Path.GetDirectoryName(project.Path)!, 12, true);
        path.TextWrapping = TextWrapping.NoWrap;
        path.TextTrimming = TextTrimming.CharacterEllipsis;
        path.ToolTip = project.Path;
        info.Children.Add(path);
        summary.Children.Add(info);
        Put(row, summary, 0);
        Put(row, Label(project.EngineVersion ?? "—", 13), 1);
        Put(row, Label(exists ? project.LastOpenedText : "Папка недоступна", 13, true), 2);
        var more = new Button { Content = "⋯", ToolTip = "Действия проекта", Padding = new Thickness(8, 4, 8, 4) };
        AutomationName(more, "Действия проекта " + project.Name);
        var menu = new ContextMenu();
        if (exists)
        {
            menu.Items.Add(Menu("Открыть", () => _ = LaunchSafely(project)));
            menu.Items.Add(Menu("Показать в проводнике", () => OpenShell(Path.GetDirectoryName(project.Path)!)));
            menu.Items.Add(Menu("Изменить обложку…", () => { if (PickImage() is { } image) { library.ChangeProject(project, "cover", image); Render(); } }));
            menu.Items.Add(Menu("Выбрать версию…", () => ChooseVersion(project)));
        }
        else menu.Items.Add(Menu("Указать новый путь…", () => Import(true, project)));
        menu.Items.Add(Menu("Убрать из списка", () => { if (Confirm($"Убрать «{project.Name}» из библиотеки? Файлы сохранятся.")) { library.Remove(project); Render(); } }));
        more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };
        Put(row, more, 3);
        return new Border { Child = row, BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Brush("PanelRaised"), Padding = new Thickness(0, 7, 0, 4) };
    }

    private MenuItem Menu(string label, Action action)
    {
        var menu = new MenuItem { Header = label };
        menu.Click += (_, _) => Safe(action);
        return menu;
    }

    private static Grid ProjectColumns()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(77) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(122) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
        return grid;
    }

    private static void Put(Grid grid, FrameworkElement element, int index)
    {
        Grid.SetColumn(element, index);
        element.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(element);
    }

    private void Import(bool folder, HubProject? moved = null)
    {
        string? path = folder ? PickFolder("Выберите папку проекта", ProjectsRoot) : PickFile("Открыть проект", "Проект DespaiR|project.json");
        if (path is null) return;
        var project = library.Add(path, moved);
        Render();
        if (moved is null) _ = LaunchSafely(project);
    }

    private async Task LaunchSafely(HubProject project)
    {
        try { await Launch(project); }
        catch (Exception ex) { ShowError(ex.Message); }
    }

    private void AddTemplate(string title, string description, bool isometric)
    {
        var content = new StackPanel();
        content.Children.Add(Label(title, 21));
        content.Children.Add(Label(description, 14, true));
        content.Children.Add(ActionButton("Создать проект", () => CreateProject(isometric), true));
        PageContent.Children.Add(Card(content));
    }

    private void CreateProject(bool isometric = true)
    {
        var versions = InstalledVersions().Where(v => v.Editor is not null).ToArray();
        if (versions.Length == 0) { page = "versions"; Render(); throw new InvalidOperationException("Установите версию движка с Editor."); }
        var body = new StackPanel();
        body.Children.Add(Label("Имя проекта", 13));
        var name = Field("Имя проекта", "", 0);
        var folder = Field("Папка проекта", ProjectsRoot, 0);
        folder.IsReadOnly = true;
        var version = new ComboBox { ItemsSource = versions.Select(v => v.Version), SelectedItem = versions.Any(v => v.Version == library.Settings.DefaultVersion) ? library.Settings.DefaultVersion : versions[0].Version, Margin = new Thickness(0, 0, 0, 8) };
        var template = new ComboBox { ItemsSource = new[] { "Пустой 2D", "2D Изометрия" }, SelectedIndex = isometric ? 1 : 0, Margin = new Thickness(0, 0, 0, 8) };
        string? customFolder = null;
        string? image = null;
        var cover = ActionButton("Выбрать обложку…", () => { if (PickImage() is { } path) { image = path; } });
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted") };
        cover.Click += (_, _) => preview.Text = image is null ? "" : Path.GetFileName(image);
        name.TextChanged += (_, _) => folder.Text = customFolder ?? Path.Combine(ProjectsRoot, name.Text.Trim().TrimStart('/', '\\'));
        body.Children.Add(name);
        body.Children.Add(Label("Папка проекта", 13));
        body.Children.Add(folder);
        body.Children.Add(ActionButton("Выбрать другую папку…", () => {
            if (PickFolder("Выберите пустую папку проекта", ProjectsRoot) is { } path) { customFolder = path; folder.Text = path; }
        }));
        body.Children.Add(Label("Версия движка", 13));
        body.Children.Add(version);
        body.Children.Add(Label("Шаблон", 13));
        body.Children.Add(template);
        body.Children.Add(cover);
        body.Children.Add(preview);
        HubProject? created = null;
        Dialog("Создать проект", body, "Создать", () =>
        {
            var title = name.Text.Trim();
            if (title.Length == 0 || title.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || title.EndsWith('.') ||
                Path.GetFileNameWithoutExtension(title).ToUpperInvariant() is "CON" or "PRN" or "AUX" or "NUL" ||
                System.Text.RegularExpressions.Regex.IsMatch(title, @"^(COM|LPT)[1-9¹²³](\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                throw new InvalidDataException("Введите допустимое имя папки проекта.");
            created = library.Create(customFolder ?? Path.Combine(ProjectsRoot, title), title, (string)version.SelectedItem!, template.SelectedIndex == 1, image);
        });
        if (created is null) return;
        page = "projects";
        query = "";
        Render();
        _ = LaunchSafely(created);
    }

    private sealed record InstalledEngine(string Version, string Directory, string? Editor, string Components);

    private InstalledEngine[] InstalledVersions()
    {
        var root = Path.Combine(InstallRoot, "Engines");
        if (!Directory.Exists(root)) return [];
        return Directory.EnumerateDirectories(root).Select(folder =>
        {
            var directory = Path.Combine(folder, "win-x64");
            var editor = Path.Combine(directory, "DespaiR.Editor.exe");
            var runtime = Path.Combine(directory, "DespaiR.Runtime.exe");
            bool hasEditor = File.Exists(editor), hasRuntime = File.Exists(runtime);
            return new InstalledEngine(Path.GetFileName(folder), directory, hasEditor ? editor : null,
                string.Join(" · ", new[] { hasEditor ? "Editor" : null, hasRuntime ? "Runtime" : null }.OfType<string>()));
        }).Where(v => v.Components.Length > 0).OrderByDescending(v => Version.TryParse(v.Version, out var version) ? version : null)
          .ThenByDescending(v => v.Version, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private void RenderVersions(InstalledEngine[] versions)
    {
        var sources = new WrapPanel();
        sources.Children.Add(AsyncButton("Установить из GitHub…", () => OpenOnlineSetup(false), true));
        sources.Children.Add(AsyncButton("Установить из ZIP…", () => InstallLocal()));
        PageContent.Children.Add(sources);
        if (versions.Length == 0) PageContent.Children.Add(Label("Нет установленных версий.", 15, true));
        foreach (var version in versions)
        {
            var detail = new StackPanel();
            detail.Children.Add(Label(version.Version + (version.Version == library.Settings.DefaultVersion ? " · по умолчанию" : ""), 20));
            detail.Children.Add(Label($"{version.Components}   ·   {version.Directory}", 13, true));
            var buttons = new WrapPanel();
            if (version.Editor is not null)
                buttons.Children.Add(ActionButton("По умолчанию", () => { library.Settings.DefaultVersion = version.Version; library.Save(); Render(); }));
            buttons.Children.Add(AsyncButton("Восстановить из ZIP…", () => InstallLocal(version.Version)));
            buttons.Children.Add(AsyncButton("Удалить", async () =>
            {
                var linked = library.Projects.Where(p => p.EngineVersion == version.Version).Select(p => p.Name).ToArray();
                var projects = linked.Length == 0 ? "" : "\nСвязанные проекты: " + string.Join(", ", linked);
                if (Confirm($"Удалить {version.Version} ({version.Components})?{projects}"))
                    await RunSetup("--uninstall-version", version.Version);
            }));
            detail.Children.Add(buttons);
            PageContent.Children.Add(Card(detail));
        }
    }

    private async Task OpenOnlineSetup(bool updateHub)
    {
        if (!File.Exists(SetupPath)) throw new FileNotFoundException("Установите Hub с актуальным Setup: " + SetupPath);
        if (updateHub && !Confirm("Для обновления Hub закроется. Вы сможете открыть его снова из Setup. Продолжить?")) return;
        var start = new ProcessStartInfo(SetupPath) { UseShellExecute = false };
        foreach (var argument in new[] { "--online-ui", "--install-dir", InstallRoot, "--components", updateHub ? "hub" : "editor,runtime" })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Не удалось запустить Setup.");
        if (updateHub) { Close(); return; }
        await process.WaitForExitAsync();
        Render();
    }

    private async Task InstallLocal(string? version = null)
    {
        var path = PickFile("Выберите автономный пакет", "Пакет DespaiR|*.zip");
        if (path is null) return;
        if (version is null) await RunSetup("--update", "--package", path, "--components", "editor,runtime", "--no-shortcut");
        else await RunSetup("--update", "--package", path, "--expect-version", version, "--components", "editor,runtime", "--no-shortcut");
    }

    private async Task RunSetup(params string[] args)
    {
        if (!File.Exists(SetupPath)) throw new FileNotFoundException("Установите Hub с актуальным Setup: " + SetupPath);
        var start = new ProcessStartInfo(SetupPath) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        start.ArgumentList.Add("--install-dir");
        start.ArgumentList.Add(InstallRoot);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new IOException("Не удалось запустить Setup.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        StatusText.Text = "Setup выполняет операцию…";
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new IOException((await stderr).Trim() is { Length: > 0 } error ? error : "Setup завершился с ошибкой.");
        Render();
        StatusText.Text = (await stdout).Trim().Split('\n').LastOrDefault() ?? "Готово";
    }

    private string? SelectVersion(string title, string description)
    {
        var versions = InstalledVersions().Where(v => v.Editor is not null).Select(v => v.Version).ToArray();
        if (versions.Length == 0) { page = "versions"; Render(); throw new InvalidOperationException("Установите версию движка с Editor."); }
        var choices = new ComboBox { ItemsSource = versions, SelectedIndex = 0 };
        var body = new StackPanel();
        body.Children.Add(Label(description, 14));
        body.Children.Add(choices);
        string? selected = null;
        Dialog(title, body, "Подтвердить", () => selected = (string)choices.SelectedItem);
        return selected;
    }

    private void ChooseVersion(HubProject project)
    {
        var selected = SelectVersion("Версия проекта", $"Текущая версия: {project.EngineVersion ?? "не указана"}. Выберите версию для следующего запуска.");
        if (selected is null || selected == project.EngineVersion) return;
        var name = Path.GetFileName(Path.GetDirectoryName(project.Path)) + "-" + selected;
        var copy = Path.Combine(ProjectsRoot, name);
        if (Confirm($"Скопировать «{project.Name}» для версии {selected}? Исходный проект сохранится.\n\nПапка копии: {copy}"))
        {
            library.CopyForVersion(project, copy, selected);
            Render();
        }
    }

    private async Task Launch(HubProject project)
    {
        project = ProjectLibrary.Read(project.Path) with { LastOpened = project.LastOpened };
        if (ProjectLibrary.IsLegacyStarter(project))
        {
            var selected = SelectVersion("Восстановить проект",
                $"Старый Hub создал проект «{project.Name}» без стартовой сцены. Будет создана рабочая копия с пустой сценой в {ProjectsRoot}. Исходные файлы сохранятся. Выберите версию редактора для копии.");
            if (selected is null) return;
            project = library.RestoreLegacyStarter(project, ProjectsRoot, selected);
            Render();
        }
        var version = project.EngineVersion;
        var editor = InstalledVersions().FirstOrDefault(v => string.Equals(v.Version, version, StringComparison.OrdinalIgnoreCase))?.Editor;
        if (editor is null)
        {
            if (version is not null)
            {
                if (Confirm($"Версия {version} недоступна. Открыть раздел установки версий?")) { page = "versions"; Render(); }
                return;
            }
            version = SelectVersion("Версия проекта", "В проекте не указана версия. Выберите установленный редактор для этого запуска.");
            if (version is null) return;
            editor = InstalledVersions().First(v => v.Version == version).Editor!;
        }

        if (!launching.Add(project.Path)) throw new InvalidOperationException("Этот проект уже открывается.");
        try
        {
            var channel = "DespaiR.Hub." + Guid.NewGuid().ToString("N");
            using var pipe = new NamedPipeServerStream(channel, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var start = new ProcessStartInfo(editor) { WorkingDirectory = Path.GetDirectoryName(editor)!, UseShellExecute = false };
            start.ArgumentList.Add("--project");
            start.ArgumentList.Add(project.Path);
            start.Environment["DESPAIR_HUB_LAUNCH_PIPE"] = channel;
            using var process = Process.Start(start) ?? throw new IOException("Не удалось запустить редактор.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                var connect = pipe.WaitForConnectionAsync(timeout.Token);
                var exit = process.WaitForExitAsync(timeout.Token);
                if (await Task.WhenAny(connect, exit) == exit && !pipe.IsConnected)
                    throw new IOException("Редактор завершился до подтверждения загрузки.");
                await connect;
                using var reader = new StreamReader(pipe, Encoding.UTF8);
                var result = await reader.ReadLineAsync(timeout.Token);
                if (result != "OK") throw new IOException(result ?? "Редактор не подтвердил загрузку.");
            }
            catch (OperationCanceledException) { throw new IOException("Редактор не подтвердил загрузку за 30 секунд."); }
            finally { timeout.Cancel(); }
            library.MarkOpened(project);
            Render();
        }
        finally { launching.Remove(project.Path); }
    }

    private void RenderSettings()
    {
        var settings = library.Settings;
        var body = new StackPanel();
        var projects = Field("Папка проектов", ProjectsRoot, 0);
        var installs = Field("Папка установки", InstallRoot, 0);
        var editor = Field("Внешний редактор", settings.ExternalEditor ?? "", 0);
        body.Children.Add(Label("Папка проектов", 13));
        body.Children.Add(projects);
        body.Children.Add(Label("Папка установки", 13));
        body.Children.Add(installs);
        body.Children.Add(Label("Внешний редактор", 13));
        body.Children.Add(editor);
        body.Children.Add(AsyncButton("Обновить Hub из GitHub…", () => OpenOnlineSetup(true)));
        body.Children.Add(ActionButton("Сохранить", () =>
        {
            string? Absolute(string value) => string.IsNullOrWhiteSpace(value) ? null : Path.GetFullPath(value.Trim());
            var installPath = Absolute(installs.Text);
            var projectPath = Absolute(projects.Text);
            settings.ProjectsDirectory = projectPath is not null && ProjectLibrary.PathsEqual(projectPath, Path.Combine(InstallRoot, "Projects")) ? null : projectPath;
            settings.InstallDirectory = installPath;
            settings.ExternalEditor = string.IsNullOrWhiteSpace(editor.Text) ? null : editor.Text.Trim();
            library.Save();
            Render();
        }, true));
        PageContent.Children.Add(Card(body));
    }

    private void Dialog(string title, StackPanel body, string action, Action submit)
    {
        var window = new Window { Owner = this, Title = title, Width = 480, Height = 470, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("Graphite"), Foreground = Brush("TextPrimary"), FontFamily = FontFamily, FontSize = FontSize, ShowInTaskbar = false };
        var layout = new DockPanel { Margin = new Thickness(18) };
        var actions = new WrapPanel();
        DockPanel.SetDock(actions, Dock.Bottom);
        var error = Label("", 13);
        error.Foreground = Brush("Accent");
        DockPanel.SetDock(error, Dock.Bottom);
        var ok = new Button { Content = action, Background = Brush("Accent"), IsDefault = true };
        ok.Click += (_, _) => { try { submit(); window.DialogResult = true; } catch (Exception ex) { error.Text = ex.Message; } };
        actions.Children.Add(ok);
        actions.Children.Add(new Button { Content = "Отмена", IsCancel = true });
        layout.Children.Add(actions);
        layout.Children.Add(error);
        layout.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        window.Content = layout;
        window.ShowDialog();
    }

    private Button ActionButton(string caption, Action action, bool primary = false)
    {
        var button = new Button { Content = caption };
        if (primary) button.Background = Brush("Accent");
        button.Click += (_, _) => Safe(action);
        return button;
    }

    private Button AsyncButton(string caption, Func<Task> action, bool primary = false)
    {
        var button = new Button { Content = caption };
        if (primary) button.Background = Brush("Accent");
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) { ShowError(ex.Message); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private static TextBlock Label(string text, double size, bool muted = false) => new() {
        Text = text, FontSize = size, Foreground = Brush(muted ? "TextMuted" : "TextPrimary"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 5)
    };

    private static Border Card(UIElement child) => new() {
        Child = child, Padding = new Thickness(16), Background = Brush("Panel"), BorderBrush = Brush("PanelRaised"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 10)
    };

    private static TextBox Field(string caption, string value, double width)
    {
        var box = new TextBox { Text = value, MinHeight = 32, Padding = new Thickness(8, 5, 8, 5), Margin = new Thickness(0, 0, 0, 8),
            Background = Brush("PanelRaised"), Foreground = Brush("TextPrimary"), CaretBrush = Brush("TextPrimary"), ToolTip = caption };
        if (width > 0) box.Width = width;
        AutomationName(box, caption);
        return box;
    }

    private static void AutomationName(DependencyObject target, string name) => System.Windows.Automation.AutomationProperties.SetName(target, name);
    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
    private static BitmapImage? LoadImage(string? path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 1100;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or UnauthorizedAccessException) { return null; }
    }

    private string? PickImage() => PickFile("Обложка проекта", "Изображения|*.png;*.jpg;*.jpeg;*.bmp");
    private string? PickFile(string title, string filter)
    {
        var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? PickFolder(string title, string initial)
    {
        var dialog = new OpenFolderDialog { Title = title, InitialDirectory = Directory.Exists(initial) ? initial : InstallRoot };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    private static void OpenShell(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) throw new FileNotFoundException("Путь не найден: " + path);
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private bool Confirm(string message) => MessageBox.Show(this, message, "DespaiR Hub", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    private void Safe(Action action) { try { action(); } catch (Exception ex) { ShowError(ex.Message); } }
    private void ShowError(string message)
    {
        LogError(message);
        MessageBox.Show(this, message, "DespaiR Hub", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private static void LogError(string message)
    {
        try { Directory.CreateDirectory(ProjectLibrary.Profile); File.AppendAllText(Path.Combine(ProjectLibrary.Profile, "hub.log"), $"{DateTimeOffset.Now:O} {message}\n"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
