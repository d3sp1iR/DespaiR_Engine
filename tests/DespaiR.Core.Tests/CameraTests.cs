using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class CameraTests
{
    private static readonly IsometricProjection Projection = new(64, 32);

    [Fact]
    public void Camera_Transforms_Are_Inverses()
    {
        var camera = new Camera(new(1280, 720), new(640, 360), 2);
        var world = new Vector2(-32, 48);
        Assert.Equal(world, camera.ScreenToWorld(camera.WorldToScreen(world)));
    }

    [Fact]
    public void Camera_Selects_Cell_After_Pan_And_Zoom()
    {
        var camera = new Camera(new(1280, 720), new(640, 360));
        var cell = new Vector2(-2, 3);
        var screen = camera.CellToScreen(Projection, cell);
        Assert.Equal(new GridCoordinate(-2, 3), camera.SelectCell(Projection, screen));

        camera.Pan(new(100, -40));
        camera.ZoomAt(2, new(500, 300));
        screen = camera.CellToScreen(Projection, cell);
        Assert.Equal(new GridCoordinate(-2, 3), camera.SelectCell(Projection, screen));
    }

    [Fact]
    public void ZoomAt_Preserves_Anchor_World_Point()
    {
        var camera = new Camera(new(800, 600), new(400, 300));
        var anchor = new Vector2(123, 234);
        var before = camera.ScreenToWorld(anchor);
        camera.ZoomAt(3, anchor);
        Assert.Equal(before, camera.ScreenToWorld(anchor));
    }

    [Fact]
    public void Viewport_And_Zoom_Reject_Invalid_Values()
    {
        var camera = new Camera(new(1, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.SetViewport(new(0, 1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => camera.SetZoom(float.NaN));
    }
}
