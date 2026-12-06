using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class TileMapTests
{
    [Fact]
    public void TileMapRoundTripsWithEntities()
    {
        var path = Path.Combine(Path.GetTempPath(), $"despair-map-{Guid.NewGuid():N}.json");
        try
        {
            var scene = new Scene();
            scene.TileMap[2, 3] = new TileCell(TileType.Tree);
            scene.TileMap[4, 1] = new TileCell(TileType.Hero);
            SceneSerializer.Save(scene, path);
            var loaded = SceneSerializer.Load(path);
            Assert.Equal(TileType.Tree, loaded.TileMap[2, 3].Type);
            Assert.Equal(TileType.Hero, loaded.TileMap[4, 1].Type);
            Assert.Equal(scene.TileMap.Width, loaded.TileMap.Width);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void PaintStrokeUndoesAsOneOperation()
    {
        var scene = new Scene();
        var history = new SceneHistory(scene);
        history.PaintStroke([(0, 0, TileType.Grass), (1, 0, TileType.Tree), (2, 0, TileType.Hero)]);
        Assert.Equal(1, history.UndoCount);
        Assert.True(history.Undo());
        Assert.Equal(TileType.Empty, scene.TileMap[0, 0].Type);
        Assert.Equal(TileType.Empty, scene.TileMap[2, 0].Type);
    }
}
