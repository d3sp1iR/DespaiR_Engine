using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Graphics2D;

public sealed class IsometricGrid
{
    public const int DefaultColumns = 16;
    public const int DefaultRows = 16;

    public int Columns { get; }
    public int Rows { get; }
    public IsometricProjection Projection { get; }

    public IsometricGrid(int columns = DefaultColumns, int rows = DefaultRows, float tileWidth = 64f, float tileHeight = 32f)
    {
        if (columns <= 0) throw new ArgumentOutOfRangeException(nameof(columns));
        if (rows <= 0) throw new ArgumentOutOfRangeException(nameof(rows));
        Columns = columns;
        Rows = rows;
        Projection = new IsometricProjection(tileWidth, tileHeight);
    }

    public (int X, int Y)? ScreenToGrid(Vector2 screen, Camera camera)
    {
        var cell = camera.SelectCell(Projection, screen);
        return cell.X >= 0 && cell.X < Columns && cell.Y >= 0 && cell.Y < Rows ? (cell.X, cell.Y) : null;
    }

    public Vector2[] TileCorners(int x, int y, Camera camera)
    {
        var center = camera.CellToScreen(Projection, new Vector2(x, y));
        float halfWidth = Projection.TileWidth / 2f * camera.Zoom;
        float halfHeight = Projection.TileHeight / 2f * camera.Zoom;
        return [center + new Vector2(0, -halfHeight), center + new Vector2(halfWidth, 0),
            center + new Vector2(0, halfHeight), center + new Vector2(-halfWidth, 0)];
    }
}
