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
    private static readonly Uri Artwork = new("pack://application:,,,/assets/citadel.png");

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

    public MainWindow() : this(null) { }

    public MainWindow(ProjectLibrary? projects)
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Loaded += (_, _) => Safe(Render);
        SizeChanged += (_, _) =>
        {
            Brand.Height = ActualHeight < 650 ? 147 : 210;
            BrandCredit.Visibility = ActualHeight < 650 ? Visibility.Collapsed : Visibility.Visible;
            PageTitle.FontSize = ActualWidth < 950 ? 26 : 34;
            if (compact != (ActualWidth < 1000)) { compact = !compact; Safe(Render); }
        };
        if (projects != null) library = projects;
        else try { library.Load(); }
            catch (Exception ex) { LogError("Не удалось прочитать библиотеку проектов: " + ex.Message); }
        Render();
    }

    private void Navigate(object sender, RoutedEventArgs e)
    {
        page = (string)((Button)sender).Tag;
        BodyScroll.ScrollToTop();
        Safe(Render);
    }

    private void Render()
    {
        PageContent.Children.Clear();
        HeaderActions.Children.Clear();
        foreach (var button in new[] { Navprojects, Navversions, Navtemplates, Navdocs, Navsettings })
        {
            bool current = (string)button.Tag == page;
            button.Background = current ? Brush("ActivePage") : Brushes.Transparent;
            button.BorderBrush = current ? Brushes.Tomato : Brushes.Transparent;
        }
        var versions = InstalledVersions();
        var installed = versions.FirstOrDefault(v => v.Editor != null && v.Version == library.Settings.DefaultVersion)
            ?? versions.FirstOrDefault(v => v.Editor != null);
        StatusMark.Fill = installed == null ? Brushes.Orange : Brushes.LightGreen;
        StatusText.Text = installed == null ? "Редактор не установлен" : $"Движок установлен    ·    {installed.Version}";
        StatusText.ToolTip = InstallRoot;
        var versionFile = Path.Combine(AppContext.BaseDirectory, "hub-version.txt");
        HubVersion.Text = "Hub " + (File.Exists(versionFile) ? File.ReadAllText(versionFile).Trim() : "Dev");
        PageTitle.Text = page switch
        {
            "trash" => "Корзина проектов",
            "versions" => "Версии движка",
            "templates" => "Шаблоны",
            "docs" => "Документация",
            "settings" => "Настройки",
            _ => "Проекты"
        };
        switch (page)
        {
            case "versions": RenderVersions(versions); break;
            case "templates":
                AddGameTemplate(ProjectTemplate.Outpost, "Сумеречная застава", "Поговорите со смотрителем, подберите ключ и откройте сундук. WASD, Shift и E.", "Assets/Presets/DarkFantasy/Knight.png");
                AddGameTemplate(ProjectTemplate.CatMouse, "Кошки-мышки", "Управляйте мышкой с помощью WASD или щелчком. Продержитесь 20 секунд.", "Assets/Cat.png");
                AddTemplate("2D", "Прямоугольная сетка для платформера или игры с видом сверху.", false);
                AddTemplate("Изометрия", "Ромбовидная сетка для тактики или строительства.", true);
                PageContent.Children.Add(GraphGuide());
                break;
            case "docs":
                PageContent.Children.Add(GraphGuide());
                PageContent.Children.Add(ActionButton("Руководство по установке", () => OpenShell(Path.Combine(InstallRoot, "Hub", "INSTALLER.md"))));
                PageContent.Children.Add(ActionButton("Папка проектов", () => { Directory.CreateDirectory(ProjectsRoot); OpenShell(ProjectsRoot); }));
                PageContent.Children.Add(ActionButton("Журнал ошибок Hub", () =>
                {
                    Directory.CreateDirectory(ProjectLibrary.Profile);
                    var path = Path.Combine(ProjectLibrary.Profile, "hub.log");
                    using (File.Open(path, FileMode.OpenOrCreate)) { }
                    OpenShell(path);
                }));
                break;
            case "settings": RenderSettings(); break;
            case "trash": RenderTrash(); break;
            default: RenderProjects(); break;
        }
    }

    private Button ProjectMenu(HubProject project)
    {
        bool exists = File.Exists(project.Path);
        var more = new Button { Content = "⋯", ToolTip = "Действия проекта", Padding = new Thickness(8, 4, 8, 4) };
        AutomationName(more, "Действия проекта " + project.Name);
        var menu = new ContextMenu();
        if (exists)
        {
            menu.Items.Add(Menu("Открыть", () => _ = LaunchSafely(project)));
            var version = InstalledVersions().FirstOrDefault(v => v.Version == project.EngineVersion);
            if (version != null && Version.TryParse(version.Version, out var number) && number >= new Version(0, 1, 13))
            {
                var runtime = Path.Combine(version.Directory, "DespaiR.Runtime.exe");
                if (File.Exists(runtime)) menu.Items.Add(Menu("Запустить игру", () => StartRuntime(project, runtime)));
            }
            menu.Items.Add(Menu("Показать в проводнике", () => OpenShell(Path.GetDirectoryName(project.Path)!)));
            menu.Items.Add(Menu("Изменить обложку…", () => { if (PickImage() is { } image) { library.ChangeProject(project, "cover", image); Render(); } }));
            menu.Items.Add(new Separator());
            menu.Items.Add(Menu("Переименовать…", () => RenameProject(project)));
            menu.Items.Add(Menu("Сменить версию редактора…", () => ChooseVersion(project)));
            menu.Items.Add(Menu("Дублировать проект…", () => DuplicateProject(project)));
            menu.Items.Add(Menu("Скопировать путь", () => Clipboard.SetText(Path.GetDirectoryName(project.Path)!)));
        }
        else menu.Items.Add(Menu("Указать новый путь…", () => Import(true, project)));
        menu.Items.Add(Menu("Убрать из списка", () => { if (Confirm($"Убрать «{project.Name}» из библиотеки? Файлы сохранятся.")) { library.Remove(project); Render(); } }));
        if (exists)
        {
            var trash = Menu("Удалить проект…", () => TrashProject(project));
            trash.Foreground = Brushes.Salmon;
            menu.Items.Add(trash);
        }
        more.ContextMenu = menu;
        more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };
        more.Background = Brushes.Transparent;
        more.BorderThickness = new Thickness(0);
        more.FontSize = 20;
        more.Margin = new Thickness(0);
        return more;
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
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(98) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(155) });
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

    private static Border GraphGuide()
    {
        var info = new StackPanel();
        info.Children.Add(Label("Первый граф за минуту", 21));
        info.Children.Add(Label("1. Создайте проект с примером Graph и откройте вкладку DespaiR Graph.", 15));
        info.Children.Add(Label("2. Нажмите «Играть», затем «Действие». Дракон сдвинется на две клетки.", 15));
        info.Children.Add(Label("3. Остановите игру, снимите флажок «Можно двигаться» и повторите запуск. Вторая ветка покажет сообщение.", 15));
        return Card(info);
    }

    private void AddTemplate(string title, string description, bool isometric)
    {
        var row = new DockPanel();
        var drawing = new System.Windows.Controls.Canvas { Width = 140, Height = 110, ClipToBounds = true, Margin = new(0, 0, 16, 0), Background = Brush("Graphite") };
        for (int i = -8; i <= 8; i++)
        {
            void Line(double x, double y, double x2, double y2) => drawing.Children.Add(new System.Windows.Shapes.Line { X1 = x, Y1 = y, X2 = x2, Y2 = y2, Stroke = Brush("Line") });
            int v = i * 20;
            if (isometric) { Line(0, v, 140, v + 70); Line(0, v, 140, v - 70); }
            else { Line(v, 0, v, 110); Line(0, v, 140, v); }
        }
        var image = new Image { Source = new BitmapImage(new Uri("pack://application:,,,/assets/dragon.png")), Width = 78, Height = 78 };
        Canvas.SetLeft(image, 31); Canvas.SetTop(image, 16); drawing.Children.Add(image);
        row.Children.Add(drawing);
        var content = new StackPanel();
        content.Children.Add(Label(title, 22));
        content.Children.Add(Label(description, 15, true));
        var buttons = new WrapPanel { Margin = new(0, 8, 0, 0) };
        buttons.Children.Add(ActionButton("Пустой проект", () => CreateProject(isometric)));
        buttons.Children.Add(ActionButton("Пример Graph", () => CreateProject(isometric, ProjectTemplate.Branch), true));
        content.Children.Add(buttons); row.Children.Add(content);
        PageContent.Children.Add(Card(row));
    }

    private void CreateProject(bool isometric = false, ProjectTemplate example = ProjectTemplate.Empty)
    {
        var versions = InstalledVersions().Where(v => v.Editor is not null).ToArray();
        if (versions.Length == 0) { page = "versions"; Render(); throw new InvalidOperationException("Установите версию движка с Editor."); }
        var body = new StackPanel();
        body.Children.Add(Label("Имя проекта", 13));
        var name = Field("Имя проекта", "", 0);
        var folder = Field("Папка проекта", ProjectsRoot, 0);
        folder.IsReadOnly = true;
        var version = new ComboBox { ItemsSource = versions.Select(v => v.Version), SelectedItem = versions.Any(v => v.Version == library.Settings.DefaultVersion) ? library.Settings.DefaultVersion : versions[0].Version, Margin = new Thickness(0, 0, 0, 8) };
        var template = new ComboBox { ItemsSource = new[] { "2D", "Изометрия" }, SelectedIndex = isometric ? 1 : 0, Margin = new Thickness(0, 0, 0, 8) };
        string? customFolder = null;
        string? image = null;
        var cover = ActionButton("Выбрать обложку…", () => { if (PickImage() is { } path) { image = path; } });
        var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brush("TextMuted") };
        cover.Click += (_, _) => preview.Text = image is null ? "" : Path.GetFileName(image);
        name.TextChanged += (_, _) => folder.Text = customFolder ?? Path.Combine(ProjectsRoot, name.Text.Trim().TrimStart('/', '\\'));
        body.Children.Add(name);
        body.Children.Add(Label("Папка проекта", 13));
        body.Children.Add(folder);
        body.Children.Add(ActionButton("Выбрать другую папку…", () =>
        {
            if (PickFolder("Выберите пустую папку проекта", ProjectsRoot) is { } path) { customFolder = path; folder.Text = path; }
        }));
        body.Children.Add(Label("Версия движка", 13));
        body.Children.Add(version);
        body.Children.Add(Label("Шаблон", 13));
        body.Children.Add(template);
        var sample = new ComboBox { ItemsSource = new[] { "Пустая сцена", "Пример Graph", "Кошки-мышки", "Сумеречная застава" }, SelectedIndex = (int)example, Margin = new(0, 4, 0, 12) };
        body.Children.Add(Label("Содержимое проекта", 13));
        body.Children.Add(sample);
        void UpdateTemplate()
        {
            bool demo = sample.SelectedIndex >= 2;
            if (demo) template.SelectedIndex = 0;
            template.IsEnabled = !demo;
            if (sample.SelectedIndex > 0) version.SelectedIndex = 0;
        }
        sample.SelectionChanged += (_, _) => UpdateTemplate();
        UpdateTemplate();
        if (example is ProjectTemplate.Outpost or ProjectTemplate.CatMouse) name.Text = (string)sample.SelectedItem;
        body.Children.Add(Label("Обложка проекта", 13));
        body.Children.Add(cover);
        body.Children.Add(preview);
        HubProject? created = null;
        Dialog("Создать проект", body, "Создать", () =>
        {
            var title = ProjectLibrary.FolderName(name.Text);
            created = library.Create(customFolder ?? Path.Combine(ProjectsRoot, title), title, (string)version.SelectedItem!, template.SelectedIndex == 1, image, (ProjectTemplate)sample.SelectedIndex);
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
        PageContent.Children.Add(ActionButton($"Корзина проектов ({library.Settings.Trash.Count})", () => { page = "trash"; Render(); }));
        var settings = library.Settings;
        var body = new StackPanel();
        body.Children.Add(Label("Пути и инструменты", 22));
        var projects = Field("Папка проектов", ProjectsRoot, 0);
        var installs = Field("Папка установки", InstallRoot, 0);
        var editor = Field("Внешний редактор", settings.ExternalEditor ?? "", 0);
        body.Children.Add(Label("Папка проектов", 13));
        body.Children.Add(projects);
        body.Children.Add(Label("Папка установки", 13));
        body.Children.Add(installs);
        body.Children.Add(Label("Внешний редактор", 13));
        body.Children.Add(editor);
        var updates = new StackPanel();
        updates.Children.Add(Label("Обновления Hub", 22));
        updates.Children.Add(Label("Для установки редактора откройте «Версии движка». Обновление Hub не меняет привязки проектов.", 15, true));
        var update = AsyncButton("Обновить Hub из GitHub…", () => OpenOnlineSetup(true));
        update.HorizontalAlignment = HorizontalAlignment.Left;
        updates.Children.Add(update);
        PageContent.Children.Add(Card(updates));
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
        var window = new Window
        {
            Owner = this,
            Title = title,
            Width = 520,
            Height = Math.Min(650, SystemParameters.WorkArea.Height),
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brush("Graphite"),
            Foreground = Brush("TextPrimary"),
            FontFamily = FontFamily,
            FontSize = FontSize,
            ShowInTaskbar = false
        };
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
        if (primary) { button.Background = Brush("Accent"); button.BorderBrush = Brushes.Tomato; button.FontWeight = FontWeights.SemiBold; }
        button.Click += (_, _) => Safe(action);
        return button;
    }

    private Button AsyncButton(string caption, Func<Task> action, bool primary = false)
    {
        var button = new Button { Content = caption };
        if (primary) { button.Background = Brush("Accent"); button.BorderBrush = Brushes.Tomato; button.FontWeight = FontWeights.SemiBold; }
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            catch (Exception ex) { ShowError(ex.Message); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private static TextBlock Label(string text, double size, bool muted = false) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = Brush(muted ? "TextMuted" : "TextPrimary"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 0, 0, 5)
    };

    private static Border Card(UIElement child) => new()
    {
        Child = child,
        Padding = new Thickness(16),
        Background = Brush("Panel"),
        BorderBrush = Brush("PanelRaised"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8),
        Margin = new Thickness(0, 0, 0, 10)
    };

    private static TextBox Field(string caption, string value, double width)
    {
        var box = new TextBox
        {
            Text = value,
            MinHeight = 32,
            Padding = new Thickness(8, 5, 8, 5),
            Margin = new Thickness(0, 0, 0, 8),
            Background = Brush("PanelRaised"),
            Foreground = Brush("TextPrimary"),
            CaretBrush = Brush("TextPrimary"),
            ToolTip = caption
        };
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
