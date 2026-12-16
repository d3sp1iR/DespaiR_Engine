using DespaiR.Core;
using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private void GraphTools()
    {
        ImGui.BeginDisabled(isPlaying);
        if (ActionButton(T("+ Узел", "+ Node"), true)) ImGui.OpenPopup("##nodes");
        if (ImGui.BeginPopup("##nodes"))
        {
            foreach (var type in new[] { "event.start", "constant.float", "math.add", "invoke.action" })
                if (ImGui.MenuItem(type)) AddGraphNode(type);
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        if (ActionButton(T("Связать", "Auto-wire"))) AutoWireGraph();
        ImGui.SameLine();
        if (ActionButton(T("Проверить", "Validate")))
        {
            graphValidation = graph.Validate();
            console = graphValidation.IsValid ? "OK" : string.Join("\n", graphValidation.Diagnostics);
        }
        ImGui.SameLine();
        if (ActionButton("Run"))
        {
            graphRun = new GraphInterpreter(graphRegistry).Run(graph);
            console = graphRun.Success ? $"OK  /  {graphRun.Operations}" : string.Join("\n", graphRun.Diagnostics);
        }
        ImGui.SameLine();
        if (ActionButton(T("Открыть", "Open"))) PathDialog(FileAction.Graph);
        ImGui.SameLine();
        if (ActionButton(T("Сохранить", "Save")))
        {
            graphPath ??= Path.Combine(Root, "editor.drgraph");
            try { GraphSerializer.Save(graph, graphPath); console = graphPath; }
            catch (Exception ex) { console = ex.Message; }
        }
        ImGui.EndDisabled();
    }

    private void DrawGraph()
    {
        PanelAt("##graph", viewMin, viewMax - viewMin, Field);
        var d = ImGui.GetWindowDrawList();
        var offset = ImGui.GetCursorScreenPos();
        if (graph.Nodes.Count == 0) ImGui.TextDisabled(T("Добавьте узел кнопкой «+ Узел»", "Add your first node above"));
        foreach (var edge in graph.Connections)
        {
            var a = graph.Nodes.FirstOrDefault(n => n.Id == edge.FromNode);
            var b = graph.Nodes.FirstOrDefault(n => n.Id == edge.ToNode);
            if (a == null || b == null) continue;
            var from = offset + new V(a.X + 150, a.Y + 47);
            var to = offset + new V(b.X, b.Y + 47);
            d.AddBezierCubic(from, from + new V(45, 0), to - new V(45, 0), to, Ink(Green), 2);
        }
        foreach (var n in graph.Nodes)
        {
            var p = offset + new V(n.X, n.Y);
            ImGui.SetCursorScreenPos(p);
            ImGui.InvisibleButton("##" + n.Id, new V(150, 68));
            if (ImGui.IsItemClicked()) selectedGraphNode = n;
            if (ImGui.IsItemActive() && !isPlaying)
            {
                var delta = ImGui.GetIO().MouseDelta;
                n.X = Math.Max(0, n.X + delta.X);
                n.Y = Math.Max(0, n.Y + delta.Y);
            }
            d.AddRectFilled(p, p + new V(150, 68), Ink(Surface), 5);
            d.AddRectFilled(p, p + new V(150, 27), Ink(0x394453), 5);
            d.AddText(p + new V(10, 6), Ink(Light), n.Type);
            d.AddRect(p, p + new V(150, 68), Ink(n == selectedGraphNode ? Accent : Edge), 5);
            d.AddCircleFilled(p + new V(0, 47), 4, Ink(Green));
            d.AddCircleFilled(p + new V(150, 47), 4, Ink(Green));
        }
        ImGui.End();
    }
}
