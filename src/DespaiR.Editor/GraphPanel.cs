using DespaiR.Core;
using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private float graphZoom = 1;
    private V pan, grabOffset;
    private GraphNode? grabbed;
    private (GraphNode Node, GraphPort Port)? wire;
    private V wireOrigin;
    private bool openLibrary;
    private GraphPort? MatchPort(string type)
    {
        if (wire is not { } origin || !graphRegistry.TryGet(type, out var def)) return null;
        var source = GraphNodeRegistry.EffectivePort(graph, origin.Node, origin.Port);
        return def.Ports.FirstOrDefault(p => p.Direction != source.Direction && GraphNodeRegistry.Compatible(source.Type, p.Type));
    }

    private void InsertNode(string type)
    {
        var initial = addPoint;
        bool reposition = false;
        for (int attempt = 0; attempt <= graph.Nodes.Count && graph.Nodes.Any(n => Math.Abs(n.X - addPoint.X) < NodeWidth + 18 && addPoint.Y < n.Y + Height(n) + 12 && n.Y < addPoint.Y + 168); attempt++)
        {
            reposition = true;
            addPoint.Y += 182;
            if (addPoint.Y > initial.Y + 365) addPoint = new(addPoint.X + NodeWidth + 74, initial.Y);
        }
        if (reposition) fitGraph = true;
        bool first = graph.Nodes.Count == 0;
        var match = MatchPort(type);
        var node = AddNode(type, addPoint);
        if (match != null) FinishWire(node, match);
        GraphChanged();
        if (first && graphRegistry.TryGet(type, out var def) && def.EveryStep && selected is { } id && scene.GraphPath(id) == null) Attach();
        wire = null;
    }

    private void QuickNodes()
    {
        ImGui.TextDisabled("Быстрый доступ   /   Для связи протяните линию от порта или нажмите на два порта по очереди.");
        int index = 0;
        foreach (var key in new[] { "event.step", "branch", "scene.read", "vector.subtract", "vector.length", "compare.less", "motion.offset", "time.delta", "input.axes", "select.number", "variable.get", "math.multiply" })
        {
            if (index++ > 0 && ImGui.GetItemRectMax().X + 162 < viewMax.X) ImGui.SameLine();
            if (ActionButton(Catalog[key].Title, false, Catalog[key].Help))
            {
                addPoint = ToCanvas(ViewCenter) - new V(90, 50);
                InsertNode(key);
            }
        }
        ImGui.TextDisabled("Треугольники задают порядок действий. Круги передают значения. ПКМ по порту удаляет его связи.");
    }
    private void ResetWiring() { wire = null; grabbed = null; boxOrigin = null; previousMarks = []; }
    private V ToCanvas(V point) => (point - viewMin - pan) / graphZoom;
    private V OnScreen(V point) => viewMin + pan + point * graphZoom;
    private const float NodeWidth = 200;
    private GraphPort[] Ports(GraphNode node, GraphPortDirection direction) =>
        graphRegistry.TryGet(node.Type, out var def) ? def.Ports.Where(p => p.Direction == direction).ToArray() : [];
    private float Height(GraphNode node) => 52 + 32 * Math.Max(1, Math.Max(Ports(node, GraphPortDirection.Input).Length, Ports(node, GraphPortDirection.Output).Length));
    private V Socket(GraphNode n, GraphPort p) => new(n.X + (p.Direction == GraphPortDirection.Output ? NodeWidth : 0),
        n.Y + 54 + 32 * Array.IndexOf(Ports(n, p.Direction), p));
    private static int Tint(GraphValueType type) => type switch
    {
        GraphValueType.Exec => Light,
        GraphValueType.Bool => 0x77C5F4,
        GraphValueType.String => 0xE2A3DD,
        GraphValueType.EntityRef => 0xBFA3F3,
        GraphValueType.Vector2 => 0xF4BF61,
        GraphValueType.Any => 0xF5C071,
        _ => Green
    };
    private void FrameNodes()
    {
        fitGraph = false;
        if (graph.Nodes.Count == 0) { pan = new(32, 32); graphZoom = 1; return; }
        V min = new(graph.Nodes.Min(n => n.X), graph.Nodes.Min(n => n.Y));
        V max = new(graph.Nodes.Max(n => n.X + NodeWidth), graph.Nodes.Max(n => n.Y + Height(n)));
        var fit = (viewMax - viewMin - new V(65, 70)) / (max - min);
        graphZoom = Math.Clamp(Math.Min(fit.X, fit.Y), .45f, 1.15f);
        pan = (viewMax - viewMin - (max + min) * graphZoom) / 2 - new V(0, 12);
    }

    private void GraphTools()
    {
        if (active == null) return;
        ImGui.BeginDisabled(isPlaying);
        if (ActionButton("+ Добавить узел", true)) { addPoint = ToCanvas(ViewCenter) - new V(100, 50); openLibrary = true; }
        ImGui.SameLine();
        if (ActionButton("Проверить"))
        {
            graphValidation = graph.Validate(graphRegistry);
            graphNote = graphValidation.IsValid ? "Связи корректны" : graphValidation.Diagnostics[0].Message;
            if (!graphValidation.IsValid) OpenDock(Dock.Console);
        }
        ImGui.SameLine();
        if (ActionButton("Играть", false, "Проверить граф на игровой копии сцены")) StartPlay();
        ImGui.SameLine();
        if (ActionButton("Файл")) ImGui.OpenPopup("##graphfile");
        if (ImGui.BeginPopup("##graphfile"))
        {
            if (ImGui.MenuItem("Новый граф")) NewGraph();
            if (ImGui.MenuItem("Открыть…", "Ctrl+O")) PathDialog(FileAction.Graph);
            if (ImGui.MenuItem("Сохранить граф и сцену", "Ctrl+S")) Save();
            if (ImGui.MenuItem("Пример с условием")) ExampleGraph();
            ImGui.Separator();
            foreach (var tab in tabs.Values.ToArray())
                if (ImGui.MenuItem(Path.GetFileName(tab.File) + (tab.Dirty ? " *" : "") + "##" + tab.File)) SwitchGraph(tab);
            ImGui.EndPopup();
        }
        ImGui.EndDisabled();
        ImGui.SameLine();
        if (ActionButton($"{graphZoom:P0}", false, "Показать весь граф  F")) fitGraph = true;
        if (openLibrary) { nodeSearch = ""; ImGui.OpenPopup("##catalog"); openLibrary = false; }
        if (ImGui.BeginPopup("##catalog"))
        {
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth(290);
            ImGui.InputTextWithHint("##findNode", "Поиск по названию или разделу", ref nodeSearch, 80);
            ImGui.BeginChild("##list", new(300, Math.Min(380, viewportSize.Y * .52f)));
            foreach (var group in Catalog.Where(p => (wire == null || MatchPort(p.Key) != null) && (p.Value.Title + " " + p.Value.Group + " " + p.Key + " " + p.Value.Help).Contains(nodeSearch, StringComparison.OrdinalIgnoreCase)).GroupBy(p => p.Value.Group))
            {
                ImGui.SeparatorText(group.Key);
                foreach (var (type, item) in group)
                {
                    if (ImGui.Selectable(item.Title, false, 0, new(0, 21)))
                    {
                        InsertNode(type);
                        ImGui.CloseCurrentPopup();
                    }
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip(item.Help);
                }
            }
            ImGui.EndChild();
            ImGui.EndPopup();
        }
    }

    private void DeleteNode()
    {
        if (selectedGraphNode == null || isPlaying) return;
        foreach (var n in marked) graph.RemoveNode(n.Id);
        selectedGraphNode = null;
        ResetWiring();
        GraphChanged();
    }

    private void FinishWire(GraphNode node, GraphPort port)
    {
        var (other, socket) = wire!.Value;
        wire = null;
        if (socket.Direction == port.Direction) { graphNote = "Нужны выход и вход. Попробуйте порт с другой стороны узла."; return; }
        var link = port.Direction == GraphPortDirection.Input ? new GraphConnection(other.Id, socket.Id, node.Id, port.Id)
            : new GraphConnection(node.Id, port.Id, other.Id, socket.Id);
        var issue = graphRegistry.TryConnect(graph, link);
        if (issue != null) graphNote = issue.Message;
        else GraphChanged();
    }

    private void CanvasInput()
    {
        var io = ImGui.GetIO();
        var mouse = io.MousePos;
        var pos = ToCanvas(mouse);
        if (!IsActive) { ResetWiring(); return; }
        if (ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup)) return;
        if (boxOrigin != null) { BoxSelection(pos); return; }
        if (grabbed is { } node)
        {
            if (ImGui.IsMouseDown(0))
            {
                if (ImGui.IsMouseDragging(0))
                {
                    var distance = pos - grabOffset - new V(node.X, node.Y);
                    foreach (var n in marked) { n.X += distance.X; n.Y += distance.Y; }
                }
                return;
            }
            else { grabbed = null; GraphChanged(); }
        }
        if (!ImGui.IsWindowHovered()) { if (ImGui.IsMouseReleased(0)) wire = null; return; }
        if (ImGui.IsMouseDown(ImGuiMouseButton.Middle) || ImGui.IsMouseDown(0) && ImGui.IsKeyDown(ImGuiKey.Space))
        { pan += io.MouseDelta; return; }
        if (io.MouseWheel != 0)
        {
            graphZoom = Math.Clamp(graphZoom * MathF.Pow(1.12f, io.MouseWheel), .4f, 1.8f);
            pan = mouse - viewMin - pos * graphZoom;
        }
        if (isPlaying) return;
        bool click = ImGui.IsMouseClicked(0), rightClick = ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        bool release = wire != null && ImGui.IsMouseReleased(0) && V.Distance(wireOrigin, mouse) > 5;
        foreach (var n in graph.Nodes.AsEnumerable().Reverse())
        {
            if (graphRegistry.TryGet(n.Type, out var def))
                foreach (var p in def.Ports)
                {
                    if (V.Distance(OnScreen(Socket(n, p)), mouse) > 11) continue;
                    ImGui.SetTooltip($"{PortName(p)}  /  {p.Type}\nЛКМ — соединить   ПКМ — отсоединить");
                    if (rightClick)
                    {
                        graph.Connections.RemoveAll(c => p.Direction == GraphPortDirection.Output ?
                            c.FromNode == n.Id && c.FromPort == p.Id : c.ToNode == n.Id && c.ToPort == p.Id);
                        wire = null;
                        GraphChanged();
                    }
                    else if (wire != null && (release || click)) FinishWire(n, p);
                    else if (click) { wire = (n, p); wireOrigin = mouse; graphNote = "Выберите подсвеченный порт. Esc — отменить."; }
                    return;
                }
            var rel = pos - new V(n.X, n.Y);
            if (rel.X < 0 || rel.X > NodeWidth || rel.Y < 0 || rel.Y > Height(n)) continue;
            if (click || rightClick)
            {
                wire = null; graphNote = "";
                if (click && (io.KeyCtrl || io.KeyShift))
                {
                    if (!marked.Add(n)) { marked.Remove(n); primaryNode = marked.LastOrDefault(); return; }
                }
                else if (!marked.Contains(n)) marked.Clear();
                marked.Add(n);
                primaryNode = n;
            }
            if (click) { grabbed = n; grabOffset = rel; }
            if (rightClick) ImGui.OpenPopup("##nodeActions");
            if (release) wire = null;
            return;
        }
        if (release) { addPoint = pos; openLibrary = true; return; }
        if (click || rightClick)
        {
            wire = null; graphNote = "";
            if (click)
            {
                boxOrigin = pos;
                previousMarks = io.KeyCtrl || io.KeyShift ? marked.ToArray() : [];
                SelectNodes(previousMarks);
            }
            else selectedGraphNode = null;
        }
        if (rightClick) { addPoint = pos; openLibrary = true; }
    }

    private void DrawGraph()
    {
        if (active == null) return;
        PanelAt("##graph", viewMin, viewMax - viewMin, Field, false);
        if (fitGraph) FrameNodes();
        var draw = ImGui.GetWindowDrawList();
        float spacing = graphZoom * 26;
        for (float x = viewMin.X + pan.X % spacing; x < viewMax.X; x += spacing)
            for (float y = viewMin.Y + pan.Y % spacing; y < viewMax.Y; y += spacing)
                draw.AddRectFilled(new(x, y), new(x + 1.6f, y + 1.6f), Ink(0x333A41));
        CanvasInput();
        if (ImGui.BeginPopup("##nodeActions"))
        {
            if (ImGui.MenuItem("Копировать", "Ctrl+C")) CopyNodes();
            if (ImGui.MenuItem("Дублировать", "Ctrl+D")) DuplicateNode();
            if (ImGui.MenuItem("Удалить", "Del")) DeleteNode();
            ImGui.EndPopup();
        }
        void Curve(V a, V b, int color)
        {
            V handle = new(Math.Max(40, MathF.Abs(b.X - a.X) * .48f), 0);
            draw.AddBezierCubic(a, a + handle, b - handle, b, Ink(color), 2.2f);
        }
        foreach (var c in graph.Connections)
        {
            var a = graph.Nodes.FirstOrDefault(n => n.Id == c.FromNode);
            var b = graph.Nodes.FirstOrDefault(n => n.Id == c.ToNode);
            if (a == null || b == null || graphRegistry.Port(a, c.FromPort, GraphPortDirection.Output) is not { } start ||
                graphRegistry.Port(b, c.ToPort, GraphPortDirection.Input) is not { } end) continue;
            Curve(OnScreen(Socket(a, start)), OnScreen(Socket(b, end)), Tint(GraphNodeRegistry.EffectivePort(graph, a, start).Type));
        }
        if (wire is { } w)
        {
            var point = OnScreen(Socket(w.Node, w.Port));
            var cursor = ImGui.GetIO().MousePos;
            if (w.Port.Direction == GraphPortDirection.Input) Curve(cursor, point, Tint(w.Port.Type));
            else Curve(point, cursor, Tint(w.Port.Type));
        }
        foreach (var n in graph.Nodes)
        {
            V pos = OnScreen(new(n.X, n.Y)), size = new V(NodeWidth, Height(n)) * graphZoom;
            if (pos.X > viewMax.X || pos.Y > viewMax.Y || pos.X + size.X < viewMin.X || pos.Y + size.Y < viewMin.Y) continue;
            bool error = graphValidation.Diagnostics.Any(d => d.NodeId == n.Id);
            int header = n.Type.StartsWith("control.") ? 0x245B63 : n.Type == "ai.chase" ? 0x85432E : n.Type.StartsWith("game.") ? 0x63446F : n.Type.StartsWith("event.") ? 0x73383B : n.Type == "branch" ? 0x503B4A :
                n.Type.StartsWith("scene.") || n.Type is "message" or "invoke.action" ? 0x315644 : 0x26485F;
            draw.AddRectFilled(pos, pos + size, Ink(Surface), 6);
            draw.AddRectFilled(pos, pos + new V(size.X, 33 * graphZoom), Ink(header), 6);
            draw.AddRect(pos, pos + size, Ink(error || marked.Contains(n) ? Accent : graphRun?.Trace.Contains(n.Id) == true ? Green : 0x48515B), 6, 0, error || marked.Contains(n) ? 2 : 1);
            draw.PushClipRect(pos, pos + size, true);
            void Label(V at, string text, int color) => draw.AddText(ImGui.GetFont(), 15 * graphZoom, at, Ink(color), text);
            Label(pos + new V(12, 9) * graphZoom, Title(n), Light);
            if (n.Type.StartsWith("constant.") || n.Type == "variable.get")
                Label(pos + new V(10, 47) * graphZoom, n.Values.GetValueOrDefault(n.Type == "variable.get" ? "key" : "value")?.ToString() ?? "?", Muted);
            draw.PopClipRect();
            if (!graphRegistry.TryGet(n.Type, out var def)) continue;
            foreach (var p in def.Ports)
            {
                var point = OnScreen(Socket(n, p));
                bool output = p.Direction == GraphPortDirection.Output;
                var effective = GraphNodeRegistry.EffectivePort(graph, n, p);
                bool compatible = wire is not { } from || (from.Node != n && from.Port.Direction != p.Direction &&
                    GraphNodeRegistry.Compatible(GraphNodeRegistry.EffectivePort(graph, from.Node, from.Port).Type, effective.Type));
                int tint = compatible ? Tint(effective.Type) : 0x555962;
                if (wire != null && compatible) draw.AddCircle(point, 10, Ink(tint), 20, 1.5f);
                if (p.Type == GraphValueType.Exec) draw.AddTriangleFilled(point + new V(-4, -6), point + new V(7, 0), point + new V(-4, 6), Ink(tint));
                else draw.AddCircleFilled(point, 5, Ink(tint));
                string name = PortName(p);
                if (n.Type == "variable.get") name = "";
                if (n.Type == "event.ui") name = "Нажатие";
                if (n.Type.StartsWith("constant.")) name = "";
                if (!output && def.EveryStep && !graph.Connections.Any(c => c.ToNode == n.Id && c.ToPort == p.Id))
                {
                    if (p.Id == "prey")
                    {
                        name = EntityLabel(n, p);
                        if (name.Length > 10) name = name[..8] + "...";
                    }
                    else if (p.Id == "bounded") name = n.Values.GetValueOrDefault(p.Id)?.GetValueKind() == System.Text.Json.JsonValueKind.True ? "Карта" : "Свободно";
                    else name += "  " + n.Values.GetValueOrDefault(p.Id);
                }
                if (!output && !def.EveryStep && !graph.Connections.Any(c => c.ToNode == n.Id && c.ToPort == p.Id))
                {
                    if (p.Type == GraphValueType.EntityRef) name = EntityLabel(n, p);
                    else if (p.Type == GraphValueType.Float && n.Values.TryGetValue(p.Id, out var v)) name += "  " + v;
                    if (p.Id == "bounded") name = "Границы карты";
                    if (name.Length > 15) name = name[..12] + "...";
                }
                Label(point + new V(output ? -13 - ImGui.CalcTextSize(name).X : 13, -7) * graphZoom, name, Light);
            }
        }
        if (graph.Nodes.Count == 0 && !isPlaying)
        {
            float x = (viewMax.X - viewMin.X) / 2;
            float y = Math.Max(10, (viewMax.Y - viewMin.Y) / 2 - 67);
            ImGui.PushFont(ui.Heading);
            ImGui.SetCursorPos(new(x - 76, y)); ImGui.TextUnformatted("DespaiR Graph"); ImGui.PopFont();
            ImGui.SetCursorPos(new(x - 164, y + 34)); ImGui.TextDisabled("Событие запускает действие. Условие выбирает путь.");
            ImGui.SetCursorPos(new(x - 163, y + 67));
            if (ActionButton("Пример с условием", true, null, 164)) ExampleGraph();
            ImGui.SameLine();
            if (ActionButton("+ Первый узел", false, null, 155)) { openLibrary = true; addPoint = ToCanvas(ViewCenter) - new V(95, 42); }
        }
        if (boxOrigin is { } boxStart)
        {
            var p = OnScreen(boxStart); var q = ImGui.GetMousePos();
            draw.AddRectFilled(V.Min(p, q), V.Max(p, q), 0x33565CE7);
            draw.AddRect(V.Min(p, q), V.Max(p, q), Ink(Accent));
        }
        var hint = graphNote != "" ? graphNote : marked.Count > 1 ?
            $"Выбрано узлов   {marked.Count}      Ctrl+C  Копировать      Ctrl+D  Дублировать      Del  Удалить" :
            "ПКМ  Добавить     Рамка или Ctrl + щелчок  Выбрать     Колесо  Масштаб     F  Весь граф";
        var corner = new V(viewMin.X + 9, viewMax.Y - 31);
        draw.AddRectFilled(corner, new(viewMax.X - 9, viewMax.Y - 5), Ink(Surface), 4);
        draw.AddText(corner + new V(8, 5), Ink(graphNote == "" ? Muted : Light), hint);
        ImGui.End();
    }
}
