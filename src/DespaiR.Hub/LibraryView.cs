using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DespaiR.Hub;

public partial class MainWindow
{
    private bool compact;
    private static readonly FontFamily Symbols = new("Segoe MDL2 Assets");
    private static readonly Lazy<BitmapImage> DefaultCover = new(() => new BitmapImage(Artwork));
    private static TextBlock Glyph(string glyph, double size = 17) => new()
    {
        Text = glyph,
        FontFamily = Symbols,
        FontSize = size,
        VerticalAlignment = VerticalAlignment.Center
    };
    private static TextBlock Single(string value, double size, bool muted = false)
    {
        var label = Label(value, size, muted);
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.ToolTip = value;
        return label;
    }

    private static Button WithIcon(Button button, string symbol, string text)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(symbol == "folder" ? new System.Windows.Shapes.Path
        {
            Width = 22,
            Height = 23,
            Data = Geometry.Parse("M 1,4 L 8,4 11,7 21,7 21,21 1,21 Z"),
            Stroke = Brushes.White,
            StrokeThickness = 1.5,
            StrokeLineJoin = PenLineJoin.Round
        } : Glyph(symbol, 19));
        content.Children.Add(new TextBlock { Text = text, Margin = new Thickness(12, 0, 0, 0) });
        button.Content = content;
        button.FontSize = 17;
        button.Margin = new Thickness(0, 0, 10, 0);
        AutomationName(button, text);
        return button;
    }

    private void RenderProjects()
    {
        var last = library.Projects.Where(p => p.LastOpened.HasValue && File.Exists(p.Path)).MaxBy(p => p.LastOpened);
        var open = WithIcon(new Button { Background = Brushes.Transparent, BorderBrush = Brushes.LightGray }, "folder", "Открыть");
        var menu = new ContextMenu();
        menu.Items.Add(Menu("Файл project.json…", () => Import(false)));
        menu.Items.Add(Menu("Папка проекта…", () => Import(true)));
        open.Click += (_, _) => { menu.PlacementTarget = open; menu.IsOpen = true; };
        HeaderActions.Children.Add(open);
        HeaderActions.Children.Add(WithIcon(ActionButton("", () => CreateProject(), true), "\uE710", compact ? "Создать" : "Создать проект"));
        var hero = new Grid { Height = compact ? 186 : 224 };
        var artwork = new ImageBrush(LoadImage(last?.BannerPath) ?? DefaultCover.Value) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right };
        hero.Children.Add(new Border { Background = artwork, CornerRadius = new CornerRadius(8) });
        var shade = new LinearGradientBrush { StartPoint = new(0, 0), EndPoint = new(1, 0) };
        shade.GradientStops.Add(new(Color.FromArgb(224, 10, 10, 12), 0));
        shade.GradientStops.Add(new(Color.FromArgb(154, 10, 10, 12), .4));
        shade.GradientStops.Add(new(Color.FromArgb(12, 10, 10, 12), .83));
        hero.Children.Add(new Border { Background = shade, CornerRadius = new CornerRadius(8), BorderThickness = new(1), BorderBrush = Brush("Line") });
        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(30, 0, 30, 0) };
        var category = Label(last == null ? "DESPAIR   /   ENGINE" : "П О С Л Е Д Н И Й    П Р О Е К Т", 12, true);
        category.FontWeight = FontWeights.SemiBold;
        body.Children.Add(category);
        var name = Single(last?.Name ?? "Новый проект", compact ? 32 : 44);
        name.FontFamily = new("Georgia");
        name.Margin = new(0, 3, 0, 4);
        body.Children.Add(name);
        body.Children.Add(Single(last == null ? "Начните с чистой сцены или примера" : $"DespaiR Engine {last.EngineVersion}", 16, true));
        var actions = new WrapPanel { Margin = new(0, 12, 0, 0) };
        if (last != null)
        {
            var button = WithIcon(AsyncButton("", () => Launch(last)), "\uE768", "Продолжить");
            button.Foreground = Brush("Graphite");
            button.Background = Brush("TextPrimary");
            button.FontWeight = FontWeights.SemiBold;
            button.Padding = new(20, 9, 20, 9);
            actions.Children.Add(button);
        }
        else
        {
            actions.Children.Add(ActionButton("Создать проект", () => CreateProject(), true));
            actions.Children.Add(ActionButton("Открыть папку", () => Import(true)));
        }
        body.Children.Add(actions);
        hero.Children.Add(body);
        PageContent.Children.Add(hero);
        var bar = new DockPanel { Margin = new(5, 20, 0, 14) };
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(controls, Dock.Right);
        bar.Children.Add(controls);
        var all = Label("Все проекты", compact ? 20 : 26);
        all.FontWeight = FontWeights.SemiBold;
        all.Margin = new(0);
        all.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(all);
        if (library.Settings.Trash.Count > 0)
        {
            var trash = ActionButton("Корзина", () => { page = "trash"; Render(); });
            trash.Padding = new(8, 2, 8, 2);
            controls.Children.Add(trash);
        }
        var search = Field("Поиск проектов", query, compact ? 150 : 285);
        search.Margin = new(0);
        search.Background = Brushes.Transparent;
        search.BorderThickness = new(0);
        search.Padding = new(31, 4, 8, 4);
        search.VerticalContentAlignment = VerticalAlignment.Center;
        var field = new Grid();
        field.Children.Add(search);
        var loupe = Glyph("\uE721");
        loupe.HorizontalAlignment = HorizontalAlignment.Left;
        loupe.Margin = new(10, 0, 0, 0);
        loupe.IsHitTestVisible = false;
        field.Children.Add(loupe);
        var hint = Label(compact ? "Поиск" : "Поиск проектов", 14, true);
        hint.VerticalAlignment = VerticalAlignment.Center;
        hint.Margin = new(40, 0, 0, 0);
        hint.IsHitTestVisible = false;
        hint.Visibility = query == "" ? Visibility.Visible : Visibility.Collapsed;
        field.Children.Add(hint);
        controls.Children.Add(new Border { BorderBrush = Brush("Line"), BorderThickness = new(1), CornerRadius = new(5), Child = field, Margin = new(0, 0, 10, 0) });
        void Toggle(string symbol, string tooltip, bool active, Action action)
        {
            var button = ActionButton("", action);
            button.Content = Glyph(symbol);
            button.ToolTip = tooltip;
            button.Background = active ? Brush("AccentDark") : Brushes.Transparent;
            button.BorderBrush = active ? Brushes.Tomato : Brush("Line");
            button.Margin = new(1, 0, 0, 0);
            button.Padding = new(10, 7, 10, 7);
            AutomationName(button, tooltip);
            controls.Children.Add(button);
        }
        Toggle("\uE8CB", library.Settings.SortByName ? "По имени. Сортировать по дате" : "По дате. Сортировать по имени", library.Settings.SortByName, () =>
        {
            library.Settings.SortByName = !library.Settings.SortByName; library.Save(); Render();
        });
        Toggle("\uECA5", "Плитки", library.Settings.Tiles, () => { library.Settings.Tiles = true; library.Save(); Render(); });
        Toggle("\uE8FD", "Список", !library.Settings.Tiles, () => { library.Settings.Tiles = false; library.Save(); Render(); });
        PageContent.Children.Add(bar);
        projectCards = library.Settings.Tiles ? new WrapPanel() : new StackPanel();
        PageContent.Children.Add(projectCards);
        search.TextChanged += (_, _) => { query = search.Text; hint.Visibility = query == "" ? Visibility.Visible : Visibility.Collapsed; DrawProjects(); };
        DrawProjects();
    }

    private void DrawProjects()
    {
        projectCards!.Children.Clear();
        var filtered = library.Projects.Where(p => p.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || p.Path.Contains(query, StringComparison.OrdinalIgnoreCase));
        var sorted = library.Settings.SortByName ? filtered.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase) :
            filtered.OrderByDescending(p => p.LastOpened).ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase);
        bool tiles = library.Settings.Tiles;
        if (!tiles && !compact && sorted.Any())
        {
            var headings = ProjectColumns();
            Put(headings, Label("Название", 14, true), 0);
            Put(headings, Label("Версия", 14, true), 1);
            Put(headings, Label("Последний запуск", 14, true), 2);
            projectCards.Children.Add(headings);
        }
        foreach (var project in sorted)
        {
            bool exists = File.Exists(project.Path);
            var view = compact || tiles ? new Grid() : ProjectColumns();
            if (compact || tiles)
            {
                view.ColumnDefinitions.Add(new ColumnDefinition());
                view.ColumnDefinitions.Add(new ColumnDefinition { Width = new(40) });
            }
            var detail = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Single(project.Name, tiles ? 18 : 20);
            title.FontWeight = FontWeights.SemiBold;
            detail.Children.Add(title);
            var folder = Path.GetDirectoryName(project.Path) ?? project.Path;
            var shortPath = folder.Length > 57 ? @"…\" + Path.GetFileName(Path.GetDirectoryName(folder)) + Path.DirectorySeparatorChar + Path.GetFileName(folder) : folder;
            var pathLabel = Single(shortPath, 14, true);
            pathLabel.ToolTip = folder;
            detail.Children.Add(pathLabel);
            var when = exists ? FriendlyTime(project) : "Папка недоступна";
            if (tiles || compact) detail.Children.Add(Single($"{project.EngineVersion}   ·   {when}", 13, true));
            else
            {
                Put(view, Label(project.EngineVersion ?? "—", 16), 1);
                var time = Label(when, 15);
                time.ToolTip = project.LastOpenedText;
                Put(view, time, 2);
            }
            var cover = new Border
            {
                Width = tiles ? 239 : compact ? 78 : 148,
                Height = tiles ? 104 : compact ? 56 : 68,
                CornerRadius = new(5),
                Margin = tiles ? new(0, 0, 0, 12) : new(0, 0, 16, 0),
                Background = new ImageBrush(LoadImage(project.CoverPath) ?? DefaultCover.Value) { Stretch = Stretch.UniformToFill, AlignmentX = AlignmentX.Right }
            };
            var summary = new DockPanel();
            if (!tiles) summary.Children.Add(cover);
            summary.Children.Add(detail);
            var launch = AsyncButton("", () => exists ? Launch(project) : Relink(project));
            launch.Content = summary;
            launch.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            launch.Padding = new(3, 6, 6, 6);
            launch.Margin = new(0);
            launch.BorderThickness = new(0);
            launch.Background = Brushes.Transparent;
            AutomationName(launch, project.Name);
            Put(view, launch, 0);
            var more = ProjectMenu(project);
            launch.ContextMenu = more.ContextMenu;
            cover.ContextMenu = more.ContextMenu;
            Put(view, more, view.ColumnDefinitions.Count - 1);
            if (tiles)
            {
                var body = new StackPanel();
                cover.Cursor = System.Windows.Input.Cursors.Hand;
                cover.MouseLeftButtonUp += (_, _) => launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                body.Children.Add(cover);
                body.Children.Add(view);
                var card = Card(body);
                card.Width = 265; card.Padding = new(12); card.Margin = new(0, 0, 14, 14);
                projectCards.Children.Add(card);
            }
            else projectCards.Children.Add(new Border { Child = view, BorderBrush = Brush("Line"), BorderThickness = new(0, 1, 0, 0), Padding = new(0, 5, 0, 5) });
        }
        if (projectCards.Children.Count == 0)
            projectCards.Children.Add(Label(query.Length == 0 ? "Здесь появятся созданные и открытые проекты." : "Совпадений нет. Измените запрос.", 15, true));
    }

    private Task Relink(HubProject project) { Import(true, project); return Task.CompletedTask; }
    private static string FriendlyTime(HubProject project)
    {
        if (project.LastOpened is not { } date) return "Ещё не запускался";
        var local = date.ToLocalTime();
        return (DateTime.Today - local.Date).Days switch { 0 => "Сегодня", 1 => "Вчера", _ => local.ToString("dd.MM.yyyy") };
    }
}
