using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DespaiR.Core;

public enum GraphValueType { Exec, Bool, Int, Float, String, EntityRef, Any }
public enum GraphPortDirection { Input, Output }

public sealed record GraphPort(string Id, string Name, GraphValueType Type, GraphPortDirection Direction, bool Required = true);
public sealed class GraphNode
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "event.start";
    public string Name { get; set; } = "";
    public float X { get; set; }
    public float Y { get; set; }
    public Dictionary<string, JsonNode?> Values { get; set; } = new(StringComparer.Ordinal);
}
public sealed record GraphConnection(string FromNode, string FromPort, string ToNode, string ToPort);
public sealed record GraphDiagnostic(string Code, string Message, string? NodeId = null, string? PortId = null)
{
    public override string ToString() => $"{Code}: {Message}" + (NodeId is null ? "" : $" ({NodeId}{(PortId is null ? "" : $".{PortId}")})");
}
public sealed class GraphValidationResult
{
    public IReadOnlyList<GraphDiagnostic> Diagnostics { get; }
    public bool IsValid => Diagnostics.Count == 0;
    public GraphValidationResult(IReadOnlyList<GraphDiagnostic> diagnostics) => Diagnostics = diagnostics;
}

public sealed class GraphDocument
{
    public const int CurrentVersion = 1;
    public int Version { get; set; } = CurrentVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public List<GraphNode> Nodes { get; set; } = [];
    public List<GraphConnection> Connections { get; set; } = [];
    public Dictionary<string, JsonNode?> Variables { get; set; } = new(StringComparer.Ordinal);

    public GraphNode AddNode(string type, string? id = null) { var n = new GraphNode { Type = type, Id = id ?? Guid.NewGuid().ToString("N") }; Nodes.Add(n); return n; }
    public bool RemoveNode(string id) { var removed = Nodes.RemoveAll(n => n.Id == id) > 0; Connections.RemoveAll(c => c.FromNode == id || c.ToNode == id); return removed; }
    public void Connect(string fromNode, string fromPort, string toNode, string toPort) => Connections.Add(new(fromNode, fromPort, toNode, toPort));
    public GraphValidationResult Validate(GraphNodeRegistry? registry = null) => (registry ?? GraphNodeRegistry.CreateDefault()).Validate(this);
}

public sealed class GraphNodeDefinition
{
    public required string Type { get; init; }
    public required IReadOnlyList<GraphPort> Ports { get; init; }
    public bool IsEvent { get; init; }
    public Func<GraphExecutionContext, GraphNode, IReadOnlyDictionary<string, object?>, IReadOnlyDictionary<string, object?>>? Evaluate { get; init; }
}
public sealed class GraphNodeRegistry
{
    private readonly Dictionary<string, GraphNodeDefinition> definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<IReadOnlyDictionary<string, object?>, object?>> actions = new(StringComparer.Ordinal);
    public IEnumerable<GraphNodeDefinition> Definitions => definitions.Values.OrderBy(x => x.Type);
    public void Register(GraphNodeDefinition definition) => definitions[definition.Type] = definition;
    public void RegisterAction(string key, Func<IReadOnlyDictionary<string, object?>, object?> action) => actions[key] = action;
    internal bool TryGet(string type, out GraphNodeDefinition definition) => definitions.TryGetValue(type, out definition!);
    internal bool TryAction(string key, out Func<IReadOnlyDictionary<string, object?>, object?> action) => actions.TryGetValue(key, out action!);

    public GraphValidationResult Validate(GraphDocument graph)
    {
        var errors = new List<GraphDiagnostic>();
        var nodes = new Dictionary<string, GraphNode>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            if (!nodes.TryAdd(node.Id, node)) errors.Add(new("duplicate-node", $"Duplicate node id '{node.Id}'.", node.Id));
        }
        foreach (var n in graph.Nodes)
        {
            if (!TryGet(n.Type, out var def)) { errors.Add(new("unknown-node", $"Unknown node type '{n.Type}'.", n.Id)); continue; }
            foreach (var p in def.Ports.Where(p => p.Direction == GraphPortDirection.Input && p.Required && p.Type != GraphValueType.Exec))
                if (!graph.Connections.Any(c => c.ToNode == n.Id && c.ToPort == p.Id) && !n.Values.ContainsKey(p.Id)) errors.Add(new("missing-port", $"Required input '{p.Name}' is not connected or configured.", n.Id, p.Id));
        }
        foreach (var c in graph.Connections)
        {
            if (!nodes.TryGetValue(c.FromNode, out var from) || !nodes.TryGetValue(c.ToNode, out var to)) { errors.Add(new("bad-connection", "Connection references a missing node.")); continue; }
            if (!TryGet(from.Type, out var fd) || !TryGet(to.Type, out var td)) continue;
            var fp = fd.Ports.FirstOrDefault(p => p.Id == c.FromPort); var tp = td.Ports.FirstOrDefault(p => p.Id == c.ToPort);
            if (fp is null || tp is null) { errors.Add(new("bad-port", "Connection references a missing port.", c.ToNode, c.ToPort)); continue; }
            if (fp.Direction != GraphPortDirection.Output || tp.Direction != GraphPortDirection.Input) errors.Add(new("bad-direction", "Connections must go from output to input.", c.ToNode, c.ToPort));
            else if (fp.Type != tp.Type && fp.Type != GraphValueType.Any && tp.Type != GraphValueType.Any) errors.Add(new("incompatible-port", $"Cannot connect {fp.Type} to {tp.Type}.", c.ToNode, c.ToPort));
        }
        var edges = graph.Connections.Where(c => nodes.ContainsKey(c.FromNode) && nodes.ContainsKey(c.ToNode)).GroupBy(c => c.FromNode).ToDictionary(g => g.Key, g => g.Select(c => c.ToNode).Distinct().ToArray());
        var visiting = new HashSet<string>(); var visited = new HashSet<string>();
        bool Dfs(string id) { if (!visiting.Add(id)) return true; if (edges.TryGetValue(id, out var next) && next.Any(Dfs)) return true; visiting.Remove(id); visited.Add(id); return false; }
        foreach (var id in nodes.Keys) if (!visited.Contains(id) && Dfs(id)) { errors.Add(new("cycle", "Graph contains a cycle; direct cycles are not supported.")); break; }
        return new(errors);
    }

    public static GraphNodeRegistry CreateDefault()
    {
        var r = new GraphNodeRegistry();
        static GraphPort I(string id, GraphValueType t, bool required = true) => new(id, id, t, GraphPortDirection.Input, required);
        static GraphPort O(string id, GraphValueType t) => new(id, id, t, GraphPortDirection.Output);
        foreach (var type in new[] { "event.start", "event.step", "event.ui", "event.named" }) r.Register(new() { Type = type, IsEvent = true, Ports = [O("exec", GraphValueType.Exec)] });
        r.Register(new() { Type = "constant.bool", Ports = [O("value", GraphValueType.Bool)], Evaluate = (_, n, _) => new Dictionary<string, object?> { ["value"] = Read(n, "value", false) } });
        r.Register(new() { Type = "constant.int", Ports = [O("value", GraphValueType.Int)], Evaluate = (_, n, _) => new Dictionary<string, object?> { ["value"] = Read(n, "value", 0) } });
        r.Register(new() { Type = "constant.float", Ports = [O("value", GraphValueType.Float)], Evaluate = (_, n, _) => new Dictionary<string, object?> { ["value"] = Read(n, "value", 0f) } });
        r.Register(new() { Type = "constant.string", Ports = [O("value", GraphValueType.String)], Evaluate = (_, n, _) => new Dictionary<string, object?> { ["value"] = Read(n, "value", "") } });
        foreach (var op in new[] { "add", "subtract", "multiply", "divide" }) r.Register(new() { Type = "math." + op, Ports = [I("a", GraphValueType.Float), I("b", GraphValueType.Float), O("result", GraphValueType.Float)], Evaluate = (_, _, v) => new Dictionary<string, object?> { ["result"] = op switch { "add" => Num(v["a"]) + Num(v["b"]), "subtract" => Num(v["a"]) - Num(v["b"]), "multiply" => Num(v["a"]) * Num(v["b"]), _ => Num(v["b"]) == 0 ? 0 : Num(v["a"]) / Num(v["b"]) } } });
        foreach (var op in new[] { "equal", "greater", "less" }) r.Register(new() { Type = "compare." + op, Ports = [I("a", GraphValueType.Float), I("b", GraphValueType.Float), O("result", GraphValueType.Bool)], Evaluate = (_, _, v) => new Dictionary<string, object?> { ["result"] = op switch { "equal" => Num(v["a"]) == Num(v["b"]), "greater" => Num(v["a"]) > Num(v["b"]), _ => Num(v["a"]) < Num(v["b"]) } } });
        r.Register(new() { Type = "branch", Ports = [I("exec", GraphValueType.Exec), I("condition", GraphValueType.Bool), O("true", GraphValueType.Exec), O("false", GraphValueType.Exec)] });
        r.Register(new() { Type = "invoke.action", Ports = [I("exec", GraphValueType.Exec), I("action", GraphValueType.String), O("completed", GraphValueType.Exec), O("result", GraphValueType.Any)] });
        return r;
    }
    private static double Num(object? v) => Convert.ToDouble(v, CultureInfo.InvariantCulture);
    private static T Read<T>(GraphNode n, string key, T fallback) { try { return n.Values.TryGetValue(key, out var v) && v is not null ? v.Deserialize<T>()! : fallback; } catch { return fallback; } }
}
