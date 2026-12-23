using DespaiR.Core;
using System.Text.Json.Nodes;
using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private sealed class GraphTab(GraphDocument doc, string file)
    {
        public string File = file;
        public GraphDocument Document = doc;
        public readonly List<string> History = [GraphSerializer.Serialize(doc)];
        public int Index;
        public string Saved = GraphSerializer.Serialize(doc);
        public bool Editing;
        public bool Dirty => Editing || History[Index] != Saved;
        public void Commit()
        {
            var next = GraphSerializer.Serialize(Document);
            Editing = false;
            if (next == History[Index]) return;
            History.RemoveRange(Index + 1, History.Count - Index - 1);
            History.Add(next);
            if (History.Count > 100) History.RemoveAt(0);
            Index = History.Count - 1;
        }
    }

    private readonly Dictionary<string, GraphTab> tabs = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private GraphTab? active;
    private GraphDocument graph => active!.Document;
    private bool GraphDirty => tabs.Values.Any(t => t.Dirty);
    private bool CanUndo => graphPanel ? active?.Index > 0 : history.CanUndo;
    private bool CanRedo => graphPanel ? active != null && active.Index + 1 < active.History.Count : history.CanRedo;
    private string? CurrentGraph => active == null ? null : Path.GetRelativePath(Root, active.File).Replace('\\', '/');
    private string graphNote = "";
    private SceneGraphs? playingGraphs;
    private bool returnToGraph;
    private string gameMessage = "";
    private string nodeSearch = "";
    private string newVariable = "";
    private bool fitGraph;
    private V addPoint;
    private static readonly Dictionary<string, (string Title, string Group, string Help)> Catalog = new()
    {
        ["control.wasd"] = ("Движение WASD", "Управление", "Работает сразу. WASD или стрелки двигают владельца по экрану. Скорость в клетках в секунду. Выход активен при движении."),
        ["control.tap"] = ("Идти к точке", "Управление", "Tap-to-move. Щёлкните по полю левой или правой кнопкой. Новый щелчок меняет цель, WASD отменяет маршрут. Выход срабатывает при прибытии."),
        ["scene.read"] = ("Позиция", "Сцена", "Мировые координаты объекта. Пустой вход читает позицию владельца графа."),
        ["time.delta"] = ("Время шага", "Время", "Длительность шага в секундах. Умножьте на скорость для движения с постоянной скоростью."),
        ["input.axes"] = ("Ввод WASD", "Ввод", "Направление WASD или стрелок в осях сцены, состояние Shift и наличие ввода. Нулевой вектор в покое."),
        ["select.number"] = ("Выбор числа", "Логика", "Если условие верно, выдаёт A, иначе B. Например, скорость бега и ходьбы."),
        ["vector.make"] = ("Собрать XY", "Векторы", "Создаёт вектор из двух чисел."),
        ["vector.split"] = ("Разобрать XY", "Векторы", "Выдаёт компоненты X и Y вектора."),
        ["vector.add"] = ("Сумма векторов", "Векторы", "A + B. Добавьте смещение к позиции."),
        ["vector.subtract"] = ("Разность векторов", "Векторы", "A минус B. Направление от B к A с длиной пути."),
        ["vector.length"] = ("Длина вектора", "Векторы", "Длина разности двух позиций равна расстоянию между ними."),
        ["vector.normalize"] = ("Нормализовать", "Векторы", "Оставляет направление, длина становится единицей. Нулевой вектор остаётся нулевым."),
        ["vector.scale"] = ("Умножить вектор", "Векторы", "Умножает обе оси на число. Отрицательное число разворачивает направление."),
        ["vector.limit"] = ("Ограничить длину", "Векторы", "Укорачивает вектор до заданного максимума. Удобно для шага без перелёта через цель."),
        ["motion.offset"] = ("Сдвиг с коллизиями", "Действия", "Сдвигает объект на заданный вектор с учётом препятствий. По умолчанию двигает владельца."),
        ["ai.chase"] = ("Преследование", "Управление", "Выберите цель ниже. Владелец сам идёт за ней. Выход «Поймал» срабатывает при входе в радиус поимки."),
        ["event.trigger"] = ("Вход в триггер", "События", "Один раз при входе в зону. Оба объекта должны иметь коллайдеры, один из них в режиме триггера."),
        ["event.interact"] = ("Взаимодействие E", "Управление", "Назначьте этот граф предмету или NPC. Когда игрок с WASD или движением к точке рядом, клавиша E активирует ближайший объект."),
        ["inventory.give"] = ("Дать предмет", "Инвентарь", "Добавляет предмет в общий инвентарь раунда. Повторное получение не создаёт дубликат."),
        ["inventory.has"] = ("Есть предмет", "Инвентарь", "Подключите итог ко входу «Условие», чтобы проверить наличие предмета."),
        ["game.timer"] = ("Таймер", "Раунд", "Отсчёт начинается при запуске. Соедините «Время» с концом раунда или другим действием."),
        ["game.end"] = ("Конец раунда", "Раунд", "Останавливает раунд и показывает результат. Нажмите R для новой попытки."),
        ["event.start"] = ("При запуске", "События", "Один раз при старте игры."),
        ["event.ui"] = ("Кнопка «Действие»", "События", "Нажмите «Действие» во вкладке игры."),
        ["event.step"] = ("Каждый шаг", "События", "Срабатывает на каждом шаге симуляции, 60 раз в секунду."),
        ["event.named"] = ("Событие по имени", "События", "Принимает событие event.named:имя из C#."),
        ["branch"] = ("Условие", "Логика", "При истинном условии выполняется ветка «Да», иначе «Нет»."),
        ["scene.move"] = ("Сдвинуть объект", "Действия", "Прибавляет X и Y к позиции. По умолчанию действует на владельца графа."),
        ["scene.position"] = ("Задать позицию", "Действия", "Переносит объект в точку X, Y."),
        ["scene.visible"] = ("Видимость", "Действия", "Показывает или скрывает владельца графа."),
        ["message"] = ("Сообщение", "Действия", "Показывает текст или значение в игре и консоли."),
        ["invoke.action"] = ("Вызвать метод C#", "Действия", "Вызов по зарегистрированному ключу. Результат доступен после вызова."),
        ["variable.get"] = ("Прочитать", "Переменные", "Значение переменной этого объекта."),
        ["variable.set"] = ("Записать", "Переменные", "Сохраняет новое значение у владельца до остановки игры."),
        ["self"] = ("Этот объект", "Значения", "Ссылка на владельца графа."),
        ["constant.bool"] = ("Да / нет", "Значения", "Логическое значение для условия."),
        ["constant.float"] = ("Число", "Значения", "Число с дробной частью."),
        ["constant.int"] = ("Целое число", "Значения", "Целое значение."),
        ["constant.string"] = ("Текст", "Значения", "Строка для сообщения."),
        ["compare.equal"] = ("Равно", "Сравнение", "A = B"),
        ["compare.greater"] = ("Больше", "Сравнение", "A > B"),
        ["compare.less"] = ("Меньше", "Сравнение", "A < B"),
        ["logic.and"] = ("И", "Логика", "Верны оба условия."),
        ["logic.or"] = ("Или", "Логика", "Верно хотя бы одно условие."),
        ["logic.not"] = ("Не", "Логика", "Инвертирует значение."),
        ["math.add"] = ("Сложить", "Математика", "A + B"),
        ["math.subtract"] = ("Вычесть", "Математика", "A − B"),
        ["math.multiply"] = ("Умножить", "Математика", "A × B"),
        ["math.divide"] = ("Разделить", "Математика", "A / B. При делении на ноль возвращает 0.")
    };

    private static string Title(GraphNode n) => !string.IsNullOrWhiteSpace(n.Name) ? n.Name : Catalog.TryGetValue(n.Type, out var entry) ? entry.Title : n.Type;
    private static string PortName(GraphPort p) => p.Id switch
    {
        "exec" => p.Direction == GraphPortDirection.Output ? "Старт" : "Вход",
        "completed" => "Далее",
        "true" => "Да",
        "false" => "Нет",
        "item" => "Предмет",
        "speed" => "Скорость",
        "bounded" => "В пределах карты",
        "prey" => "Цель",
        "radius" => "Радиус",
        "moving" => "Движется",
        "arrived" => "Прибыл",
        "caught" => "Поймал",
        "seconds" => "Секунды",
        "elapsed" => "Время",
        "vector" => "Вектор",
        "delta" => "Сдвиг",
        "factor" => "Множитель",
        "limit" => "Максимум",
        "run" => "Shift",
        "pressed" => "Есть ввод",
        "target" => "Объект",
        "condition" => "Условие",
        "action" => "Метод",
        "value" => "Значение",
        "text" => "Текст",
        "result" => "Итог",
        "visible" => "Виден",
        _ => p.Name.ToUpperInvariant()
    };

    private void GraphChanged()
    {
        active!.Commit();
        graphValidation = graph.Validate(graphRegistry);
        graphRun = null;
        graphNote = "";
    }

    private void GraphUndo(bool undo)
    {
        if (active == null || !(undo ? CanUndo : CanRedo)) return;
        active.Index += undo ? -1 : 1;
        active.Document = GraphSerializer.Deserialize(active.History[active.Index]);
        selectedGraphNode = null;
        ResetWiring();
        GraphChanged();
    }

    private void SwitchGraph(GraphTab tab)
    {
        active?.Commit();
        active = tab;
        if ((selected == null || scene.GraphPath(selected.Value) != CurrentGraph) && scene.EntityIds.FirstOrDefault(id => scene.GraphPath(id) == CurrentGraph) is { IsValid: true } owner)
            Select(owner);
        gameView = false;
        graphPanel = true;
        selectedGraphNode = null;
        ResetWiring();
        GraphChanged();
        fitGraph = true;
    }

    private void LoadGraph(string file)
    {
        file = Path.GetFullPath(file, Root);
        var relative = Path.GetRelativePath(Root, file);
        if (Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar))
            throw new InvalidDataException("Скопируйте граф в папку проекта и откройте его оттуда.");
        if (!tabs.TryGetValue(file, out var tab))
        {
            if (!file.EndsWith(".drgraph", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Выберите .drgraph");
            tabs[file] = tab = new(GraphSerializer.Load(file), file);
        }
        SwitchGraph(tab);
    }

    private void ShowGraph(string? path = null)
    {
        try
        {
            if (path != null) LoadGraph(path);
            else if (active != null) SwitchGraph(active);
            else if (scene.EntityIds.Select(scene.GraphPath).FirstOrDefault(p => p != null) is { } first) LoadGraph(first);
            else NewGraph();
        }
        catch (Exception ex) { console = ex.Message; OpenDock(Dock.Console); }
    }

    private void NewGraph()
    {
        string file;
        int i = 0;
        do file = Path.Combine(Root, "Graphs", $"Graph{++i}.drgraph");
        while (File.Exists(file) || tabs.ContainsKey(file));
        tabs[file] = new(new(), file);
        SwitchGraph(tabs[file]);
    }

    private void SaveGraphs(string? destination = null)
    {
        active?.Commit();
        var bindings = scene.EntityIds.Select(scene.GraphPath).OfType<string>().Select(path => Path.GetFullPath(path, Root)).ToHashSet(tabs.Comparer);
        foreach (var tab in tabs.Values)
        {
            bool exists = File.Exists(tab.File);
            if (!tab.Dirty && (!exists && tab.Document.Nodes.Count == 0 && !bindings.Contains(tab.File) || exists && destination == null)) continue;
            var target = destination == null ? tab.File : Path.Combine(destination, Path.GetRelativePath(Root, tab.File));
            if (destination != null && File.Exists(target))
            {
                if (GraphSerializer.Serialize(GraphSerializer.Load(target)) == tab.History[tab.Index]) continue;
                throw new IOException($"В папке уже есть другой граф: {target}");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            GraphSerializer.Save(tab.Document, target);
            if (destination == null) tab.Saved = tab.History[tab.Index];
        }
    }

    private void RelocateGraphs(string destination)
    {
        var documents = tabs.Values.ToArray();
        tabs.Clear();
        foreach (var tab in documents)
        {
            tab.File = Path.Combine(destination, Path.GetRelativePath(Root, tab.File));
            tab.Saved = tab.History[tab.Index];
            tabs.Add(tab.File, tab);
        }
    }

    private void Attach()
    {
        if (active == null || isPlaying) return;
        if (CurrentGraph!.StartsWith("../") || Path.IsPathRooted(CurrentGraph))
        { graphNote = "Для привязки откройте граф внутри проекта."; return; }
        if (selected == null) { CreateAt(ViewCenter); graphPanel = true; }
        var id = selected!.Value;
        if (Locked(id) || scene.IsGroup(id)) { graphNote = "Выберите незаблокированный объект."; return; }
        history.SetGraph(id, CurrentGraph);
        graphNote = "Граф назначен: " + scene.GetName(id) + ". Ctrl+S сохраняет граф и сцену.";
    }

    private GraphNode AddNode(string key, V at)
    {
        var node = graph.AddNode(key);
        node.X = at.X; node.Y = at.Y;
        var values = node.Values;
        if (graphRegistry.TryGet(key, out var def))
            foreach (var p in def.Ports.Where(p => p.Direction == GraphPortDirection.Input && p.Type != GraphValueType.Exec && p.Required))
                values[p.Id] = p.Type switch
                {
                    GraphValueType.Vector2 => null,
                    GraphValueType.Float => JsonValue.Create(p.Id is "x" or "factor" or "limit" ? 1f : 0f),
                    GraphValueType.Bool => JsonValue.Create(true),
                    _ => JsonValue.Create(p.Id == "action" ? "demo.click" : "Привет!")
                };
        if (key is "control.wasd" or "control.tap" or "ai.chase")
        {
            values["speed"] = key == "ai.chase" ? 3f : 5f;
            if (key == "ai.chase")
            {
                values["radius"] = .85f;
                values.Remove("prey");
                var candidates = scene.EntityIds.Where(id => id != selected).ToArray();
                if (candidates.Length == 1) values["prey"] = candidates[0].ToString();
            }
            else values["bounded"] = false;
        }
        if (key == "event.interact") { values["radius"] = 1.7f; values["prompt"] = "Взаимодействовать"; }
        if (key.StartsWith("inventory.")) values["item"] = "Ключ";
        if (key == "game.timer") values["seconds"] = 20f;
        if (key == "game.end") values["text"] = "Раунд завершён";
        if (key.StartsWith("constant."))
            values["value"] = key switch
            {
                "constant.bool" => JsonValue.Create(true),
                "constant.string" => JsonValue.Create("Текст"),
                "constant.int" => JsonValue.Create(1),
                _ => JsonValue.Create(1f)
            };
        if (key == "event.named") values["name"] = "Start";
        if (key.StartsWith("variable.") && graph.Variables.Count != 0) AssignVariable(node, graph.Variables.Keys.First());
        selectedGraphNode = node;
        return node;
    }

    private void AssignVariable(GraphNode node, string name)
    {
        node.Values["key"] = name;
        if (node.Type == "variable.set") node.Values["value"] = graph.Variables[name]?.DeepClone();
    }

    // Insert ordinary nodes, with fresh identities. The sample's end-of-round rule
    // and pointer controls belong to the demo, not the reusable movement fragment.
    private void InsertMotion(bool npc)
    {
        using var stream = typeof(EditorGame).Assembly.GetManifestResourceStream(npc ? "Motion.Cat" : "Motion.Mouse")!;
        using var reader = new StreamReader(stream);
        var fragment = GraphSerializer.Deserialize(reader.ReadToEnd());
        foreach (var extra in new[] { "lose", "tap", "clock", "win" }) fragment.RemoveNode(extra);
        var focus = fragment.Nodes.Single(n => n.Id == (npc ? "target" : "speed"));
        if (npc)
        {
            focus.Values.Remove("target");
            var candidates = scene.EntityIds.Where(id => id != selected && !scene.IsGroup(id)).Take(2).ToArray();
            if (candidates.Length == 1) focus.Values["target"] = candidates[0].ToString();
        }
        float y = graph.Nodes.Count == 0 ? 0 : graph.Nodes.Max(n => n.Y + Height(n)) + 90;
        float x = graph.Nodes.Count == 0 ? 0 : graph.Nodes.Min(n => n.X);
        var ids = fragment.Nodes.ToDictionary(n => n.Id, _ => Guid.NewGuid().ToString("N"));
        foreach (var n in fragment.Nodes)
        {
            n.Id = ids[n.Id];
            n.X += x; n.Y += y;
            graph.Nodes.Add(n);
        }
        foreach (var edge in fragment.Connections)
            graph.Connect(ids[edge.FromNode], edge.FromPort, ids[edge.ToNode], edge.ToPort);
        selectedGraphNode = focus;
        ResetWiring();
        GraphChanged();
        fitGraph = true;
        graphNote = npc ? "Выберите цель. Выход «Да» у «Цель рядом?» свободен для вашего действия." :
            "В узле «Бег / ходьба» A задаёт скорость с Shift, B без Shift.";
    }

    private void ExampleGraph()
    {
        if (graph.Nodes.Count != 0 || graph.Variables.Count != 0) NewGraph();
        using var sample = typeof(EditorGame).Assembly.GetManifestResourceStream("DespaiR.Branch")!;
        using var reader = new StreamReader(sample);
        active!.Document = GraphSerializer.Deserialize(reader.ReadToEnd());
        active.Document.Id = Guid.NewGuid().ToString("N");
        selectedGraphNode = graph.Nodes.Single(n => n.Type == "branch");
        GraphChanged();
        fitGraph = true;
        if (selected is not { } id || scene.GraphPath(id) == null) Attach();
        graphNote = "Нажмите «Играть», затем «Действие». Измените флажок слева для другой ветки.";
    }

    private bool PreparePlay(Scene copy)
    {
        try
        {
            if (graphPanel && active != null && graph.Nodes.Count > 0 && !copy.EntityIds.Any(id => copy.GraphPath(id) == CurrentGraph))
            {
                if (selected is { } id) copy.SetGraph(id, CurrentGraph);
                else { graphNote = "Сначала нажмите «+ Объект с графом» слева."; return false; }
            }
            gameMessage = "";
            playingGraphs = new SceneGraphs(copy, graphRegistry, path =>
            {
                var file = Path.GetFullPath(path, Root);
                return tabs.TryGetValue(file, out var tab) ? tab.Document : GraphSerializer.Load(file);
            }, text => console = gameMessage = text, PlayStep);
            playingGraphs.Executed += (id, result) =>
            {
                if (copy.GraphPath(id) == CurrentGraph) graphRun = result;
                if (!result.Success) console = gameMessage = result.Diagnostics[0].Message;
            };
            return true;
        }
        catch (Exception ex) { graphNote = console = ex.Message; OpenDock(Dock.Console); return false; }
    }
}
