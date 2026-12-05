using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class MovementTests
{
    [Fact]
    public void MoveTowardsAdvancesOnFixedStepsAndClampsAtTarget()
    {
        var scene = new Scene();
        var hero = scene.CreateEntity(Vector2.Zero);

        scene.MoveTowards(hero, new Vector2(1, 0), 2f);
        scene.Simulate(TimeSpan.FromMilliseconds(100));
        Assert.Equal(new Vector2(.2f, 0), scene.GetPositionValue(hero));
        scene.Simulate(TimeSpan.FromMilliseconds(400));
        Assert.Equal(new Vector2(1, 0), scene.GetPositionValue(hero));
        Assert.False(scene.IsMoving(hero));
    }

    [Fact]
    public void NewDestinationReplacesPreviousDestinationSafely()
    {
        var scene = new Scene();
        var hero = scene.CreateEntity(Vector2.Zero);

        scene.MoveTowards(hero, new Vector2(10, 0), 1f);
        scene.Simulate(TimeSpan.FromMilliseconds(100));
        scene.MoveTowards(hero, new Vector2(0, 1), 1f);
        scene.Simulate(TimeSpan.FromMilliseconds(1100));

        Assert.Equal(new Vector2(0, 1), scene.GetPositionValue(hero));
    }
}
