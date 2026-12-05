using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class DepthSorterTests
{
    [Fact]
    public void Sorts_By_Foot_Y_Then_Stable_Id()
    {
        var result = DepthSorter.Sort(new[]
        {
            new RenderItem<string>("late", 10, 2),
            new RenderItem<string>("first", 5, 9),
            new RenderItem<string>("same-late", 10, 8),
            new RenderItem<string>("same-first", 10, 1)
        }).Select(x => x.Value).ToArray();

        Assert.Equal(new[] { "first", "same-first", "late", "same-late" }, result);
    }
}
