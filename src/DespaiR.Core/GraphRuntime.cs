using System.Text.Json;
using System.Text.Json.Serialization;

namespace DespaiR.Core;

public sealed class GraphExecutionContext
{
    public Dictionary<string, object?> Variables { get; } = new(StringComparer.Ordinal);
    public Queue<string> Events { get; } = new();
    public int Operations { get; internal set; }
    public int StepLimit { get; init; } = 1000;
    public object? Owner { get; init; }
}
public sealed class GraphRunResult
{
    public bool Success => Diagnostics.Count == 0;
    public IReadOnlyList<GraphDiagnostic> Diagnostics { get; init; } = [];
    public IReadOnlyDictionary<string, object?> Outputs { get; init; } = new Dictionary<string, object?>();
    public int Operations { get; init; }
}
public sealed class GraphInterpreter
{
    private readonly GraphNodeRegistry registry;
    public GraphInterpreter(GraphNodeRegistry? registry = null) => this.registry = registry ?? GraphNodeRegistry.CreateDefault();
    public GraphRunResult Run(GraphDocument graph, string eventType = "event.start", GraphExecutionContext? context = null)
    {
        var validation = graph.Validate(registry);
        if (!validation.IsValid) return new() { Diagnostics = validation.Diagnostics };
        var ctx = context ?? new GraphExecutionContext();
        var diagnostics = new List<GraphDiagnostic>(); var outputs = new Dictionary<string, object?>();
        var nodes = graph.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var queue = new Queue<(string Node, string Port)>();
        foreach (var n in graph.Nodes.Where(n => n.Type == eventType).OrderBy(n => n.Id)) queue.Enqueue((n.Id, "exec"));
        var incoming = graph.Connections.GroupBy(c => (c.ToNode, c.ToPort)).ToDictionary(g => g.Key, g => g.First());
        var values = new Dictionary<(string, string), object?>();
        var evaluating = new HashSet<string>(StringComparer.Ordinal);
        object? Resolve(string nodeId, string port)
        {
            if (values.TryGetValue((nodeId, port), out var cached)) return cached;
            if (!nodes.TryGetValue(nodeId, out var source) || !registry.TryGet(source.Type, out var sourceDef)) return null;
            if (!evaluating.Add(nodeId)) return null;
            var sourceInput = new Dictionary<string, object?>();
            foreach (var sourcePort in sourceDef.Ports.Where(p => p.Direction == GraphPortDirection.Input))
            {
                if (incoming.TryGetValue((nodeId, sourcePort.Id), out var sourceConnection))
                    sourceInput[sourcePort.Id] = Resolve(sourceConnection.FromNode, sourceConnection.FromPort);
                else if (source.Values.TryGetValue(sourcePort.Id, out var configured))
                    sourceInput[sourcePort.Id] = configured?.Deserialize(sourcePort.Type switch
                    {
                        GraphValueType.Bool => typeof(bool),
                        GraphValueType.Int => typeof(int),
                        GraphValueType.Float => typeof(float),
                        GraphValueType.String => typeof(string),
                        _ => typeof(object)
                    });
            }
            if (sourceDef.Evaluate is not null)
                foreach (var pair in sourceDef.Evaluate(ctx, source, sourceInput)) values[(nodeId, pair.Key)] = pair.Value;
            evaluating.Remove(nodeId);
            return values.GetValueOrDefault((nodeId, port));
        }
        while (queue.Count > 0)
        {
            if (++ctx.Operations > ctx.StepLimit) { diagnostics.Add(new("step-limit", $"Operation limit {ctx.StepLimit} exceeded.")); break; }
            var (id, entry) = queue.Dequeue(); if (!nodes.TryGetValue(id, out var node) || !registry.TryGet(node.Type, out var def)) continue;
            var input = new Dictionary<string, object?>();
            foreach (var p in def.Ports.Where(p => p.Direction == GraphPortDirection.Input))
            {
                if (incoming.TryGetValue((id, p.Id), out var c))
                    input[p.Id] = Resolve(c.FromNode, c.FromPort);
                else if (node.Values.TryGetValue(p.Id, out var configured))
                    input[p.Id] = configured?.Deserialize(p.Type switch
                    {
                        GraphValueType.Bool => typeof(bool),
                        GraphValueType.Int => typeof(int),
                        GraphValueType.Float => typeof(float),
                        GraphValueType.String => typeof(string),
                        _ => typeof(object)
                    });
            }
            if (def.Evaluate is not null) foreach (var pair in def.Evaluate(ctx, node, input)) { values[(id, pair.Key)] = pair.Value; outputs[$"{id}.{pair.Key}"] = pair.Value; }
            if (node.Type == "invoke.action")
            {
                var key = input.TryGetValue("action", out var action) ? action?.ToString() : null;
                if (key is null || !registry.TryAction(key, out var callback)) { diagnostics.Add(new("missing-action", $"Action '{key ?? ""}' is not registered.", id, "action")); continue; }
                try { var result = callback(input); values[(id, "result")] = result; outputs[$"{id}.result"] = result; }
                catch (Exception ex) { diagnostics.Add(new("action-error", ex.Message, id, "action")); continue; }
            }
            foreach (var c in graph.Connections.Where(c => c.FromNode == id).OrderBy(c => c.ToNode).ThenBy(c => c.ToPort))
            {
                if (node.Type == "branch")
                {
                    var condition = input.TryGetValue("condition", out var value) && value is bool flag && flag;
                    if (c.FromPort != (condition ? "true" : "false")) continue;
                }
                else if (node.Type == "invoke.action" && c.FromPort != "completed") continue;
                else if (!values.ContainsKey((id, c.FromPort)) && c.FromPort != "exec") continue;
                if (c.FromPort == "exec" || node.Type is "event.start" or "event.step" or "event.ui" or "event.named" || node.Type == "branch" || node.Type == "invoke.action") queue.Enqueue((c.ToNode, c.ToPort));
            }
        }
        return new() { Diagnostics = diagnostics, Outputs = outputs, Operations = ctx.Operations };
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
        return graph;
    }
    public static void Save(GraphDocument graph, string path) { var temp = path + ".tmp"; File.WriteAllText(temp, Serialize(graph)); File.Move(temp, path, true); }
    public static GraphDocument Load(string path) => Deserialize(File.ReadAllText(path));
}
