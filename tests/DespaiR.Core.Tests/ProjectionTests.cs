using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class ProjectionTests
{
    private static readonly IsometricProjection Projection = new(64, 32);

    [Fact]
    public void Example_2_1_Is_32_48() => Assert.Equal(new Vector2(32, 48), Projection.Project(new(2, 1)));

    [Theory]
    [InlineData(-2, -1)]
    [InlineData(-2, 3)]
    [InlineData(0, 0)]
    [InlineData(127, 127)]
    public void Projection_RoundTrips_FractionalAndNegativeCoordinates(float x, float y)
    {
        var result = Projection.Unproject(Projection.Project(new(x, y)));
        Assert.Equal(x, result.X, 4);
        Assert.Equal(y, result.Y, 4);
    }

    [Theory]
    [InlineData(-2, -1)]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    public void Selection_Returns_Cell_Center(int x, int y)
    {
        var selected = Projection.SelectCell(Projection.Project(new(x, y)));
        Assert.Equal(new GridCoordinate(x, y), selected);
    }

    [Fact]
    public void Selection_Uses_FloorPlusHalf_On_Negative_Values()
    {
        Assert.Equal(new GridCoordinate(0, 0), Projection.SelectCell(Projection.Project(new(-0.49f, 0.49f))));
        Assert.Equal(new GridCoordinate(0, 1), Projection.SelectCell(Projection.Project(new(-0.5f, 0.5f))));
        Assert.Equal(new GridCoordinate(-2, 1), Projection.SelectCell(Projection.Project(new(-1.51f, 0.51f))));
    }

    [Fact]
    public void Diamond_Boundaries_Are_Deterministic()
    {
        Assert.Equal(new GridCoordinate(1, 0), Projection.SelectCell(Projection.Project(new(0.5f, 0))));
        Assert.Equal(new GridCoordinate(0, 1), Projection.SelectCell(Projection.Project(new(0, 0.5f))));
        Assert.Equal(new GridCoordinate(1, 0), Projection.SelectCell(Projection.Project(new(0.5f, -0.5f))));
    }

    [Fact]
    public void Invalid_Tile_Size_Is_Rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new IsometricProjection(0, 32));
        Assert.Throws<ArgumentOutOfRangeException>(() => new IsometricProjection(64, -1));
    }
}
