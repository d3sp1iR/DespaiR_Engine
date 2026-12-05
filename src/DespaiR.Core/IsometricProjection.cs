using System.Numerics;

namespace DespaiR.Core;

/// <summary>Converts fractional cell coordinates to and from an isometric diamond.</summary>
public readonly struct IsometricProjection : IEquatable<IsometricProjection>
{
    public float TileWidth { get; }
    public float TileHeight { get; }

    public IsometricProjection(float tileWidth, float tileHeight)
    {
        if (!float.IsFinite(tileWidth) || tileWidth <= 0) throw new ArgumentOutOfRangeException(nameof(tileWidth));
        if (!float.IsFinite(tileHeight) || tileHeight <= 0) throw new ArgumentOutOfRangeException(nameof(tileHeight));
        TileWidth = tileWidth;
        TileHeight = tileHeight;
    }

    public Vector2 Project(Vector2 cell) => new(
        (cell.X - cell.Y) * TileWidth / 2f,
        (cell.X + cell.Y) * TileHeight / 2f);

    public Vector2 Unproject(Vector2 world) => new(
        world.Y / TileHeight + world.X / TileWidth,
        world.Y / TileHeight - world.X / TileWidth);

    /// <summary>Returns the cell selected by a point, using floor(value + 0.5) as specified by the engine contract.</summary>
    public GridCoordinate SelectCell(Vector2 world)
    {
        var cell = Unproject(world);
        return new GridCoordinate(FloorHalf(cell.X), FloorHalf(cell.Y));
    }

    public float Depth(Vector2 cell) => (cell.X + cell.Y) * TileHeight / 2f;

    private static int FloorHalf(float value) => checked((int)MathF.Floor(value + 0.5f));
    public bool Equals(IsometricProjection other) => TileWidth.Equals(other.TileWidth) && TileHeight.Equals(other.TileHeight);
    public override bool Equals(object? obj) => obj is IsometricProjection other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(TileWidth, TileHeight);
    public static bool operator ==(IsometricProjection left, IsometricProjection right) => left.Equals(right);
    public static bool operator !=(IsometricProjection left, IsometricProjection right) => !left.Equals(right);
}

public readonly record struct GridCoordinate(int X, int Y)
{
    public Vector2 ToVector2() => new(X, Y);
}
