namespace DespaiR.Core;

public enum TileType
{
    Empty = 0,
    Grass = 1,
    Tree = 2,
    Hero = 3
}

public readonly record struct TileCell(TileType Type)
{
    public int Id => (int)Type;
    public static TileCell Empty => new(TileType.Empty);
}

public sealed class TileMap
{
    private readonly TileCell[] cells;

    public TileMap(int width = 32, int height = 24)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        Width = width;
        Height = height;
        cells = new TileCell[width * height];
    }

    public int Width { get; }
    public int Height { get; }

    public TileCell this[int x, int y]
    {
        get => cells[GetIndex(x, y)];
        set => cells[GetIndex(x, y)] = value;
    }

    public bool Contains(int x, int y) => x >= 0 && x < Width && y >= 0 && y < Height;

    public TileCell Get(int x, int y) => this[x, y];
    public void Set(int x, int y, TileCell cell) => this[x, y] = cell;

    /// <summary>Creates an independent copy of the tile data.</summary>
    public TileMap Clone()
    {
        var copy = new TileMap(Width, Height);
        Array.Copy(cells, copy.cells, cells.Length);
        return copy;
    }

    internal IEnumerable<(int X, int Y, TileCell Cell)> Enumerate()
    {
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                if (this[x, y].Type != TileType.Empty)
                    yield return (x, y, this[x, y]);
    }

    private int GetIndex(int x, int y)
    {
        if (!Contains(x, y)) throw new ArgumentOutOfRangeException($"({x},{y})");
        return y * Width + x;
    }
}
