using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class SceneHistoryTests
{
    [Fact]
    public void CreateDeleteMoveUndoRedoPreserveStableIds()
    {
        var scene = new Scene();
        var history = new SceneHistory(scene);
        var id = history.CreateEntity(new(1, 2));
        history.MoveEntity(id, new(3, 4));
        Assert.True(history.Undo());
        Assert.Equal(new Vector2(1, 2), scene.GetPositionValue(id));
        Assert.True(history.Redo());
        Assert.Equal(new Vector2(3, 4), scene.GetPositionValue(id));

        Assert.True(history.DeleteEntity(id));
        Assert.True(history.Undo());
        Assert.True(scene.Exists(id));
        Assert.True(history.Redo());
        Assert.False(scene.Exists(id));
        Assert.True(history.Undo());
        Assert.Equal(id, scene.EntityIds.Single());
    }

    [Fact]
    public void NewEditAfterUndoStartsNewHistoryBranch()
    {
        var scene = new Scene();
        var history = new SceneHistory(scene);
        var id = history.CreateEntity();
        history.MoveEntity(id, new(1, 0));
        Assert.True(history.Undo());
        history.MoveEntity(id, new(2, 0));
        Assert.False(history.CanRedo);
        Assert.True(history.Undo());
        Assert.Equal(Vector2.Zero, scene.GetPositionValue(id));
    }

    [Fact]
    public void RepeatCreateAllocatesNewStableIdAndCancellationDoesNotChangeScene()
    {
        var scene = new Scene();
        var history = new SceneHistory(scene);
        var first = history.CreateEntity(new(5, 6));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.Throws<OperationCanceledException>(() => history.CreateEntity(cancellationToken: cancelled.Token));
        Assert.Equal(1, scene.EntityCount);

        Assert.True(history.Repeat());
        var ids = scene.EntityIds.OrderBy(x => x).ToArray();
        Assert.Equal(new[] { first, new EntityId(first.Value + 1) }, ids);
        Assert.Equal(new Vector2(5, 6), scene.GetPositionValue(ids[1]));
    }
}
