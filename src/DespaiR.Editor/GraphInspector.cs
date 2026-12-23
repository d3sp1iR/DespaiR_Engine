using DespaiR.Core;
using ImGuiNET;
using System.Text.Json.Nodes;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private void DuplicateNode()
    {
        if (selectedGraphNode is not { } n || isPlaying) return;
        var copy = AddNode(n.Type, new(n.X + 32, n.Y + 60));
        copy.Values = n.Values.ToDictionary(p => p.Key, p => p.Value?.DeepClone());
        copy.Name = n.Name;
        GraphChanged();
    }

    private void EditValue(string key, string name, JsonNode? current, Action<JsonNode> set)
    {
        ImGui.PushID(key);
        ImGui.TextDisabled(name);
        ImGui.SetNextItemWidth(-1);
        switch (current?.GetValueKind())
        {
            case System.Text.Json.JsonValueKind.True:
            case System.Text.Json.JsonValueKind.False:
                bool flag = current.GetValue<bool>();
                if (ImGui.Checkbox(flag ? "Да###value" : "Нет###value", ref flag)) { set(JsonValue.Create(flag)); GraphChanged(); }
                break;
            case System.Text.Json.JsonValueKind.Number:
                if (key == "value" && selectedGraphNode?.Type == "constant.int")
                {
                    int number = int.TryParse(current.ToString(), out var i) ? i : 0;
                    if (ImGui.InputInt("##value", ref number)) set(JsonValue.Create(number));
                }
                else
                {
                    float value = float.TryParse(current.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var number) ? number : 0;
                    if (ImGui.InputFloat("##value", ref value, .1f, 1, "%.2f") && float.IsFinite(value)) set(JsonValue.Create(value));
                }
                break;
            default:
                var text = current?.ToString() ?? "";
                if (ImGui.InputText("##value", ref text, 256)) set(JsonValue.Create(text));
                break;
        }
        if (ImGui.IsItemEdited()) active!.Editing = true;
        if (ImGui.IsItemDeactivatedAfterEdit()) GraphChanged();
        ImGui.PopID();
    }

    private void GraphSidebar()
    {
        if (active == null) return;
        ImGui.BeginDisabled(isPlaying);
        ImGui.SeparatorText("Объект");
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##owner", selected is { } id ? scene.GetName(id) : "Выберите объект"))
        {
            foreach (var owner in scene.EntityIds)
                if (ImGui.Selectable(scene.GetName(owner) + "##" + owner, owner == selected)) Select(owner);
            ImGui.EndCombo();
        }
        if (selected is { } current && scene.GraphPath(current) == CurrentGraph)
            ImGui.TextColored(Rgb(Green), "Граф назначен");
        else if (ActionButton(selected == null ? "+ Объект с графом" : "Назначить граф", true)) Attach();
        ImGui.SeparatorText("Переменные");
        foreach (var name in graph.Variables.Keys.ToArray())
        {
            EditValue("var" + name, name, graph.Variables[name], v => graph.Variables[name] = v);
        }
        if (ActionButton("+ Переменная")) ImGui.OpenPopup("##variable");
        if (ImGui.BeginPopup("##variable"))
        {
            ImGui.InputTextWithHint("##key", "Имя", ref newVariable, 64);
            ImGui.BeginDisabled(string.IsNullOrWhiteSpace(newVariable) || graph.Variables.ContainsKey(newVariable.Trim()));
            foreach (var kind in new[] { "Да / нет", "Число", "Текст" })
                if (ImGui.MenuItem(kind))
                {
                    graph.Variables[newVariable.Trim()] = kind switch { "Число" => JsonValue.Create(0f), "Текст" => JsonValue.Create(""), _ => JsonValue.Create(true) };
                    newVariable = ""; GraphChanged();
                }
            ImGui.EndDisabled(); ImGui.EndPopup();
        }
        ImGui.SeparatorText("Графы");
        foreach (var tab in tabs.Values.ToArray())
            if (ImGui.Selectable(Path.GetFileName(tab.File) + (tab.Dirty ? " *" : "") + "##" + tab.File, tab == active)) SwitchGraph(tab);
        if (ActionButton("+ Новый")) NewGraph();
        ImGui.SameLine();
        if (ActionButton("Открыть")) PathDialog(FileAction.Graph);
        ImGui.EndDisabled();
    }

    private string EntityLabel(GraphNode node, GraphPort port)
    {
        if (!node.Values.TryGetValue(port.Id, out var value)) return port.Required ? "Выберите цель" : "Владелец";
        return ulong.TryParse(value?.ToString(), out var id) && scene.Exists(new(id))
            ? scene.GetName(new(id)) : "Объект удалён";
    }

    private void EntityField(GraphNode node, GraphPort port)
    {
        ImGui.TextDisabled(PortName(port));
        ImGui.SetNextItemWidth(-1);
        if (!ImGui.BeginCombo("##" + port.Id, EntityLabel(node, port))) return;
        if (!port.Required && ImGui.Selectable("Владелец")) { node.Values.Remove(port.Id); GraphChanged(); }
        foreach (var id in scene.EntityIds)
        {
            if (port.Id == "prey" && (scene.GraphPath(id) == CurrentGraph || id == selected && !scene.EntityIds.Any(e => scene.GraphPath(e) == CurrentGraph))) continue;
            if (ImGui.Selectable($"{scene.GetName(id)}  ·  {id}"))
            {
                node.Values[port.Id] = id.ToString();
                GraphChanged();
            }
        }
        if (port.Required && scene.EntityCount < 2) ImGui.TextDisabled("Создайте второй объект на сцене.");
        ImGui.EndCombo();
    }

    private void GraphInspector()
    {
        if (active == null) return;
        ImGui.BeginDisabled(isPlaying);
        if (selectedGraphNode is { } n)
        {
            ImGui.PushID(n.Id);
            var name = n.Name;
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputTextWithHint("##title", Title(n), ref name, 80)) { n.Name = name; active.Editing = true; }
            if (ImGui.IsItemDeactivatedAfterEdit()) GraphChanged();
            if (Catalog.TryGetValue(n.Type, out var meta))
            {
                if (Title(n) != meta.Title) ImGui.TextColored(Rgb(Green), meta.Title);
                ImGui.TextWrapped(meta.Help);
            }
            if (graphRun != null)
                foreach (var output in Ports(n, GraphPortDirection.Output))
                    if (graphRun.Outputs.TryGetValue($"{n.Id}.{output.Id}", out var value))
                        ImGui.TextWrapped($"{PortName(output)}   /   {value}");
            if (n.Type.StartsWith("variable."))
            {
                ImGui.SetNextItemWidth(-1);
                if (ImGui.BeginCombo("##key", n.Values.GetValueOrDefault("key")?.ToString() ?? "Выберите переменную"))
                {
                    foreach (var key in graph.Variables.Keys)
                        if (ImGui.Selectable(key)) { AssignVariable(n, key); GraphChanged(); }
                    ImGui.EndCombo();
                }
            }
            if (n.Type == "event.interact")
            {
                EditValue("radius", "Радиус", n.Values.GetValueOrDefault("radius") ?? JsonValue.Create(1.7f), v => n.Values["radius"] = v);
                EditValue("prompt", "Подсказка у объекта", n.Values.GetValueOrDefault("prompt"), v => n.Values["prompt"] = v);
            }
            if (n.Type.StartsWith("constant.") || n.Type == "event.named")
            {
                string key = n.Type == "event.named" ? "name" : "value";
                EditValue(key, key == "name" ? "Имя события" : "Значение", n.Values.GetValueOrDefault(key), v => n.Values[key] = v);
            }
            foreach (var p in Ports(n, GraphPortDirection.Input).Where(p => p.Type != GraphValueType.Exec))
            {
                if (graph.Connections.Any(c => c.ToNode == n.Id && c.ToPort == p.Id)) continue;
                if (p.Type == GraphValueType.Vector2) { ImGui.TextWrapped(PortName(p) + "   /   подключите выход XY"); continue; }
                if (p.Type == GraphValueType.EntityRef) { EntityField(n, p); continue; }
                JsonNode? fallback = p.Type switch { GraphValueType.Bool => JsonValue.Create(false), GraphValueType.Float => JsonValue.Create(0f), _ => null };
                EditValue(p.Id, PortName(p), n.Values.GetValueOrDefault(p.Id) ?? fallback, v => n.Values[p.Id] = v);
            }
            ImGui.SeparatorText("Связи");
            int i = 0;
            foreach (var edge in graph.Connections.Where(e => e.FromNode == n.Id || e.ToNode == n.Id).ToArray())
            {
                bool source = edge.FromNode == n.Id;
                var other = graph.Nodes.FirstOrDefault(x => x.Id == (source ? edge.ToNode : edge.FromNode));
                var port = graphRegistry.Port(n, source ? edge.FromPort : edge.ToPort, source ? GraphPortDirection.Output : GraphPortDirection.Input);
                if (ImGui.SmallButton("x##link" + i++)) { graph.Connections.Remove(edge); GraphChanged(); }
                ImGui.SameLine();
                ImGui.TextUnformatted((port == null ? "?" : PortName(port)) + "  /  " + (other == null ? "?" : Title(other)));
            }
            if (ActionButton("Копия")) DuplicateNode();
            ImGui.SameLine();
            if (ActionButton("Удалить")) DeleteNode();
            ImGui.PopID();
        }
        else
        {
            ImGui.TextWrapped("Добавьте узел кнопкой «+» или правой кнопкой на холсте. Выберите выход одного узла и вход другого.");
            ImGui.TextColored(Rgb(Light), "Треугольник   /   исполнение");
            ImGui.TextColored(Rgb(0x77C5F4), "Круг   /   данные");
            ImGui.TextWrapped("Правый щелчок по порту убирает его связи.");
        }
        ImGui.EndDisabled();
        ImGui.SeparatorText("Проверка графа");
        if (graphValidation.IsValid && graphRun?.Success != false)
            ImGui.TextColored(Rgb(Green), graph.Nodes.Any(node => graphRegistry.TryGet(node.Type, out var def) && def.IsEvent) ? "Связи корректны" : "Добавьте событие");
        else Diagnostics();
        if (graphRun != null) ImGui.TextDisabled($"Пройдено узлов: {graphRun.Trace.Count}");
    }

    private void Diagnostics()
    {
        int i = 0;
        foreach (var issue in graphValidation.Diagnostics.Concat(graphRun?.Diagnostics ?? []))
        {
            var n = graph.Nodes.FirstOrDefault(n => n.Id == issue.NodeId);
            ImGui.PushID(i++);
            if (ImGui.SmallButton(n == null ? "Граф" : Title(n) + "  /  " + issue.PortId) && n != null)
            {
                selectedGraphNode = n;
                pan = (viewMax - viewMin) / 2 - graphZoom * new V(n.X + NodeWidth / 2, n.Y + Height(n) / 2);
            }
            ImGui.TextWrapped(issue.Message);
            ImGui.PopID();
        }
    }
}
