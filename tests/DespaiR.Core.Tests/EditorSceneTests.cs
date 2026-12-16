using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class EditorSceneTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ImportedSpriteRoundTripsAsOneEdit(bool flat)
    {
        var scene = new Scene { Orthogonal = flat };
        var h = new SceneHistory(scene);
        var id = h.CreateEntity(new(3.25f, 4));
        var style = new SpriteAppearance("Assets/Дракон.png", 45, .2f, true, true);
        h.RenameEntity(id, "Дракон");
        h.SetAppearance(id, style);
        h.GroupSince(0);
        var saved = h.Revision;
        Assert.Single(h.Steps);
        Assert.True(h.Undo());
        Assert.Null(h.Revision);
        Assert.Empty(scene.EntityIds);
        Assert.True(h.Redo());
        Assert.Same(saved, h.Revision);
        var file = Path.GetTempFileName();
        try
        {
            SceneSerializer.Save(scene, file);
            var reloaded = SceneSerializer.Load(file);
            Assert.Equal(flat, reloaded.Orthogonal);
            Assert.Equal(style, reloaded.Appearance(id));
            Assert.Equal(scene.GetPositionValue(id), reloaded.GetPositionValue(id));
            Assert.Equal("Дракон", reloaded.GetName(id));
            Assert.Empty(reloaded.TileMap.Enumerate());
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void CloneDuplicateDeleteUndoKeepAppearanceIndependent()
    {
        var scene = new Scene();
        var h = new SceneHistory(scene);
        var id = h.CreateEntity();
        var style = new SpriteAppearance("Assets/a.png", 20, 2);
        h.SetAppearance(id, style);
        var copy = h.DuplicateEntity(id);
        var snapshot = scene.Clone();
        h.SetAppearance(id, style with { Rotation = 90 });
        Assert.Equal(style, snapshot.Appearance(id));
        h.DeleteEntity(copy);
        Assert.True(h.Undo());
        Assert.Equal(style, scene.Appearance(copy));
        Assert.True(h.Redo());
        Assert.False(scene.Exists(copy));
    }

    [Fact]
    public void NoOpsDoNotInvalidateSavedRevisionOrRedo()
    {
        var scene = new Scene();
        var h = new SceneHistory(scene);
        var id = h.CreateEntity();
        var saved = h.Revision;
        h.SetProjection(true);
        Assert.True(h.Undo());
        h.SetProjection(false);
        h.SetAppearance(id, new());
        h.MoveEntity(id, scene.GetPositionValue(id));
        h.RenameEntity(id, scene.GetName(id));
        Assert.Same(saved, h.Revision);
        Assert.True(h.Redo());
        Assert.True(scene.Orthogonal);
    }

    [Theory]
    [InlineData("../secret.png")]
    [InlineData("/tmp/test.png")]
    [InlineData("C:/tmp/test.png")]
    [InlineData("Assets/test.exe")]
    public void RejectsInvalidSpriteReferences(string path)
    {
        var scene = new Scene();
        var id = scene.CreateEntity();
        Assert.Throws<ArgumentException>(() => scene.SetAppearance(id, new(path)));
        Assert.Null(scene.Appearance(id).Image);
    }
}
