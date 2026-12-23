using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DespaiR.Core;

public enum GraphValueType { Exec, Bool, Int, Float, String, EntityRef, Any, Vector2 }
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
    public bool EveryStep { get; init; }
    public Func<GraphExecutionContext, GraphNode, IReadOnlyDictionary<string, object?>, IReadOnlyDictionary<string, object?>>? Evaluate { get; init; }
}
public sealed partial class GraphNodeRegistry
{
    private readonly Dictionary<string, GraphNodeDefinition> definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<IReadOnlyDictionary<string, object?>, object?>> actions = new(StringComparer.Ordinal);
    public IEnumerable<GraphNodeDefinition> Definitions => definitions.Values.OrderBy(x => x.Type);
    public void Register(GraphNodeDefinition definition) => definitions[definition.Type] = definition;
    public void RegisterAction(string key, Func<IReadOnlyDictionary<string, object?>, object?> action) => actions[key] = action;
    public bool TryGet(string type, out GraphNodeDefinition definition) => definitions.TryGetValue(type, out definition!);
    internal bool TryAction(string key, out Func<IReadOnlyDictionary<string, object?>, object?> action) => actions.TryGetValue(key, out action!);

    public static bool Compatible(GraphValueType output, GraphValueType input) =>
        output == input || (output != GraphValueType.Exec && input != GraphValueType.Exec &&
            (output == GraphValueType.Any || input == GraphValueType.Any));

    public GraphPort? Port(GraphNode n, string key, GraphPortDirection direction) =>
        TryGet(n.Type, out var def) ? def.Ports.FirstOrDefault(p => p.Id == key && p.Direction == direction) : null;

    public static GraphPort EffectivePort(GraphDocument graph, GraphNode node, GraphPort port)
    {
        if (port.Id != "value" || !node.Type.StartsWith("variable.") || node.Values.GetValueOrDefault("key") is not { } key ||
           graph.Variables.GetValueOrDefault(key.ToString()) is not { } value) return port;
        return port with
        {
            Type = value.GetValueKind() switch
            {
                JsonValueKind.True or JsonValueKind.False => GraphValueType.Bool,
                JsonValueKind.Number => GraphValueType.Float,
                JsonValueKind.String => GraphValueType.String,
                _ => GraphValueType.Any
            }
        };
    }

    // A replacement is committed only after the candidate passes the same structural checks as Play.
    public GraphDiagnostic? TryConnect(GraphDocument graph, GraphConnection edge)
    {
        var candidate = new GraphDocument { Nodes = graph.Nodes, Variables = graph.Variables, Connections = [.. graph.Connections] };
        var source = graph.Nodes.FirstOrDefault(n => n.Id == edge.FromNode);
        bool exec = source != null && Port(source, edge.FromPort, GraphPortDirection.Output)?.Type == GraphValueType.Exec;
        candidate.Connections.RemoveAll(c => exec ? c.FromNode == edge.FromNode && c.FromPort == edge.FromPort :
            c.ToNode == edge.ToNode && c.ToPort == edge.ToPort);
        candidate.Connections.Add(edge);
        var issue = Validate(candidate).Diagnostics.FirstOrDefault(d => d.Code is "bad-connection" or "bad-port" or "incompatible-port" or "cycle" or "duplicate-node");
        if (issue == null) graph.Connections = candidate.Connections;
        return issue;
    }

    public GraphValidationResult Validate(GraphDocument graph)
    {
        var errors = new List<GraphDiagnostic>();
        foreach (var (name, value) in graph.Variables)
            if (value == null || value.GetValueKind() is not (JsonValueKind.String or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number))
                errors.Add(new("bad-value", $"Переменная {name}: выберите текст, число или флажок."));
        var nodes = new Dictionary<string, GraphNode>();
        foreach (var n in graph.Nodes)
            if (!nodes.TryAdd(n.Id, n)) errors.Add(new("duplicate-node", "Повторяется ID узла.", n.Id));
        var data = new HashSet<(string, string)>();
        var exec = new HashSet<(string, string)>();
        var degree = nodes.Keys.ToDictionary(k => k, _ => 0);
        var outgoing = graph.Connections.ToLookup(e => e.FromNode);
        foreach (var c in graph.Connections)
        {
            if (!nodes.TryGetValue(c.FromNode, out var from) || !nodes.TryGetValue(c.ToNode, out var to))
            { errors.Add(new("bad-connection", "Узел удалён. Уберите связь.", c.ToNode, c.ToPort)); continue; }
            degree[c.ToNode]++;
            var output = Port(from, c.FromPort, GraphPortDirection.Output);
            var input = Port(to, c.ToPort, GraphPortDirection.Input);
            if (output == null || input == null) { errors.Add(new("bad-port", "Соедините выход с входом.", to.Id, c.ToPort)); continue; }
            output = EffectivePort(graph, from, output);
            input = EffectivePort(graph, to, input);
            if (!Compatible(output.Type, input.Type))
                errors.Add(new("incompatible-port", $"Нельзя передать {output.Type} в {input.Type}.", to.Id, c.ToPort));
            if (output.Type == GraphValueType.Exec ? !exec.Add((from.Id, c.FromPort)) : !data.Add((to.Id, c.ToPort)))
                errors.Add(new("duplicate-link", "У этого порта уже есть связь.", to.Id, c.ToPort));
        }
        var roots = new Queue<string>(degree.Keys.Where(k => degree[k] == 0));
        while (roots.TryDequeue(out var id))
            foreach (var e in outgoing[id])
                if (degree.ContainsKey(e.ToNode) && --degree[e.ToNode] == 0) roots.Enqueue(e.ToNode);
        if (degree.Any(p => p.Value > 0)) errors.Add(new("cycle", "Связь замыкает цикл. Выберите другой вход.", degree.First(p => p.Value > 0).Key));
        foreach (var n in graph.Nodes)
        {
            if (!TryGet(n.Type, out var def)) { errors.Add(new("unknown-node", $"Неизвестный узел {n.Type}.", n.Id)); continue; }
            foreach (var p in def.Ports.Where(p => p.Direction == GraphPortDirection.Input && p.Type != GraphValueType.Exec))
            {
                if (data.Contains((n.Id, p.Id))) continue;
                if (!n.Values.TryGetValue(p.Id, out var value) || value == null)
                { if (p.Required) errors.Add(new("missing-port", $"Укажите значение или подключите вход «{p.Name}».", n.Id, p.Id)); continue; }
                try
                {
                    var decoded = GraphInterpreter.Decode(value, EffectivePort(graph, n, p).Type);
                    if (p.Id is "speed" or "seconds" or "radius" && decoded is double number &&
                        (!double.IsFinite(number) || number > float.MaxValue || number < 0 || (number == 0 && p.Id != "radius")))
                        errors.Add(new("bad-value", p.Id == "radius" ? "Радиус не может быть отрицательным." : "Задайте число больше нуля.", n.Id, p.Id));
                }
                catch (Exception) { errors.Add(new("bad-value", $"Ожидается {p.Type}.", n.Id, p.Id)); }
            }
            if (n.Type == "event.interact" && (!float.TryParse(n.Values.GetValueOrDefault("radius")?.ToJsonString() ?? "1.7", CultureInfo.InvariantCulture, out var range) || range <= 0 || !float.IsFinite(range)))
                errors.Add(new("bad-value", "Укажите положительный радиус взаимодействия.", n.Id, "radius"));
            if (n.Type == "invoke.action" && !data.Contains((n.Id, "action")) && n.Values.TryGetValue("action", out var action)
                && !actions.ContainsKey(action?.ToString() ?? "")) errors.Add(new("missing-action", "Метод не зарегистрирован.", n.Id, "action"));
            if (n.Type.StartsWith("variable.") && !graph.Variables.ContainsKey(n.Values.GetValueOrDefault("key")?.ToString() ?? ""))
                errors.Add(new("missing-variable", "Выберите переменную.", n.Id, "key"));
        }
        return new(errors);
    }

    public static GraphNodeRegistry CreateDefault()
    {
        var r = new GraphNodeRegistry();
        static GraphPort I(string id, GraphValueType t, bool required = true) => new(id, id, t, GraphPortDirection.Input, required);
        static GraphPort O(string id, GraphValueType t) => new(id, id, t, GraphPortDirection.Output);
        foreach (var type in new[] { "event.start", "event.step", "event.ui", "event.named", "event.trigger" }) r.Register(new() { Type = type, IsEvent = true, Ports = [O("exec", GraphValueType.Exec)] });
        r.Register(new() { Type = "constant.bool", Ports = [O("value", GraphValueType.Bool)], Evaluate = (_, n, _) => new Dictionary<string, object?> { ["value"] = Read(n, "value", false) } });
        r.Register(new() { Type = "constant.int", Ports = [O("value", GraphValueType.Int)], Evaluate = (_, n, _) => new Dictionary<string, object?> { ["value"] = Read(n, "value", 0) } });
        r.Register(new() { Type = "constant.float", Ports = [O("value", GraphValueType.Float)], Evaluate = (_, n, _) => new Dictionary<string, object?> { ["value"] = Read(n, "value", 0f) } });
        r.Register(new() { Type = "constant.string", Ports = [O("value", GraphValueType.String)], Evaluate = (_, n, _) => new Dictionary<string, object?> { ["value"] = Read(n, "value", "") } });
        foreach (var op in new[] { "add", "subtract", "multiply", "divide" }) r.Register(new() { Type = "math." + op, Ports = [I("a", GraphValueType.Float), I("b", GraphValueType.Float), O("result", GraphValueType.Float)], Evaluate = (_, _, v) => new Dictionary<string, object?> { ["result"] = op switch { "add" => Num(v["a"]) + Num(v["b"]), "subtract" => Num(v["a"]) - Num(v["b"]), "multiply" => Num(v["a"]) * Num(v["b"]), _ => Num(v["b"]) == 0 ? 0 : Num(v["a"]) / Num(v["b"]) } } });
        foreach (var op in new[] { "equal", "greater", "less" }) r.Register(new() { Type = "compare." + op, Ports = [I("a", GraphValueType.Float), I("b", GraphValueType.Float), O("result", GraphValueType.Bool)], Evaluate = (_, _, v) => new Dictionary<string, object?> { ["result"] = op switch { "equal" => Num(v["a"]) == Num(v["b"]), "greater" => Num(v["a"]) > Num(v["b"]), _ => Num(v["a"]) < Num(v["b"]) } } });
        r.Register(new() { Type = "branch", Ports = [I("exec", GraphValueType.Exec), I("condition", GraphValueType.Bool), O("true", GraphValueType.Exec), O("false", GraphValueType.Exec)] });
        r.Register(new() { Type = "invoke.action", Ports = [I("exec", GraphValueType.Exec), I("action", GraphValueType.String), O("completed", GraphValueType.Exec), O("result", GraphValueType.Any)] });
        foreach (var name in new[] { "and", "or", "not" })
            r.Register(new()
            {
                Type = "logic." + name,
                Ports = name == "not" ? [I("a", GraphValueType.Bool), O("result", GraphValueType.Bool)] :
                [I("a", GraphValueType.Bool), I("b", GraphValueType.Bool), O("result", GraphValueType.Bool)],
                Evaluate = (_, _, v) => new Dictionary<string, object?>
                {
                    ["result"] = name switch
                    {
                        "and" => (bool)v["a"]! && (bool)v["b"]!,
                        "or" => (bool)v["a"]! || (bool)v["b"]!,
                        _ => !(bool)v["a"]!
                    }
                }
            });
        r.Register(new()
        {
            Type = "variable.get",
            Ports = [O("value", GraphValueType.Any)],
            Evaluate = (ctx, n, _) => new Dictionary<string, object?> { ["value"] = ctx.Variables[n.Values["key"]!.ToString()] }
        });
        r.Register(new() { Type = "variable.set", Ports = [I("exec", GraphValueType.Exec), I("value", GraphValueType.Any), O("completed", GraphValueType.Exec)] });
        r.Register(new()
        {
            Type = "self",
            Ports = [O("value", GraphValueType.EntityRef)],
            Evaluate = (ctx, _, _) => new Dictionary<string, object?> { ["value"] = ctx.Owner }
        });
        foreach (var type in new[] { "move", "position" })
            r.Register(new()
            {
                Type = "scene." + type,
                Ports = [I("exec",GraphValueType.Exec),I("target",GraphValueType.EntityRef,false),
                I("x",GraphValueType.Float),I("y",GraphValueType.Float),O("completed",GraphValueType.Exec)]
            });
        r.Register(new() { Type = "scene.visible", Ports = [I("exec", GraphValueType.Exec), I("visible", GraphValueType.Bool), O("completed", GraphValueType.Exec)] });
        r.Register(new() { Type = "message", Ports = [I("exec", GraphValueType.Exec), I("text", GraphValueType.Any), O("completed", GraphValueType.Exec)] });
        r.Register(new() { Type = "event.interact", IsEvent = true, Ports = [O("exec", GraphValueType.Exec)] });
        r.Register(new() { Type = "inventory.give", Ports = [I("exec", GraphValueType.Exec), I("item", GraphValueType.String), O("completed", GraphValueType.Exec)] });
        r.Register(new()
        {
            Type = "inventory.has",
            Ports = [I("item", GraphValueType.String), O("result", GraphValueType.Bool)],
            Evaluate = (ctx, _, v) => new Dictionary<string, object?> { ["result"] = ctx.Inventory.Contains((string)v["item"]!) }
        });
        var speed = I("speed", GraphValueType.Float);
        var bounds = I("bounded", GraphValueType.Bool, false);
        var target = new GraphPort("prey", "Цель", GraphValueType.EntityRef, GraphPortDirection.Input);
        void Behavior(string type, params GraphPort[] ports) =>
            r.Register(new() { Type = type, IsEvent = true, EveryStep = true, Ports = ports });
        Behavior("control.wasd", bounds, speed, O("moving", GraphValueType.Exec));
        Behavior("control.tap", bounds, speed, O("arrived", GraphValueType.Exec));
        Behavior("ai.chase", target, speed, I("radius", GraphValueType.Float), O("caught", GraphValueType.Exec));
        Behavior("game.timer", I("seconds", GraphValueType.Float), O("elapsed", GraphValueType.Exec));
        r.Register(new() { Type = "game.end", Ports = [I("exec", GraphValueType.Exec), I("text", GraphValueType.String)] });
        r.RegisterMotion();
        return r;
    }
    private static double Num(object? v) => Convert.ToDouble(v, CultureInfo.InvariantCulture);
    private static T Read<T>(GraphNode n, string key, T fallback) { try { return n.Values.TryGetValue(key, out var v) && v is not null ? v.Deserialize<T>()! : fallback; } catch { return fallback; } }
}
