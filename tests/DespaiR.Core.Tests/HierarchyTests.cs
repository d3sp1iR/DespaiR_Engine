using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public class HierarchyTests
{
    [Fact]
    public void ReparentPreservesWorldPoseAndParentTransformsAffectEachDescendantOnce()
    {
        var scene = new Scene();
        var h = new SceneHistory(scene);
        var parent = h.CreateGroup("Door", new(10, 3));
        var branch = h.CreateGroup("Hinge", new(12, 7));
        var lamp = h.CreateEntity(new(14, 7));
        h.Reparent([lamp], branch);
        h.SetAppearance(parent, new(Scale: 2));
        h.Reparent([branch, lamp], parent);
        Assert.Equal(new Vector2(1, 2), scene.LocalPose(branch).Position);
        Assert.Equal(new Vector2(14, 7), scene.GetPositionValue(lamp));
        Assert.Equal(branch, scene.Parent(lamp));
        h.SetAppearance(parent, new(Scale: 2, Rotation: 90));
        Assert.Equal(new Vector2(6, 7), scene.GetPositionValue(lamp));
        var moving = h.CreateEntity(new(17, 18));
        var world = scene.WorldPose(moving);
        h.Reparent([moving], parent);
        Assert.Equal(world, scene.WorldPose(moving));
        Assert.Equal(world, scene.LocalPose(moving).Under(scene.WorldPose(parent)));
        h.MoveEntity(parent, new(11, 3));
        Assert.Equal(new Vector2(7, 7), scene.GetPositionValue(lamp));
        Assert.True(h.Undo());
        Assert.Equal(new Vector2(6, 7), scene.GetPositionValue(lamp));
        Assert.Single(scene.SelectionRoots([lamp, parent, branch]));
    }

    [Fact]
    public void MoveMultipleSiblingsInTreeOrderAndUndoIncludingPreviousIndices()
    {
        var s = new Scene();
        var h = new SceneHistory(s);
        var a = h.CreateEntity(); var b = h.CreateEntity(); var c = h.CreateEntity(); var d = h.CreateEntity();
        h.Reparent([c, a], gap: 4);
        Assert.Equal([b, d, a, c], s.Children().ToArray());
        int count = h.UndoCount;
        h.Reparent([a, c], gap: 2);
        Assert.Equal(count, h.UndoCount);
        h.Undo();
        Assert.Equal([a, b, c, d], s.Children().ToArray());
        h.Redo();
        Assert.Equal([b, d, a, c], s.Children().ToArray());
        h.Reparent([a, b], c);
        Assert.Equal([b, a], s.Children(c).ToArray());
        h.Undo();
        Assert.Equal([b, d, a, c], s.Children().ToArray());
    }

    [Fact]
    public void CycleRejectedBeforeFirstChangeAndRedoPreserved()
    {
        var s = new Scene();
        var h = new SceneHistory(s);
        var first = h.CreateEntity();
        var parent = h.CreateGroup("Parent", default);
        var child = h.CreateEntity();
        h.Reparent([child], parent);
        h.MoveEntity(parent, Vector2.One);
        h.Undo();
        Assert.Throws<InvalidOperationException>(() => h.Reparent([first, parent], child));
        Assert.Equal([first, parent], s.Children().ToArray());
        Assert.True(h.Redo());
        Assert.Equal(Vector2.One, s.GetPositionValue(child));
    }

    [Fact]
    public void BranchDeletionAndDuplicationRestoreExactOrderAndBindings()
    {
        var s = new Scene();
        var h = new SceneHistory(s);
        var parent = h.CreateGroup("Gate", new(2, 4));
        var left = h.CreateEntity();
        var right = h.CreateEntity();
        h.RenameEntity(left, "Lamp"); h.RenameEntity(right, "Lamp");
        h.SetGraph(right, "Graphs/On.drgraph");
        h.SetAppearance(right, new("Assets/Light.png", Collider: new()));
        h.SetActive(right, false);
        h.Reparent([left, right], parent);
        var copy = h.DuplicateEntity(parent);
        var children = s.Children(copy).ToArray();
        Assert.Equal(2, children.Length);
        Assert.DoesNotContain(left, children);
        Assert.Equal(s.GraphPath(right), s.GraphPath(children[1]));
        Assert.Equal(s.Appearance(right), s.Appearance(children[1]));
        Assert.False(s.Active(children[1]));
        h.DeleteEntity(parent);
        Assert.False(s.Exists(left));
        h.Undo();
        Assert.Equal([parent, copy], s.Children().ToArray());
        Assert.Equal([left, right], s.Children(parent).ToArray());
        h.Undo();
        Assert.False(s.Exists(children[0]));
        h.Redo();
        Assert.Equal(children, s.Children(copy).ToArray());
        var play = s.Clone();
        play.DestroyEntity(copy);
        Assert.True(s.Exists(children[1]));
        Assert.False(play.Exists(children[1]));
    }

    [Fact]
    public void HierarchyRoundTripAndInactiveGraphAndCollider()
    {
        var scene = new Scene();
        var h = new SceneHistory(scene);
        var actor = h.CreateEntity();
        var wall = h.CreateEntity(new(2, 0));
        h.SetAppearance(actor, new(Collider: new()));
        h.SetAppearance(wall, new(Collider: new()));
        h.SetGraph(wall, "Graphs/Wall.drgraph");
        var group = h.CreateGroup("Wall", default, index: 0);
        h.Reparent([wall], group);
        h.SetActive(group, false);
        string file = Path.GetTempFileName();
        try
        {
            SceneSerializer.Save(scene, file);
            var reloaded = SceneSerializer.Load(file);
            Assert.Equal([group, actor], reloaded.Children().ToArray());
            Assert.True(reloaded.IsGroup(group));
            Assert.True(reloaded.ActiveSelf(wall));
            Assert.False(reloaded.Active(wall));
            new SceneGraphs(reloaded, GraphNodeRegistry.CreateDefault(), _ => throw new Exception("inactive script"), _ => { }).Step();
            Assert.Equal(new Vector2(3, 0), reloaded.MoveWithCollisions(actor, new(3, 0)));
        }
        finally { File.Delete(file); }
    }

    [Theory]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("42")]
    public void BrokenHierarchyFailsCleanly(string parent)
    {
        string file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, $$$"""
            {"format":"despair.scene","version":3,"entities":[
              {"id":"1","parent":"{{{parent}}}","position":{"x":0,"y":0}},
              {"id":"2","parent":"1","position":{"x":0,"y":0}}]}
            """);
            Assert.Throws<SceneSerializationException>(() => SceneSerializer.Load(file));
        }
        finally { File.Delete(file); }
    }
}
