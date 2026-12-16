using DespaiR.Core;
using System.Numerics;

namespace DespaiR.Core.Tests;

public sealed class GraphWorkflowTests
{
    private static GraphDocument Sample()
    {
        using var data = typeof(GraphWorkflowTests).Assembly.GetManifestResourceStream("DespaiR.Branch")!;
        using var reader = new StreamReader(data);
        return GraphSerializer.Deserialize(reader.ReadToEnd());
    }

    [Fact]
    public void TemplateRunsBothBranchesAtFixedStepAndDropsDeletedOwner()
    {
        var scene = new Scene();
        var id = scene.CreateEntity();
        scene.SetGraph(id, "Graphs/Branch.drgraph");
        var graph = Sample();
        var output = new List<string>();
        var registry = GraphNodeRegistry.CreateDefault();
        var play = new SceneGraphs(scene, registry, _ => graph, output.Add);
        var clock = new SimulationClock(TimeSpan.FromMilliseconds(10));
        clock.BeforeStep += play.Step;
        clock.Pause();
        play.Send("event.ui");
        clock.Advance(TimeSpan.FromSeconds(1), scene);
        Assert.Equal(Vector2.Zero, scene.GetPositionValue(id));
        clock.Step(scene);
        Assert.Equal(new Vector2(2, 0), scene.GetPositionValue(id));
        clock.Step(scene);
        Assert.Equal(new Vector2(2, 0), scene.GetPositionValue(id));
        graph.Variables["Можно двигаться"] = false;
        var replay = new SceneGraphs(scene, registry, _ => graph, output.Add);
        replay.Send("event.ui");
        replay.Step();
        Assert.Equal(["Движение запрещено"], output);
        replay.Send("event.ui");
        scene.DestroyEntity(id);
        replay.Step();
        Assert.Single(output);
    }

    [Fact]
    public void InvalidWireDoesNotRemoveGoodOneAndCyclesAreRejected()
    {
        var graph = Sample();
        var registry = GraphNodeRegistry.CreateDefault();
        var before = graph.Connections.ToArray();
        graph.AddNode("constant.string", "str");
        Assert.Equal("incompatible-port", registry.TryConnect(graph, new("str", "value", "check", "condition"))?.Code);
        Assert.Equal("incompatible-port", registry.TryConnect(graph, new("click", "exec", "message", "text"))?.Code);
        Assert.Equal("cycle", registry.TryConnect(graph, new("move", "completed", "check", "exec"))?.Code);
        Assert.Equal("bad-port", registry.TryConnect(graph, new("check", "condition", "move", "exec"))?.Code);
        Assert.Equal(before, graph.Connections);
        Assert.Null(registry.TryConnect(graph, new("click", "exec", "message", "exec")));
        Assert.Equal(4, graph.Connections.Count);
        Assert.Single(graph.Connections, c => c.FromNode == "click");
    }

    [Fact]
    public void QueueAndVariablesBelongToAnInstance()
    {
        var doc = new GraphDocument();
        doc.Variables["score"] = 0;
        doc.AddNode("event.ui", "start");
        doc.AddNode("variable.get", "read").Values["key"] = "score";
        doc.AddNode("math.add", "inc").Values["b"] = 1f;
        doc.AddNode("variable.set", "write").Values["key"] = "score";
        doc.AddNode("message", "display");
        doc.Connect("start", "exec", "write", "exec");
        doc.Connect("read", "value", "inc", "a");
        doc.Connect("inc", "result", "write", "value");
        doc.Connect("write", "completed", "display", "exec");
        doc.Connect("read", "value", "display", "text");
        var registry = GraphNodeRegistry.CreateDefault();
        Assert.True(doc.Validate(registry).IsValid);
        var scene = new Scene();
        var a = scene.CreateEntity();
        var b = scene.CreateEntity();
        scene.SetGraph(a, "score.drgraph"); scene.SetGraph(b, "score.drgraph");
        var messages = new List<string>();
        var runner = new SceneGraphs(scene, registry, _ => doc, messages.Add);
        runner.Send("event.ui", a);
        runner.Send("event.ui", a);
        runner.Send("event.ui", b);
        runner.Step();
        Assert.Equal(["1", "2", "1"], messages);
    }

    [Fact]
    public void ReadingActionOutputDoesNotRepeatOrPrematurelyInvokeAction()
    {
        var graph = new GraphDocument();
        graph.AddNode("event.start", "start");
        graph.AddNode("invoke.action", "action").Values["action"] = "counter";
        graph.AddNode("message", "out");
        graph.Connect("start", "exec", "out", "exec");
        graph.Connect("action", "result", "out", "text");
        var registry = GraphNodeRegistry.CreateDefault();
        int calls = 0;
        registry.RegisterAction("counter", _ => ++calls);
        var interpreter = new GraphInterpreter(registry);
        Assert.False(interpreter.Run(graph).Success);
        Assert.Equal(0, calls);
        graph.Connections.RemoveAt(0);
        graph.Connect("start", "exec", "action", "exec");
        graph.Connect("action", "completed", "out", "exec");
        Assert.True(interpreter.Run(graph).Success);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void EventLoopStopsOnlyOffendingInstance()
    {
        var g = new GraphDocument();
        g.AddNode("event.named", "start").Values["name"] = "loop";
        g.AddNode("invoke.action", "act").Values["action"] = "again";
        g.Connect("start", "exec", "act", "exec");
        var ctx = new GraphExecutionContext { StepLimit = 6 };
        var registry = GraphNodeRegistry.CreateDefault();
        registry.RegisterAction("again", _ => { ctx.Events.Enqueue("event.named:loop"); return null; });
        var result = new GraphInterpreter(registry).Run(g, "event.named:loop", ctx);
        Assert.Single(result.Diagnostics, d => d.Code == "step-limit");
        Assert.True(ctx.Halted);
        Assert.Empty(ctx.Events);
    }

    [Fact]
    public void GraphBindingSurvivesSceneHistoryAndReload()
    {
        var scene = new Scene();
        var h = new SceneHistory(scene);
        var owner = h.CreateEntity();
        Assert.Throws<ArgumentException>(() => h.SetGraph(owner, "../outside.drgraph"));
        h.SetGraph(owner, "Graphs/test.drgraph");
        h.Undo();
        Assert.Null(scene.GraphPath(owner));
        h.Redo();
        var copy = h.DuplicateEntity(owner);
        h.DeleteEntity(copy);
        h.Undo();
        Assert.Equal(scene.GraphPath(owner), scene.Clone().GraphPath(copy));
        string path = Path.GetTempFileName();
        try
        {
            SceneSerializer.Save(scene, path);
            Assert.Equal("Graphs/test.drgraph", SceneSerializer.Load(path).GraphPath(copy));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MissingMethodAndBadInputAreReportedBeforePlay()
    {
        var graph = new GraphDocument();
        graph.AddNode("invoke.action", "call").Values["action"] = "removed";
        graph.AddNode("branch", "bad").Values["condition"] = "not bool";
        var issues = graph.Validate().Diagnostics;
        Assert.Contains(issues, x => x.Code == "bad-value" && x.NodeId == "bad" && x.PortId == "condition");
        Assert.Contains(issues, x => x.Code == "missing-action" && x.NodeId == "call");
        Assert.Throws<InvalidDataException>(() => GraphSerializer.Deserialize("""{"Nodes":[null]}"""));
    }
}
