using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public class MotionNodeTests
{
    [Fact]
    public void EditablePursuitUsesCustomTargetSpeedAndRadius()
    {
        var graph = GraphSerializer.Load(Path.Combine(AppContext.BaseDirectory, "CatMouse/Graphs/Cat.drgraph"));
        Assert.DoesNotContain(graph.Nodes, n => n.Type == "ai.chase");
        var scene = new Scene();
        var cat = scene.CreateEntity();
        var other = scene.CreateEntity(new(0, 3));
        scene.SetGraph(cat, "Cat.drgraph");
        graph.Nodes.Single(n => n.Id == "target").Values["target"] = other.ToString();
        graph.Nodes.Single(n => n.Id == "step").Values["a"] = 2.0;
        graph.Nodes.Single(n => n.Id == "near").Values["b"] = 2.25;
        var play = new SceneGraphs(scene, GraphNodeRegistry.CreateDefault(), _ => graph, _ => { }, TimeSpan.FromSeconds(.5));
        play.Step();
        Assert.Equal(Vector2.UnitY, scene.GetPositionValue(cat));
        Assert.Null(play.RoundResult);
        play.Step();
        Assert.Equal("Кот поймал мышку!", play.RoundResult);
        Assert.Equal(Vector2.UnitY, scene.GetPositionValue(cat));
    }

    [Fact]
    public void VectorPortsRejectScalarsAndZeroDirectionStaysFinite()
    {
        var graph = new GraphDocument();
        var registry = GraphNodeRegistry.CreateDefault();
        graph.AddNode("event.start", "go");
        graph.AddNode("constant.float", "scalar");
        graph.AddNode("vector.normalize", "direction");
        var make = graph.AddNode("vector.make", "xy");
        make.Values["x"] = 0; make.Values["y"] = 0;
        graph.AddNode("motion.offset", "move");
        graph.Connect("go", "exec", "move", "exec");
        graph.Connect("xy", "result", "direction", "vector");
        graph.Connect("direction", "result", "move", "delta");
        Assert.NotNull(registry.TryConnect(graph, new("scalar", "value", "move", "delta")));
        var scene = new Scene();
        var owner = scene.CreateEntity(Vector2.One);
        var result = new GraphInterpreter(registry).Run(graph, context: new() { Scene = scene, Owner = owner });
        Assert.True(result.Success);
        Assert.Equal(Vector2.Zero, result.Outputs["direction.result"]);
        Assert.Equal(Vector2.One, scene.GetPositionValue(owner));
    }
}
