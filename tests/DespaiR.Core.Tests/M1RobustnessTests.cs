using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class M1RobustnessTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(10);

    [Fact]
    public void CommandsEnqueuedDuringStepWaitBehindExistingCommandsForNextStep()
    {
        var scene = new Scene();
        var events = new List<string>();
        scene.Enqueue(new ActionCommand((s, _) =>
        {
            events.Add("first");
            s.Enqueue(new ActionCommand((_, _) => events.Add("deferred")));
        }));
        scene.Enqueue(new ActionCommand((_, _) => events.Add("second")));

        scene.Simulate(Tick);
        Assert.Equal(new[] { "first", "second" }, events);
        Assert.Equal(1, scene.PendingCommandCount);
        scene.Simulate(Tick);
        Assert.Equal(new[] { "first", "second", "deferred" }, events);
        Assert.Equal(0, scene.PendingCommandCount);
    }

    [Fact]
    public void MultipleFixedStepsDeliverExactDurationAndPreserveRemainder()
    {
        var scene = new Scene();
        var durations = new List<TimeSpan>();
        ISceneCommand? command = null;
        command = new ActionCommand((s, elapsed) =>
        {
            durations.Add(elapsed);
            s.Enqueue(command!);
        });
        scene.Enqueue(command);
        var clock = new SimulationClock(Tick);

        Assert.Equal(3, clock.Advance(TimeSpan.FromTicks(37), scene));
        Assert.Equal(new[] { Tick, Tick, Tick }, durations);
        Assert.Equal(TimeSpan.FromTicks(7), clock.AccumulatedTime);
        Assert.Equal(3, clock.StepCount);
        Assert.Equal(1, clock.Advance(TimeSpan.FromTicks(3), scene));
        Assert.Equal(TimeSpan.Zero, clock.AccumulatedTime);
        Assert.Equal(4, durations.Count);
    }

    [Fact]
    public void RepeatedPausedStepsDoNotConsumeRemainderOrPausedElapsed()
    {
        var scene = new Scene();
        var clock = new SimulationClock(Tick);
        clock.Advance(TimeSpan.FromTicks(9), scene);
        clock.Pause();
        Assert.Equal(0, clock.Advance(TimeSpan.MaxValue, scene));
        clock.Step(scene);
        clock.Step(scene);
        Assert.Equal(2, clock.StepCount);
        Assert.Equal(TimeSpan.FromTicks(9), clock.AccumulatedTime);
        clock.Resume();
        Assert.Equal(1, clock.Advance(TimeSpan.FromTicks(1), scene));
        Assert.Equal(3, clock.StepCount);
    }

    [Fact]
    public void DestroyedEntityCannotBeMovedAndOtherEntitiesRemainIntact()
    {
        var scene = new Scene();
        var removed = scene.CreateEntity();
        var survivor = scene.CreateEntity(Vector2.One);
        Assert.True(scene.DestroyEntity(removed));
        Assert.False(scene.DestroyEntity(removed));
        Assert.False(scene.TryGetPosition(removed, out _));
        scene.Enqueue(new MoveEntityCommand(removed, Vector2.One));
        Assert.Throws<KeyNotFoundException>(() => scene.Simulate(Tick));
        Assert.Equal(Vector2.One, scene.GetPositionValue(survivor));
        Assert.Equal(1, scene.EntityCount);
        Assert.Equal(0, scene.PendingCommandCount);
    }

    [Fact]
    public void FailedCommandLeavesLaterCommandsQueuedAndClockTimeUnconsumed()
    {
        var scene = new Scene();
        var calls = 0;
        scene.Enqueue(new ActionCommand((_, _) => throw new InvalidOperationException()));
        scene.Enqueue(new ActionCommand((_, _) => calls++));
        var clock = new SimulationClock(Tick);

        Assert.Throws<InvalidOperationException>(() => clock.Advance(Tick, scene));
        Assert.Equal(1, scene.PendingCommandCount);
        Assert.Equal(Tick, clock.AccumulatedTime);
        Assert.Equal(0, clock.StepCount);
        Assert.Equal(1, clock.Advance(TimeSpan.Zero, scene));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void InvalidInputsDoNotChangePendingWorkOrClockState()
    {
        var scene = new Scene();
        var clock = new SimulationClock(Tick);
        scene.Enqueue(new ActionCommand((_, _) => { }));
        Assert.Throws<ArgumentNullException>(() => scene.Enqueue(null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => scene.Simulate(TimeSpan.FromTicks(-1)));
        Assert.Throws<ArgumentNullException>(() => clock.Advance(Tick, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Advance(TimeSpan.FromTicks(-1), scene));
        Assert.Throws<InvalidOperationException>(() => clock.Step(scene));
        Assert.Equal(1, scene.PendingCommandCount);
        Assert.Equal(TimeSpan.Zero, clock.AccumulatedTime);
        Assert.Equal(0, clock.StepCount);
    }

    private sealed record ActionCommand(Action<Scene, TimeSpan> Action) : ISceneCommand
    {
        public void Execute(Scene scene, TimeSpan elapsed) => Action(scene, elapsed);
    }
}
