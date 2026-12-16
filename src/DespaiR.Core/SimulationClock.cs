namespace DespaiR.Core;

/// <summary>Accumulates real time and advances a scene in fixed-size steps.</summary>
public sealed class SimulationClock
{
    private long accumulatedTicks;

    public SimulationClock(TimeSpan fixedTimeStep)
    {
        if (fixedTimeStep <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(fixedTimeStep));
        FixedTimeStep = fixedTimeStep;
    }

    public event Action? BeforeStep;
    public TimeSpan FixedTimeStep { get; }
    public bool IsPaused { get; private set; }
    public long StepCount { get; private set; }
    public TimeSpan AccumulatedTime => TimeSpan.FromTicks(accumulatedTicks);

    public void Pause() => IsPaused = true;
    public void Resume() => IsPaused = false;

    /// <summary>Advances all accumulated steps. Time received while paused is ignored.</summary>
    public int Advance(TimeSpan elapsed, Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (IsPaused) return 0;

        accumulatedTicks = checked(accumulatedTicks + elapsed.Ticks);
        var steps = 0;
        while (accumulatedTicks >= FixedTimeStep.Ticks)
        {
            BeforeStep?.Invoke();
            scene.Simulate(FixedTimeStep);
            accumulatedTicks -= FixedTimeStep.Ticks;
            StepCount++;
            steps = checked(steps + 1);
        }
        return steps;
    }

    /// <summary>Executes exactly one step while paused, without consuming accumulated time.</summary>
    public void Step(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (!IsPaused) throw new InvalidOperationException("Single stepping requires a paused clock.");
        BeforeStep?.Invoke();
        scene.Simulate(FixedTimeStep);
        StepCount++;
    }
}
