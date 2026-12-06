using System.Text.Json.Nodes;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class GraphTests
{
    [Fact]
    public void ValidateReportsUnknownMissingIncompatibleAndCycle()
    {
        var registry = GraphNodeRegistry.CreateDefault();
        var unknown = new GraphDocument { Nodes = [new GraphNode { Id = "unknown", Type = "no.such.node" }] };
        Assert.Contains("unknown-node", unknown.Validate(registry).Diagnostics.Select(x => x.Code));

        var missing = new GraphDocument { Nodes = [new GraphNode { Id = "math", Type = "math.add" }] };
        Assert.Equal(2, missing.Validate(registry).Diagnostics.Count(x => x.Code == "missing-port"));

        var incompatible = new GraphDocument
        {
            Nodes = [new GraphNode { Id = "i", Type = "constant.int" }, new GraphNode { Id = "s", Type = "invoke.action", Values = { ["action"] = JsonValue.Create("noop") } }],
            Connections = [new("i", "value", "s", "action")]
        };
        Assert.Contains("incompatible-port", incompatible.Validate(registry).Diagnostics.Select(x => x.Code));

        var cycle = new GraphDocument
        {
            Nodes = [new GraphNode { Id = "a", Type = "event.start" }, new GraphNode { Id = "b", Type = "event.step" }],
            Connections = [new("a", "exec", "b", "exec"), new("b", "exec", "a", "exec")]
        };
        Assert.Contains("cycle", cycle.Validate(registry).Diagnostics.Select(x => x.Code));
    }

    [Fact]
    public void ExecutesArithmeticDeterministically()
    {
        var graph = new GraphDocument
        {
            Nodes = [
                new GraphNode { Id = "start", Type = "event.start" },
                new GraphNode { Id = "add", Type = "math.add", Values = { ["a"] = JsonValue.Create(2f), ["b"] = JsonValue.Create(3f) } },
                new GraphNode { Id = "sink", Type = "test.sink" }
            ],
            Connections = [new("start", "exec", "sink", "exec"), new("add", "result", "sink", "value")]
        };
        var registry = GraphNodeRegistry.CreateDefault();
        registry.Register(new GraphNodeDefinition { Type = "test.sink", Ports = [new("exec", "exec", GraphValueType.Exec, GraphPortDirection.Input), new("value", "value", GraphValueType.Float, GraphPortDirection.Input)], Evaluate = (_, _, values) => new Dictionary<string, object?> { ["captured"] = values["value"] } });

        var result = new GraphInterpreter(registry).Run(graph);

        Assert.True(result.Success);
        Assert.Equal(5d, result.Outputs["sink.captured"]);
    }

    [Fact]
    public void BranchExecutesOnlySelectedPathAndAction()
    {
        var graph = new GraphDocument
        {
            Nodes = [new GraphNode { Id = "start", Type = "event.start" }, new GraphNode { Id = "branch", Type = "branch", Values = { ["condition"] = JsonValue.Create(true) } },
                new GraphNode { Id = "yes", Type = "invoke.action", Values = { ["action"] = JsonValue.Create("yes") } }, new GraphNode { Id = "no", Type = "invoke.action", Values = { ["action"] = JsonValue.Create("no") } }],
            Connections = [new("start", "exec", "branch", "exec"), new("branch", "true", "yes", "exec"), new("branch", "false", "no", "exec")]
        };
        var registry = GraphNodeRegistry.CreateDefault();
        var calls = new List<string>();
        registry.RegisterAction("yes", _ => { calls.Add("yes"); return null; });
        registry.RegisterAction("no", _ => { calls.Add("no"); return null; });

        Assert.True(new GraphInterpreter(registry).Run(graph).Success);
        Assert.Equal(["yes"], calls);
    }

    [Fact]
    public void EnforcesStepLimit()
    {
        var graph = new GraphDocument { Nodes = [new GraphNode { Id = "start", Type = "event.start" }, new GraphNode { Id = "first", Type = "invoke.action", Values = { ["action"] = JsonValue.Create("noop") } }, new GraphNode { Id = "second", Type = "invoke.action", Values = { ["action"] = JsonValue.Create("noop") } }], Connections = [new("start", "exec", "first", "exec"), new("first", "completed", "second", "exec")] };
        var registry = GraphNodeRegistry.CreateDefault();
        registry.RegisterAction("noop", _ => null);
        var context = new GraphExecutionContext { StepLimit = 1 };
        var result = new GraphInterpreter(registry).Run(graph, context: context);
        Assert.Contains("step-limit", result.Diagnostics.Select(x => x.Code));
    }

    [Fact]
    public void SerializeRoundTripPreservesGraph()
    {
        var graph = new GraphDocument { Id = "graph", Nodes = [new GraphNode { Id = "start", Type = "event.start", X = 1.5f, Values = { ["label"] = JsonValue.Create("hello") } }], Variables = { ["count"] = JsonValue.Create(4) } };
        var loaded = GraphSerializer.Deserialize(GraphSerializer.Serialize(graph));
        Assert.Equal(graph.Id, loaded.Id);
        Assert.Equal(graph.Nodes[0].X, loaded.Nodes[0].X);
        Assert.Equal("hello", loaded.Nodes[0].Values["label"]?.GetValue<string>());
        Assert.Equal(4, loaded.Variables["count"]?.GetValue<int>());
    }
}
