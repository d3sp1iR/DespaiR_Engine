using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class SceneSerializationTests
{
    [Fact]
    public void RoundTripPreservesEntityIdsAndPositions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"despair-scene-{Guid.NewGuid():N}.json");
        try
        {
            var scene = new Scene();
            var first = scene.CreateEntity(new(1.25f, -2.5f));
            var second = scene.CreateEntity(new(10, 20));
            scene.DestroyEntity(first);
            var third = scene.CreateEntity(new(3, 4));

            SceneSerializer.Save(scene, path);
            var loaded = SceneSerializer.Load(path);

            Assert.False(loaded.Exists(first));
            Assert.Equal(new Vector2(10, 20), loaded.GetPositionValue(second));
            Assert.Equal(new Vector2(3, 4), loaded.GetPositionValue(third));
            Assert.Equal(2, loaded.EntityCount);
            var next = loaded.CreateEntity();
            Assert.True(next.Value > third.Value);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void CorruptAndUnknownFilesHaveUsefulErrors()
    {
        var path = Path.Combine(Path.GetTempPath(), $"despair-scene-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{ not json");
            var corrupt = Assert.Throws<SceneSerializationException>(() => SceneSerializer.Load(path));
            Assert.Contains("not valid JSON", corrupt.Message);

            File.WriteAllText(path, "{\"format\":\"despair.scene\",\"version\":99,\"entities\":[]}");
            var unknown = Assert.Throws<UnknownSceneFormatException>(() => SceneSerializer.Load(path));
            Assert.Contains("unsupported format version 99", unknown.Message);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void SaveLeavesExistingFileWhenSerializationFails()
    {
        var path = Path.Combine(Path.GetTempPath(), $"despair-scene-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "known-good");
            var scene = new Scene();
            scene.CreateEntity(new(float.NaN, 1));

            Assert.Throws<SceneSerializationException>(() => SceneSerializer.Save(scene, path));
            Assert.Equal("known-good", File.ReadAllText(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
