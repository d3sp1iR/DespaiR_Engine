using DespaiR.Core;
using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private readonly HashSet<GraphNode> marked = [];
    private GraphNode? primaryNode;
    private GraphNode? selectedGraphNode
    {
        get => primaryNode;
        set { marked.Clear(); if (value != null) marked.Add(value); primaryNode = value; }
    }
    private V? boxOrigin;
    private GraphNode[] previousMarks = [];
    private GraphDocument? nodeClipboard;
    private string fragmentName = "", fragmentError = "";
    private string FragmentDirectory => Path.Combine(Root, "Graphs", "Fragments");

    private void SelectNodes(IEnumerable<GraphNode> nodes)
    {
        var next = nodes.ToArray();
        marked.Clear(); marked.UnionWith(next);
        primaryNode = next.LastOrDefault();
    }

    private void BoxSelection(V cursor)
    {
        if (boxOrigin is not { } start) return;
        var min = V.Min(start, cursor);
        var max = V.Max(start, cursor);
        SelectNodes(previousMarks.Concat(graph.Nodes.Where(n =>
            n.X <= max.X && n.X + NodeWidth >= min.X && n.Y <= max.Y && n.Y + Height(n) >= min.Y)));
        if (!ImGui.IsMouseDown(0)) boxOrigin = null;
    }

    private void CopyNodes()
    {
        if (marked.Count == 0) return;
        nodeClipboard = GraphFragments.Capture(graph, marked);
        graphNote = $"Скопировано узлов   {marked.Count}";
    }

    private void InsertFragment(GraphDocument fragment, V pos)
    {
        if (isPlaying) return;
        try
        {
            SelectNodes(GraphFragments.Insert(graph, fragment, pos.X, pos.Y));
            ResetWiring();
            GraphChanged();
            graphNote = $"Вставлено узлов   {marked.Count}. Перетащите за любой выделенный узел.";
        }
        catch (Exception ex) { graphNote = ex.Message; }
    }

    private void PasteNodes()
    {
        if (nodeClipboard == null) return;
        var cursor = ImGui.GetMousePos();
        InsertFragment(nodeClipboard, ToCanvas(InScene(cursor) ? cursor : ViewCenter) - new V(70, 32));
    }

    private void DuplicateNode()
    {
        if (marked.Count == 0) return;
        InsertFragment(GraphFragments.Capture(graph, marked), new(marked.Min(n => n.X) + 36, marked.Max(n => n.Y + Height(n)) + 35));
        fitGraph = true;
    }

    private void FragmentLibrary()
    {
        ImGui.SeparatorText("Фрагменты");
        if (ImGui.Button("Сохранить выделение", new(-1, 28)))
        {
            fragmentError = "";
            fragmentName = "";
            ImGui.OpenPopup("##saveFragment");
        }
        if (ImGui.BeginPopup("##saveFragment"))
        {
            ImGui.TextDisabled($"Выбрано узлов   {marked.Count}");
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            bool enter = ImGui.InputTextWithHint("##fragment", "Название схемы", ref fragmentName, 90, ImGuiInputTextFlags.EnterReturnsTrue);
            ImGui.TextDisabled("Ссылки на объекты нужно назначить заново.");
            ImGui.BeginDisabled(marked.Count == 0);
            if ((ActionButton("Сохранить", true) || enter) && marked.Count != 0)
            {
                try
                {
                    string name = fragmentName.Trim();
                    if (name.Length == 0 || name.Any(c => !char.IsLetterOrDigit(c) && !" _-".Contains(c)))
                        throw new InvalidDataException("Используйте буквы, цифры, пробел, дефис или _.");
                    var fragment = GraphFragments.Capture(graph, marked);
                    foreach (var n in fragment.Nodes)
                        foreach (var port in Ports(n, GraphPortDirection.Input).Where(p => p.Type == GraphValueType.EntityRef))
                            n.Values.Remove(port.Id);
                    Directory.CreateDirectory(FragmentDirectory);
                    string path = Path.Combine(FragmentDirectory, name + ".drfragment");
                    using (var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write))
                    using (var writer = new StreamWriter(stream)) writer.Write(GraphSerializer.Serialize(fragment));
                    graphNote = "Сохранено в Graphs/Fragments   /   " + name;
                    ImGui.CloseCurrentPopup();
                }
                catch (Exception ex) { fragmentError = ex.Message; }
            }
            ImGui.EndDisabled();
            if (fragmentError.Length != 0) ImGui.TextWrapped(fragmentError);
            ImGui.EndPopup();
        }
        if (ImGui.Button("Вставить схему", new(-1, 28))) ImGui.OpenPopup("##insertFragment");
        if (!ImGui.BeginPopup("##insertFragment")) return;
        if (ImGui.MenuItem("Направление и расстояние до цели")) InsertMotion(true);
        if (ImGui.MenuItem("WASD с ходьбой и бегом")) InsertMotion(false);
        ImGui.SeparatorText("Из проекта");
        try
        {
            var files = Directory.Exists(FragmentDirectory) ? Directory.GetFiles(FragmentDirectory, "*.drfragment") : [];
            if (files.Length == 0) ImGui.TextDisabled("Выделите узлы и сохраните фрагмент.");
            foreach (var file in files.Order())
                if (ImGui.MenuItem(Path.GetFileNameWithoutExtension(file)))
                {
                    var at = graph.Nodes.Count == 0 ? V.Zero : new V(graph.Nodes.Min(n => n.X), graph.Nodes.Max(n => n.Y + Height(n)) + 60);
                    InsertFragment(GraphSerializer.Load(file), at);
                    fitGraph = true;
                }
        }
        catch (Exception ex) { graphNote = ex.Message; }
        ImGui.EndPopup();
    }
}
