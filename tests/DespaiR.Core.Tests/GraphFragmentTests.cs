using DespaiR.Core;
namespace DespaiR.Core.Tests;

public class GraphFragmentTests
{
    [Fact]
    public void FragmentsKeepOnlyInternalLinksAndRemapVariablesWithoutOverwritingValues()
    {
        var source = new GraphDocument();
        source.Variables["speed"] = 5;
        source.Variables["other"] = true;
        var variable = source.AddNode("variable.get", "read");
        variable.Values["key"] = "speed";
        var op = source.AddNode("math.add", "add");
        op.X = 230;
        op.Values["b"] = 10;
        source.AddNode("message", "print");
        source.Connect("read", "value", "add", "a");
        source.Connect("add", "result", "print", "text");
        var part = GraphFragments.Capture(source, [variable, op]);
        op.Values["b"] = 20;
        Assert.Single(part.Connections);
        Assert.Single(part.Variables);
        var target = new GraphDocument();
        target.Variables["speed"] = true;
        var nodes = GraphFragments.Insert(target, part, 40, 200);
        Assert.Equal(270, nodes[1].X);
        Assert.Equal(200, nodes[1].Y);
        Assert.Equal("10", nodes[1].Values["b"]!.ToString());
        Assert.Equal("speed 2", nodes[0].Values["key"]!.ToString());
        Assert.True(target.Variables["speed"]!.GetValue<bool>());
        Assert.Equal(nodes[1].Id, Assert.Single(target.Connections).ToNode);
        Assert.True(target.Validate().IsValid);
        var next = GraphFragments.Insert(target, part, 40, 400);
        Assert.NotEqual(next[0].Id, nodes[0].Id);
        Assert.Equal("speed", part.Nodes[0].Values["key"]!.ToString());
    }

    [Fact]
    public void MalformedFragmentLeavesDestinationUnchanged()
    {
        var graph = new GraphDocument();
        var invalid = new GraphDocument();
        invalid.AddNode("event.start", "source");
        invalid.Connect("source", "exec", "missing", "exec");
        Assert.Throws<KeyNotFoundException>(() => GraphFragments.Insert(graph, invalid, 0, 0));
        Assert.Empty(graph.Nodes);
        Assert.Empty(graph.Connections);
    }
}
