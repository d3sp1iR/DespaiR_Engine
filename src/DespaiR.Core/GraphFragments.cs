namespace DespaiR.Core;

/// <summary>Portable, detached sets of nodes. External wires are intentionally cut.</summary>
public static class GraphFragments
{
    public static GraphDocument Capture(GraphDocument source, IEnumerable<GraphNode> selection)
    {
        var ids = selection.Select(n => n.Id).ToHashSet();
        var nodes = source.Nodes.Where(n => ids.Contains(n.Id)).ToList();
        var keys = nodes.Where(n => n.Type.StartsWith("variable."))
            .Select(n => n.Values.GetValueOrDefault("key")?.ToString()).ToHashSet();
        var fragment = new GraphDocument
        {
            Nodes = nodes,
            Connections = source.Connections.Where(e => ids.Contains(e.FromNode) && ids.Contains(e.ToNode)).ToList(),
            Variables = source.Variables.Where(v => keys.Contains(v.Key)).ToDictionary()
        };
        return GraphSerializer.Deserialize(GraphSerializer.Serialize(fragment));
    }

    public static List<GraphNode> Insert(GraphDocument destination, GraphDocument fragment, float x, float y)
    {
        var copy = GraphSerializer.Deserialize(GraphSerializer.Serialize(fragment));
        if (copy.Nodes.Count == 0) throw new InvalidDataException("Фрагмент пуст.");
        var map = copy.Nodes.ToDictionary(n => n.Id, _ => Guid.NewGuid().ToString("N"));
        float left = copy.Nodes.Min(n => n.X), top = copy.Nodes.Min(n => n.Y);
        foreach (var node in copy.Nodes)
        {
            node.Id = map[node.Id];
            node.X = x + (node.X - left);
            node.Y = y + (node.Y - top);
            if (!float.IsFinite(node.X) || !float.IsFinite(node.Y)) throw new InvalidDataException("Проверьте координаты узлов.");
        }
        var links = copy.Connections.Select(e => new GraphConnection(map[e.FromNode], e.FromPort, map[e.ToNode], e.ToPort)).ToArray();
        // Keep compatible references. A name collision must never change an existing variable's type.
        var additions = new Dictionary<string, System.Text.Json.Nodes.JsonNode?>();
        foreach (var (name, value) in copy.Variables)
        {
            if (!destination.Variables.TryGetValue(name, out var existing)) { additions[name] = value; continue; }
            static string Kind(System.Text.Json.Nodes.JsonNode? v) => v?.GetValueKind() switch
            {
                System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False => "bool",
                var kind => kind.ToString() ?? ""
            };
            if (Kind(value) == Kind(existing)) continue;
            int suffix = 2;
            string key;
            do key = $"{name} {suffix++}";
            while (destination.Variables.ContainsKey(key) || copy.Variables.ContainsKey(key) || additions.ContainsKey(key));
            additions[key] = value;
            foreach (var n in copy.Nodes.Where(n => n.Type.StartsWith("variable.") && n.Values.GetValueOrDefault("key")?.ToString() == name))
                n.Values["key"] = key;
        }
        foreach (var item in additions) destination.Variables.Add(item.Key, item.Value);
        destination.Nodes.AddRange(copy.Nodes);
        destination.Connections.AddRange(links);
        return copy.Nodes;
    }
}
