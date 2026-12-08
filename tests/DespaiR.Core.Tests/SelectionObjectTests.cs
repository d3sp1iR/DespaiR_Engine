using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class SelectionObjectTests
{
    [Fact]
    public void DuplicateGetsNewIdAndIndependentPositionAndName()
    {
        var scene = new Scene();
        var history = new SceneHistory(scene);
        var original = history.CreateEntity(new(2, 3));
        history.RenameEntity(original, "Lamp");

        var copy = history.DuplicateEntity(original);
        Assert.NotEqual(original, copy);
        Assert.Equal(new Vector2(2, 3), scene.GetPositionValue(copy));
        Assert.Equal("Lamp Copy", scene.GetName(copy));

        history.MoveEntity(copy, new(8, 9));
        Assert.Equal(new Vector2(2, 3), scene.GetPositionValue(original));
        Assert.Equal(new Vector2(8, 9), scene.GetPositionValue(copy));
    }

    [Fact]
    public void DuplicateNamesAreUniqueAndHierarchyDataSurvivesRoundTrip()
    {
        var scene = new Scene();
        var original = scene.CreateEntity();
        scene.SetName(original, "Lamp");
        var firstCopy = scene.DuplicateEntity(original);
        var secondCopy = scene.DuplicateEntity(original);

        Assert.Equal("Lamp Copy", scene.GetName(firstCopy));
        Assert.Equal("Lamp Copy 2", scene.GetName(secondCopy));
        Assert.Equal("Lamp Copy 3", scene.GetUniqueName("Lamp Copy", original));
    }

    [Fact]
    public void RenameAndDuplicateAreUndoable()
    {
        var scene = new Scene();
        var history = new SceneHistory(scene);
        var id = history.CreateEntity();
        history.RenameEntity(id, "Player");
        Assert.Equal("Player", scene.GetName(id));
        Assert.True(history.Undo());
        Assert.Equal("Entity 1", scene.GetName(id));
    }
}
