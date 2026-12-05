using System.Numerics;

namespace DespaiR.Core;

/// <summary>Camera transform for an isometric world. Position is the screen-space location of the world origin.</summary>
public sealed class Camera
{
    public Vector2 Position { get; set; }
    public float Zoom { get; set; } = 1f;
    public Vector2 ViewportSize { get; private set; }

    public Camera(Vector2 viewportSize, Vector2? position = null, float zoom = 1f)
    {
        SetViewport(viewportSize);
        Position = position ?? viewportSize / 2f;
        SetZoom(zoom);
    }

    public void SetViewport(Vector2 viewportSize)
    {
        if (!float.IsFinite(viewportSize.X) || !float.IsFinite(viewportSize.Y) || viewportSize.X <= 0 || viewportSize.Y <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewportSize));
        ViewportSize = viewportSize;
    }

    public void SetZoom(float zoom)
    {
        if (!float.IsFinite(zoom) || zoom <= 0) throw new ArgumentOutOfRangeException(nameof(zoom));
        Zoom = zoom;
    }

    public Vector2 WorldToScreen(Vector2 world) => Position + world * Zoom;
    public Vector2 ScreenToWorld(Vector2 screen) => (screen - Position) / Zoom;
    public Vector2 CellToScreen(IsometricProjection projection, Vector2 cell) => WorldToScreen(projection.Project(cell));
    public GridCoordinate SelectCell(IsometricProjection projection, Vector2 screen) => projection.SelectCell(ScreenToWorld(screen));

    /// <summary>Moves the camera so the given world point remains under the specified screen point.</summary>
    public void Pan(Vector2 screenDelta) => Position += screenDelta;

    /// <summary>Changes zoom around a screen anchor without moving the world point under it.</summary>
    public void ZoomAt(float zoom, Vector2 screenAnchor)
    {
        var worldAtAnchor = ScreenToWorld(screenAnchor);
        SetZoom(zoom);
        Position = screenAnchor - worldAtAnchor * Zoom;
    }
}
