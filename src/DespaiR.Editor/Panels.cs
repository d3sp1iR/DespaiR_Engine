using DespaiR.Core;
using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private void EmptyHint()
    {
        if (viewMax.Y - viewMin.Y < 185 || viewMax.X - viewMin.X < 396) return;
        bool roomy = viewMax.Y - viewMin.Y > 280 && viewMax.X - viewMin.X > 500;
        var size = roomy ? new V(480, 260) : new V(380, 180);
        var pos = ViewCenter - size / 2;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10);
        PanelAt("##start", pos, size, Surface, false);
        ImGui.PopStyleVar();
        var d = ImGui.GetWindowDrawList();
        d.AddRect(pos + V.One, pos + size - V.One, Ink(Edge), 10);
        V p = pos + new V(size.X / 2, roomy ? 44 : 26);
        V a = new(18, -10), b = new(-18, -10), c = new(0, 20);
        d.AddQuad(p, p + a, p + a + b, p + b, Ink(Accent), 1.5f);
        d.AddQuad(p, p + b, p + b + c, p + c, Ink(Accent), 1.5f);
        d.AddQuad(p, p + c, p + c + a, p + a, Ink(Accent), 1.5f);
        void Center(string label, int color, float y)
        {
            ImGui.SetCursorPos(new((size.X - ImGui.CalcTextSize(label).X) / 2, y));
            ImGui.TextColored(Rgb(color), label);
        }
        ImGui.PushFont(ui.Heading);
        Center(T("В сцене пока пусто", "Empty scene"), Light, roomy ? 84 : 52);
        ImGui.PopFont();
        Center(T("Создайте объект или перетащите PNG в сцену", "Create an object or drop a PNG onto the scene"), Muted, roomy ? 129 : 79);
        ImGui.SetCursorPos(new((size.X - 347) / 2, roomy ? 170 : 105));
        if (ActionButton(T("Создать объект", "Create object"), true, null, 170)) CreateAt(ViewCenter);
        ImGui.SameLine();
        if (ActionButton(T("Импортировать", "Import PNG"), false, null, 170)) PathDialog(FileAction.Import);
        ImGui.SetCursorPos(new((size.X - 170) / 2, roomy ? 216 : 140));
        ImGui.PushStyleColor(ImGuiCol.Button, System.Numerics.Vector4.Zero);
        if (ActionButton(T("Открыть пример", "Open example"), false, null, 170)) Example();
        ImGui.PopStyleColor();
        ImGui.End();
    }

    private void Example()
    {
        var count = history.UndoCount;
        var mid = Round(MapCenter);
        var tiles = new List<(int, int, TileType)>();
        for (int y = -3; y <= 3; y++)
            for (int x = -3; x <= 3; x++)
                if (x * x + y * y <= 12)
                    tiles.Add(((int)mid.X + x, (int)mid.Y + y, (x, y) is (-2, 1) or (1, -3) or (-2, -1) or (3, 0) or (2, -2) ? TileType.Tree : TileType.Grass));
        history.PaintStroke(tiles);
        var id = history.CreateEntity(mid);
        history.RenameEntity(id, T("Игрок", "Player"));
        history.GroupSince(count);
        FocusScene();
        Select(id);
    }

    private void Hierarchy()
    {
        Tab(T("Иерархия", "Hierarchy"), true, () => { });
        ImGui.SameLine(left - 48);
        ImGui.BeginDisabled(isPlaying);
        if (ActionButton("+", false, T("Создать объект", "Create object"))) CreateAt(ViewCenter);
        ImGui.EndDisabled();
        ImGui.SetNextItemWidth(-1);
        ImGui.InputTextWithHint("##objects", T("Поиск объектов", "Search objects"), ref search, 120);
        ImGui.Spacing();
        if (ImGui.Selectable("  " + SceneName + "###root", selected is null, 0, new(0, 23))) Select(null);
        ImGui.Indent(12);
        foreach (var id in scene.EntityIds.Order())
        {
            var name = scene.GetName(id);
            if (!name.Contains(search, StringComparison.OrdinalIgnoreCase)) continue;
            ImGui.PushID(id.ToString());
            var a = scene.Appearance(id);
            var p = ImGui.GetCursorScreenPos();
            if (ImGui.Selectable("##row", selection.Contains(id), ImGuiSelectableFlags.AllowDoubleClick, new(0, 24)))
            {
                SelectFromClick(id);
                if (ImGui.IsMouseDoubleClicked(0)) FocusScene();
            }
            var d = ImGui.GetWindowDrawList();
            d.AddRect(p + new V(4, 6), p + new V(16, 18), Ink(a.Locked ? Accent : Muted), 2);
            d.AddText(p + new V(24, 5), Ink(a.Hidden ? Muted : Light), name);
            if (ImGui.BeginPopupContextItem("##actions"))
            {
                if (!selection.Contains(id)) Select(id);
                if (ImGui.MenuItem(T("Показать", "Focus"), "F")) FocusScene();
                if (ImGui.MenuItem(T("Переименовать", "Rename"), "F2", false, CanEdit)) rename = true;
                if (ImGui.MenuItem(T("Дублировать", "Duplicate"), "Ctrl+D", false, CanEdit)) Duplicate();
                if (ImGui.MenuItem(T("Удалить", "Delete"), "Del", false, CanEdit)) DeleteSelected();
                ImGui.EndPopup();
            }
            ImGui.PopID();
        }
        ImGui.Unindent(12);
        if (scene.EntityCount == 0) ImGui.TextDisabled(T("    Нет объектов", "    No objects"));
    }

    private int editStart;
    private void Numeric(string label, float value, float speed, Action<float> apply)
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextDisabled(label);
        ImGui.SameLine(105);
        ImGui.SetNextItemWidth(-1);
        bool changed = ImGui.DragFloat("##" + label, ref value, speed, 0, 0, "%.2f");
        if (!graphPanel && ImGui.IsItemActivated()) editStart = history.UndoCount;
        if (changed && float.IsFinite(value)) apply(value);
        if (!graphPanel && ImGui.IsItemDeactivatedAfterEdit() && editStart <= history.UndoCount) history.GroupSince(editStart);
    }

    private void Inspector()
    {
        Tab(T("Инспектор", "Inspector"), true, () => { });
        ImGui.Separator();
        if (graphPanel) { GraphInspector(); return; }
        ImGui.BeginDisabled(isPlaying);
        if (selected is not { } id)
        {
            ImGui.TextDisabled(T("Параметры сцены", "Scene settings"));
            ImGui.TextUnformatted(SceneName);
            ImGui.Spacing();
            ImGui.SeparatorText(T("Представление", "View"));
            ImGui.TextDisabled(T("Проекция", "Projection"));
            if (ActionButton("2D", scene.Orthogonal)) Projection(true);
            ImGui.SameLine();
            if (ActionButton(T("Изометрия", "Isometric"), !scene.Orthogonal)) Projection(false);
            ImGui.Checkbox(T("Показать сетку", "Show grid"), ref gridVisible);
            ImGui.Checkbox(T("Привязка", "Snapping"), ref snap);
            ImGui.Separator();
            ImGui.TextDisabled($"{T("Карта", "Map")}     {scene.TileMap.Width} x {scene.TileMap.Height}");
            ImGui.Spacing();
            ImGui.TextWrapped(T("Выберите объект в сцене или в иерархии, чтобы изменить его свойства.", "Select an object to edit its properties."));
        }
        else
        {
            ImGui.PushID(id.ToString());
            if (selection.Count > 1) ImGui.TextDisabled($"{T("Выбрано", "Selected")}: {selection.Count}  /  #{id}");
            if (nameTarget != id) { pendingName = scene.GetName(id); nameTarget = id; }
            var a = scene.Appearance(id);
            ImGui.BeginDisabled(a.Locked);
            if (rename) { ImGui.SetKeyboardFocusHere(); rename = false; }
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputText("##name", ref pendingName, 256, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll)
                || ImGui.IsItemDeactivatedAfterEdit())
            {
                if (!string.IsNullOrWhiteSpace(pendingName)) history.RenameEntity(id, scene.GetUniqueName(pendingName, id));
                nameTarget = null;
            }
            ImGui.EndDisabled();
            bool visible = !a.Hidden, locked = a.Locked;
            if (ImGui.Checkbox(T("Виден", "Visible"), ref visible)) history.SetAppearance(id, a with { Hidden = !visible });
            ImGui.SameLine();
            if (ImGui.Checkbox(T("Блокировка", "Locked"), ref locked)) history.SetAppearance(id, a with { Locked = locked });
            ImGui.BeginDisabled(a.Locked);
            if (ImGui.CollapsingHeader(T("Трансформация", "Transform"), ImGuiTreeNodeFlags.DefaultOpen))
            {
                var p = scene.GetPositionValue(id);
                if (ActionButton("Сброс##transform", false, "Обнулить позицию, поворот и масштаб"))
                {
                    int start = history.UndoCount;
                    history.MoveEntity(id, V.Zero);
                    history.SetAppearance(id, a with { Rotation = 0, Scale = 1 });
                    history.GroupSince(start);
                }
                Numeric("X", p.X, .05f, x => history.MoveEntity(id, new(x, p.Y)));
                Numeric("Y", p.Y, .05f, y => history.MoveEntity(id, new(p.X, y)));
                Numeric(T("Поворот", "Rotation"), a.Rotation, 1, r => history.SetAppearance(id, a with { Rotation = r }));
                Numeric(T("Масштаб", "Scale"), a.Scale, .01f, s => history.SetAppearance(id, a with { Scale = Math.Clamp(s, .01f, 50) }));
            }
            if (ImGui.CollapsingHeader(T("Спрайт", "Sprite"), ImGuiTreeNodeFlags.DefaultOpen))
            {
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo("##asset", Path.GetFileName(a.Image) ?? T("Без спрайта", "No sprite")))
                {
                    if (ImGui.Selectable(T("Без спрайта", "No sprite"))) history.SetAppearance(id, a with { Image = null, Animation = null });
                    foreach (var path in assets)
                        if (ImGui.Selectable(path, a.Image == path)) history.SetAppearance(id, a with { Image = path, Scale = FitScale(path), Animation = ReadAnimation(path) });
                    ImGui.EndCombo();
                }
                if (a.Image != null && Texture(a.Image) is null) ImGui.TextColored(Rgb(Accent), T("Файл недоступен", "File unavailable"));
                if (Texture(a.Image) is { } texture)
                {
                    ImGui.Image(texture.Id, texture.Size * (44 / Math.Max(texture.Size.X, texture.Size.Y)));
                    ImGui.SameLine();
                    ImGui.TextDisabled($"{texture.Size.X} x {texture.Size.Y} px");
                }
                Numeric("Слой", a.Layer, .2f, n => history.SetAppearance(id, a with { Layer = (int)n }));
                if (ActionButton(T("Импорт", "Import"), false, "PNG / Aseprite")) PathDialog(FileAction.Import, id);
                ImGui.SameLine();
                if (ActionButton("Пресеты")) ImGui.OpenPopup("##pickPreset");
                if (ImGui.BeginPopup("##pickPreset"))
                {
                    foreach (var preset in Presets) if (ImGui.MenuItem(preset.Name)) AddPreset(preset.File, ViewCenter, id);
                    ImGui.EndPopup();
                }
            }
            if (a.Image != null && ImGui.CollapsingHeader("Анимация", ImGuiTreeNodeFlags.DefaultOpen))
            {
                if (a.Animation is { } animation) ImGui.TextDisabled($"Кадров   {animation.Frames.Length}    /    Бег от {animation.RunThreshold:0.0}");
                if (ActionButton("Настроить анимации")) StartAnimationEditor(id);
                if (a.Animation != null)
                {
                    ImGui.SameLine();
                    if (ActionButton("x##anim", false, "Снять анимацию")) history.SetAppearance(id, a with { Animation = null });
                }
            }
            if (ActionButton("+ Поведение", false, "Добавить готовый блок в граф объекта")) ImGui.OpenPopup("##behavior");
            if (ImGui.BeginPopup("##behavior"))
            {
                foreach (string type in new[] { "control.wasd", "control.tap", "ai.chase", "event.interact", "event.trigger", "game.timer" })
                {
                    if (!ImGui.MenuItem(Catalog[type].Title)) continue;
                    try
                    {
                        if (scene.GraphPath(id) is { } file) LoadGraph(file);
                        else { NewGraph(); Attach(); }
                        selectedGraphNode = graph.Nodes.FirstOrDefault(n => n.Type == type);
                        if (selectedGraphNode == null)
                        {
                            addPoint = graph.Nodes.Count == 0 ? V.Zero : new(graph.Nodes.Min(n => n.X), graph.Nodes.Max(n => n.Y + Height(n)) + 42);
                            InsertNode(type);
                        }
                        fitGraph = true;
                        graphNote = Catalog[type].Help;
                    }
                    catch (Exception ex) { console = ex.Message; OpenDock(Dock.Console); }
                }
                ImGui.EndPopup();
            }
            if (a.Collider is { } collider && ImGui.CollapsingHeader("Коллайдер 2D", ImGuiTreeNodeFlags.DefaultOpen))
            {
                ColliderInspector(id, a, collider);
            }
            if (a.Collider == null && ActionButton("+ Коллайдер 2D")) history.SetAppearance(id, a with { Collider = new() });
            if (ImGui.CollapsingHeader("DespaiR Graph", ImGuiTreeNodeFlags.DefaultOpen))
            {

                if (scene.GraphPath(id) is { } script)
                {
                    if (ActionButton(Path.GetFileName(script))) ShowGraph(script);
                    ImGui.SameLine();
                    if (ActionButton("x", false, "Отвязать граф")) history.SetGraph(id, null);
                }
                else
                {
                    if (ActionButton("+ Создать граф")) { NewGraph(); Attach(); }
                    ImGui.SameLine();
                    if (ActionButton("Выбрать")) { ShowGraph(); PathDialog(FileAction.Graph); }
                }
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo("##graphPicker", "Назначить граф из проекта"))
                {
                    var dir = Path.Combine(Root, "Graphs");
                    if (Directory.Exists(dir))
                        foreach (var file in Directory.EnumerateFiles(dir, "*.drgraph"))
                            if (ImGui.Selectable(Path.GetFileName(file))) history.SetGraph(id, "Graphs/" + Path.GetFileName(file));
                    ImGui.EndCombo();
                }
            }
            ImGui.Separator();
            if (ActionButton(T("Дублировать", "Duplicate"))) Duplicate();
            ImGui.SameLine();
            if (ActionButton(T("Удалить", "Delete"))) DeleteSelected();
            ImGui.EndDisabled();
            ImGui.PopID();
        }
        ImGui.EndDisabled();
    }

    private void Projection(bool flat)
    {
        var center = Cell(ViewCenter);
        history.SetProjection(flat);
        camera.Pan(ViewCenter - Screen(center));
    }

    private void DrawDock()
    {
        foreach (var value in Enum.GetValues<Dock>())
        {
            if (value != Dock.Resources) ImGui.SameLine();
            Tab(value switch
            {
                Dock.Resources => T("Ресурсы", "Assets"),
                Dock.Presets => T("Пресеты", "Presets"),
                Dock.Console => T("Консоль", "Console"),
                Dock.History => T("История", "History"),
                _ => T("Палитра", "Palette")
            }, dock == value, () => OpenDock(value));
        }
        ImGui.SameLine(Math.Max(493, viewMax.X - 50));
        if (ImGui.Button(collapsed ? "+" : "-")) collapsed = !collapsed;
        if (collapsed) return;
        ImGui.Separator();
        if (dock == Dock.Console)
        {
            ImGui.TextUnformatted(console);
            if (graphPanel) Diagnostics();
            if (launchError != null) ImGui.TextUnformatted(launchError);
        }
        if (dock == Dock.History)
        {
            if (graphPanel && active != null) { ImGui.TextDisabled($"Graph    Undo  {active.Index}      Redo  {active.History.Count - active.Index - 1}"); return; }
            ImGui.TextDisabled($"Undo  {history.UndoCount}      Redo  {history.RedoCount}");
            foreach (var step in history.Steps.Reverse()) ImGui.TextUnformatted(step);
        }
        ImGui.BeginDisabled(isPlaying);
        if (dock == Dock.Palette)
        {
            foreach (var value in Enum.GetValues<TileType>())
            {
                if (value != TileType.Empty) ImGui.SameLine();
                if (ActionButton(value switch
                {
                    TileType.Empty => T("Ластик", "Erase"),
                    TileType.Grass => T("Трава", "Grass"),
                    TileType.Tree => T("Дерево", "Tree"),
                    _ => T("Герой", "Hero")
                }, tool == EditorTool.Tiles && selectedTile == value))
                { selectedTile = value; SetTool(EditorTool.Tiles); graphPanel = gameView = false; }
            }
        }
        if (dock == Dock.Presets) DrawPresets();
        if (dock == Dock.Resources) { if (graphPanel) QuickNodes(); else DrawAssets(); }
        ImGui.EndDisabled();
    }
}
