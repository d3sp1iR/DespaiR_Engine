using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Numerics;

namespace DespaiR.Core;

public sealed class GraphExecutionContext
{
    public Dictionary<string, object?> Variables { get; } = new(StringComparer.Ordinal);
    public Queue<string> Events { get; } = new();
    public int Operations { get; internal set; }
    public int StepLimit { get; init; } = 1000;
    public object? Owner { get; init; }
    public Scene? Scene { get; init; }
    public Action<string>? Message { get; init; }
    public bool Halted { get; internal set; }
}

public sealed class GraphRunResult
{
    public bool Success => Diagnostics.Count == 0;
    public IReadOnlyList<GraphDiagnostic> Diagnostics { get; init; } = [];
    public IReadOnlyDictionary<string, object?> Outputs { get; init; } = new Dictionary<string, object?>();
    public IReadOnlyList<string> Trace { get; init; } = [];
    public int Operations { get; init; }
}

public sealed class GraphInterpreter(GraphNodeRegistry? registry = null)
{
    private readonly GraphNodeRegistry registry = registry ?? GraphNodeRegistry.CreateDefault();
    internal static object? Decode(JsonNode value, GraphValueType type) => type switch
    {
        GraphValueType.Bool => value.Deserialize<bool>(),
        GraphValueType.Float => value.Deserialize<double>(),
        GraphValueType.Int => value.Deserialize<int>(),
        GraphValueType.String => value.Deserialize<string>(),
        GraphValueType.EntityRef => new EntityId(ulong.Parse(value.ToString())),
        _ => value.GetValueKind() switch
        {
            JsonValueKind.Number => value.Deserialize<double>(),
            JsonValueKind.True or JsonValueKind.False => value.Deserialize<bool>(),
            JsonValueKind.String => value.Deserialize<string>(),
            _ => throw new InvalidDataException("Укажите строку, число или логическое значение.")
        }
    };

    public GraphRunResult Run(GraphDocument graph, string eventType = "event.start", GraphExecutionContext? context = null)
    {
        var issues = graph.Validate(registry);
        if (!issues.IsValid) return new() { Diagnostics = issues.Diagnostics };
        var instance = new GraphInstance(graph, registry, context ?? new());
        instance.Send(eventType);
        return instance.Flush();
    }
}

// One instance per owner. Only immutable wiring is shared between runs.
public sealed class GraphInstance
{
    private readonly GraphExecutionContext ctx;
    private readonly GraphNodeRegistry registry;
    private readonly Dictionary<string, GraphNode> nodes;
    private readonly Dictionary<(string, string), GraphConnection> incoming = new(), outgoing = new();
    private readonly Dictionary<string, List<GraphNode>> handlers = new();
    private readonly Dictionary<(string, string), object?> results = new();
    private readonly Dictionary<(string, string), object?> pure = new();
    private GraphNode? current;
    public GraphExecutionContext Context => ctx;
    public GraphInstance(GraphDocument graph, GraphNodeRegistry registry, GraphExecutionContext context)
    {
        this.registry = registry;
        ctx = context;
        nodes = graph.Nodes.ToDictionary(n => n.Id);
        foreach (var pair in graph.Variables)
            if (pair.Value != null) ctx.Variables.TryAdd(pair.Key, GraphInterpreter.Decode(pair.Value, GraphValueType.Any));
        foreach (var node in graph.Nodes.OrderBy(n => n.Id))
        {
            if (!registry.TryGet(node.Type, out var def) || !def.IsEvent) continue;
            var key = node.Type == "event.named" ? "event.named:" + node.Values.GetValueOrDefault("name") : node.Type;
            if (!handlers.TryGetValue(key, out var list)) handlers[key] = list = [];
            list.Add(node);
        }
        foreach (var edge in graph.Connections)
        {
            if (registry.Port(nodes[edge.FromNode], edge.FromPort, GraphPortDirection.Output)?.Type == GraphValueType.Exec)
                outgoing.Add((edge.FromNode, edge.FromPort), edge);
            else incoming.Add((edge.ToNode, edge.ToPort), edge);
        }
    }

    public void Send(string key)
    {
        if (!ctx.Halted && handlers.ContainsKey(key)) ctx.Events.Enqueue(key);
    }
    private void Count(GraphNode node)
    {
        current = node;
        if (++ctx.Operations > ctx.StepLimit) throw new InvalidOperationException($"Лимит операций за шаг: {ctx.StepLimit}.");
    }

    private Dictionary<string, object?> Inputs(GraphNode node, GraphNodeDefinition def, int depth)
    {
        if (depth > 128) throw new InvalidDataException("Слишком длинная цепочка вычислений.");
        var input = new Dictionary<string, object?>();
        foreach (var p in def.Ports.Where(p => p.Direction == GraphPortDirection.Input && p.Type != GraphValueType.Exec))
        {
            if (incoming.TryGetValue((node.Id, p.Id), out var edge))
            {
                var source = nodes[edge.FromNode];
                var key = (source.Id, edge.FromPort);
                if (!results.TryGetValue(key, out var value) && !pure.TryGetValue(key, out value))
                {
                    if (!registry.TryGet(source.Type, out var src) || src.Evaluate == null || src.Ports.Any(p => p.Type == GraphValueType.Exec))
                        throw new InvalidOperationException("Результат действия запрошен до выполнения.");
                    Count(source);
                    var parameters = Inputs(source, src, depth + 1);
                    foreach (var pair in src.Evaluate(ctx, source, parameters)) pure[(source.Id, pair.Key)] = pair.Value;
                    value = pure[key];
                }
                current = node;
                input[p.Id] = value;
            }
            else if (node.Values.GetValueOrDefault(p.Id) is { } literal) input[p.Id] = GraphInterpreter.Decode(literal, p.Type);
        }
        current = node;
        return input;
    }

    private string Execute(GraphNode node, Dictionary<string, object?> input)
    {
        switch (node.Type)
        {
            case "branch": return (bool)input["condition"]! ? "true" : "false";
            case "invoke.action":
                if (!registry.TryAction((string)input["action"]!, out var action)) throw new InvalidOperationException("Метод не зарегистрирован.");
                results[(node.Id, "result")] = action(input);
                break;
            case "variable.set": ctx.Variables[node.Values["key"]!.ToString()] = input["value"]; break;
            case "message": ctx.Message?.Invoke(input["text"]?.ToString() ?? ""); break;
            case "scene.visible":
            case "scene.move":
            case "scene.position":
                var scene = ctx.Scene ?? throw new InvalidOperationException("Нет активной сцены.");
                if ((input.GetValueOrDefault("target") ?? ctx.Owner) is not EntityId id || !scene.Exists(id))
                    throw new InvalidOperationException("Назначьте граф объекту в инспекторе.");
                if (node.Type == "scene.visible") scene.SetAppearance(id, scene.Appearance(id) with { Hidden = !(bool)input["visible"]! });
                else
                {
                    var position = new Vector2(Convert.ToSingle(input["x"]), Convert.ToSingle(input["y"]));
                    if (node.Type == "scene.move") position += scene.GetPositionValue(id);
                    if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) throw new InvalidDataException("Недопустимые координаты.");
                    scene.SetPosition(id, position);
                }
                break;
            default: return "exec";
        }
        return "completed";
    }

    public GraphRunResult Flush()
    {
        ctx.Operations = 0;
        var errors = new List<GraphDiagnostic>();
        var output = new Dictionary<string, object?>();
        var trace = new List<string>();
        while (!ctx.Halted && ctx.Events.TryDequeue(out var key))
        {
            if (!handlers.TryGetValue(key, out var starts)) continue;
            foreach (var start in starts)
            {
                results.Clear();
                try
                {
                    var node = start;
                    while (true)
                    {
                        Count(node);
                        trace.Add(node.Id);
                        pure.Clear();
                        if (!registry.TryGet(node.Type, out var def)) throw new InvalidDataException(node.Type);
                        var input = Inputs(node, def, 0);
                        if (def.Evaluate != null)
                            foreach (var pair in def.Evaluate(ctx, node, input)) results[(node.Id, pair.Key)] = pair.Value;
                        var exit = Execute(node, input);
                        if (!outgoing.TryGetValue((node.Id, exit), out var edge)) break;
                        node = nodes[edge.ToNode];
                    }
                }
                catch (Exception ex)
                {
                    ctx.Halted = ctx.Operations > ctx.StepLimit;
                    errors.Add(new(ctx.Halted ? "step-limit" : "action-error", ex.Message, current?.Id));
                    if (ctx.Halted) { ctx.Events.Clear(); break; }
                }
                foreach (var (address, value) in results) output[$"{address.Item1}.{address.Item2}"] = value;
            }
        }
        return new() { Operations = ctx.Operations, Diagnostics = errors, Outputs = output, Trace = trace };
    }
}

public sealed class SceneGraphs
{
    private readonly Scene scene;
    private readonly Dictionary<EntityId, GraphInstance> instances = [];
    public event Action<EntityId, GraphRunResult>? Executed;
    public SceneGraphs(Scene scene, GraphNodeRegistry registry, Func<string, GraphDocument> load, Action<string> message)
    {
        this.scene = scene;
        foreach (var id in scene.EntityIds)
        {
            if (scene.GraphPath(id) is not { } path) continue;
            var doc = load(path);
            var report = doc.Validate(registry);
            if (!report.IsValid) throw new InvalidDataException($"{path}: {report.Diagnostics[0].Message}");
            instances.Add(id, new(doc, registry, new() { Owner = id, Scene = scene, Message = message }));
            instances[id].Send("event.start");
        }
    }
    public void Send(string key, EntityId? target = null)
    {
        foreach (var (id, instance) in instances)
            if (target == null || id == target) instance.Send(key);
    }
    public void Step()
    {
        foreach (var (id, instance) in instances)
        {
            if (!scene.Exists(id)) { instances.Remove(id); continue; }
            instance.Send("event.step");
            if (instance.Context.Events.Count > 0) { var result = instance.Flush(); Executed?.Invoke(id, result); }
        }
    }
}
public static class GraphSerializer
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    public static string Serialize(GraphDocument graph) => JsonSerializer.Serialize(graph, Options);
    public static GraphDocument Deserialize(string json)
    {
        var graph = JsonSerializer.Deserialize<GraphDocument>(json, Options) ?? throw new InvalidDataException("Graph JSON is empty.");
        if (graph.Version > GraphDocument.CurrentVersion) throw new InvalidDataException($"Unsupported graph version {graph.Version}.");
        if (graph.Version < 1 || graph.Nodes == null || graph.Connections == null || graph.Variables == null ||
            graph.Nodes.Any(n => n == null || string.IsNullOrEmpty(n.Id) || string.IsNullOrEmpty(n.Type) || n.Values == null ||
                !float.IsFinite(n.X) || !float.IsFinite(n.Y)) ||
            graph.Connections.Any(c => c == null || c.FromNode == null || c.FromPort == null || c.ToNode == null || c.ToPort == null))
            throw new InvalidDataException("Проверьте структуру узлов и связей файла .drgraph.");
        return graph;
    }
    public static void Save(GraphDocument graph, string path)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, Serialize(graph)); File.Move(temp, path, true); }
        finally { File.Delete(temp); }
    }
    public static GraphDocument Load(string path) => Deserialize(File.ReadAllText(path));
}
