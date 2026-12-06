using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class SimulationTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(10);

    [Fact]
    public void CloneIsIndependentIncludingTileMapAndQueuedSimulationState()
    {
        var source = new Scene();
        var entity = source.CreateEntity(new(1, 2));
        source.TileMap[1, 1] = new TileCell(TileType.Tree);
        source.Enqueue(new MoveEntityCommand(entity, new(3, 4)));

        var runtime = source.Clone();
        runtime.SetPosition(entity, new(9, 9));
        runtime.TileMap[1, 1] = new TileCell(TileType.Grass);
        runtime.Simulate(Tick);

        Assert.Equal(new Vector2(1, 2), source.GetPositionValue(entity));
        Assert.Equal(TileType.Tree, source.TileMap[1, 1].Type);
        Assert.Equal(new Vector2(12, 13), runtime.GetPositionValue(entity));
        Assert.Equal(1, source.PendingCommandCount);
    }

    [Fact]
    public void EntityIdsRemainStableAndAreNotReused()
    {
        var scene = new Scene();
        var first = scene.CreateEntity(new(1, 2));
        var second = scene.CreateEntity();
        Assert.True(scene.DestroyEntity(first));
        var third = scene.CreateEntity();
        Assert.NotEqual(first, third);
        Assert.NotEqual(second, third);
        Assert.Equal(Vector2.Zero, scene.GetPosition(second).Value);
        Assert.False(scene.Exists(first));
        Assert.Throws<KeyNotFoundException>(() => scene.SetPosition(first, Vector2.Zero));
    }

    [Fact]
    public void CommandsWaitForStepAndExecuteInOrder()
    {
        var scene = new Scene();
        var entity = scene.CreateEntity();
        var clock = new SimulationClock(Tick);
        scene.Enqueue(new SetPositionCommand(entity, new(3, 4)));
        scene.Enqueue(new MoveEntityCommand(entity, new(2, -1)));
        Assert.Equal(0, clock.Advance(Tick / 2, scene));
        Assert.Equal(Vector2.Zero, scene.GetPosition(entity).Value);
        Assert.Equal(1, clock.Advance(Tick / 2, scene));
        Assert.Equal(new Vector2(5, 3), scene.GetPosition(entity).Value);
        Assert.Equal(0, scene.PendingCommandCount);
    }

    [Fact]
    public void PausedTimeIsIgnoredAndStepExecutesExactlyOnce()
    {
        var scene = new Scene();
        var entity = scene.CreateEntity();
        var clock = new SimulationClock(Tick);
        clock.Advance(Tick / 2, scene);
        clock.Pause();
        scene.Enqueue(new MoveEntityCommand(entity, Vector2.One));
        Assert.Equal(0, clock.Advance(TimeSpan.FromSeconds(1), scene));
        Assert.Equal(Vector2.Zero, scene.GetPosition(entity).Value);
        clock.Step(scene);
        Assert.Equal(Vector2.One, scene.GetPosition(entity).Value);
        Assert.Equal(1, clock.StepCount);
        Assert.Equal(Tick / 2, clock.AccumulatedTime);
        clock.Resume();
        Assert.Equal(1, clock.Advance(Tick / 2, scene));
        Assert.Equal(2, clock.StepCount);
        Assert.Throws<InvalidOperationException>(() => clock.Step(scene));
    }

    [Fact]
    public void EqualStepCountsProduceEqualPositionsRegardlessOfFrameTiming()
    {
        static Vector2 Run(TimeSpan[] frames)
        {
            var scene = new Scene();
            var entity = scene.CreateEntity();
            var clock = new SimulationClock(Tick);
            scene.Enqueue(new RepeatingMoveCommand(entity, 5));
            foreach (var frame in frames) clock.Advance(frame, scene);
            Assert.Equal(5, clock.StepCount);
            return scene.GetPosition(entity).Value;
        }

        var result = Run([Tick, Tick, Tick, Tick, Tick]);
        Assert.Equal(new Vector2(5, 10), result);
        Assert.Equal(result, Run([Tick / 2, Tick / 2, Tick * 3, Tick]));
    }

    [Fact]
    public void InvalidTimesAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SimulationClock(TimeSpan.Zero));
        var scene = new Scene();
        var clock = new SimulationClock(Tick);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(-Tick, scene));
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Simulate(-Tick));
    }

    private sealed record SetPositionCommand(EntityId Entity, Vector2 Value) : ISceneCommand
    {
        public void Execute(Scene scene, TimeSpan elapsed) => scene.SetPosition(Entity, Value);
    }

    private sealed record RepeatingMoveCommand(EntityId Entity, int Remaining) : ISceneCommand
    {
        public void Execute(Scene scene, TimeSpan elapsed)
        {
            new MoveEntityCommand(Entity, new(1, 2)).Execute(scene, elapsed);
            if (Remaining > 1) scene.Enqueue(this with { Remaining = Remaining - 1 });
        }
    }
}
