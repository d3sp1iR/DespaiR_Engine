using System.Numerics;
using DespaiR.Core;
using DespaiR.Editor;

namespace DespaiR.Core.Tests;

public class GameplayTests
{
    private static (Scene, SceneGraphs) Demo(string name)
    {
        string root = Path.Combine(AppContext.BaseDirectory, name);
        var scene = SceneSerializer.Load(Path.Combine(root, "Scenes/start.scene.json"));
        var graphs = new SceneGraphs(scene, GraphNodeRegistry.CreateDefault(), path => GraphSerializer.Load(Path.Combine(root, path)), _ => { }, TimeSpan.FromMilliseconds(50));
        graphs.Executed += (_, result) => Assert.True(result.Success, string.Join(",", result.Diagnostics));
        return (scene, graphs);
    }

    [Fact]
    public void CatWinsAgainstIdlePlayerAndRestartClearsTimer()
    {
        var (scene, play) = Demo("CatMouse");
        for (int i = 0; i < 100; i++) play.Step();
        Assert.Equal("Кот поймал мышку!", play.RoundResult);
        var before = scene.GetPositionValue(new(2));
        play.SetInput(new(Vector2.UnitY));
        play.Step();
        Assert.Equal(before, scene.GetPositionValue(new(2)));
        var (_, again) = Demo("CatMouse");
        again.Step();
        Assert.Null(again.RoundResult);
        Assert.Equal(19.95, again.SecondsLeft!.Value, 4);
    }

    [Fact]
    public void MouseCanSurviveUsingClicksAlone()
    {
        var (scene, play) = Demo("CatMouse");
        Vector2[] corners = [new(17, 0), new(0, 0), new(0, 9), new(17, 9)];
        int target = 0;
        for (int i = 0; i < 400; i++)
        {
            if (scene.GetPositionValue(new(1)) == corners[target]) target = (target + 1) % 4;
            play.SetInput(new(Vector2.Zero, corners[target]));
            play.Step();
        }
        Assert.Contains("Победа", play.RoundResult);
    }

    [Fact]
    public void TapIsBufferedAndKeyboardCancelsWithUnitDiagonal()
    {
        var (scene, play) = Demo("CatMouse");
        var id = new EntityId(1);
        play.SetInput(new(Vector2.Zero, new Vector2(1, 1)));
        play.SetInput(new(Vector2.Zero, new Vector2(7, 1)));
        play.SetInput(default);
        play.Step();
        Assert.Equal(new Vector2(7, 1), Assert.Single(play.Destinations));
        var start = scene.GetPositionValue(id);
        play.SetInput(new(Vector2.One));
        play.Step();
        Assert.Empty(play.Destinations);
        Assert.Equal(.275f, Vector2.Distance(start, scene.GetPositionValue(id)), 4);
        play.SetInput(default);
        var pos = scene.GetPositionValue(id);
        play.Step();
        Assert.Equal(pos, scene.GetPositionValue(id));
    }

    [Fact]
    public void OutpostRequiresQuestThenKeyAndOnlyHandlesPressedInteraction()
    {
        var (scene, play) = Demo("Outpost");
        void Use(Vector2 at)
        {
            scene.SetPosition(new(1), at);
            play.SetInput(new(Vector2.Zero, Interact: true));
            play.Step();
        }
        Use(new(12, 2));
        Assert.Empty(play.Inventory);
        Use(new(15, 7));
        Assert.Null(play.RoundResult);
        scene.SetPosition(new(1), new(3, 4));
        play.Step();
        Assert.Empty(play.Inventory);
        Assert.Equal("Поговорить", play.Nearby?.Prompt);
        Use(new(3, 4));
        Assert.Contains("Поручение", play.Inventory);
        Use(new(12, 2));
        Assert.True(scene.Appearance(new(3)).Hidden);
        Assert.Contains("Ключ", play.Inventory);
        Use(new(15, 7));
        Assert.Contains("Сундук открыт", play.RoundResult);
    }

    [Fact]
    public void CycleFramesRunFlipAndColliderSurviveSave()
    {
        var (scene, play) = Demo("Outpost");
        var id = new EntityId(1);
        var style = scene.Appearance(id);
        var a = style.Animation!;
        play.SetInput(new(-Vector2.UnitX));
        play.Step();
        Assert.Equal((a.Frames[2], true), play.Animator.Frame(id, style));
        play.SetInput(new(Vector2.UnitX, Run: true));
        play.Step();
        Assert.Equal((a.Frames[6], false), play.Animator.Frame(id, style));
        play.SetInput(default);
        play.Step();
        Assert.Equal(a.Frames[0], play.Animator.Frame(id, style).Image);
        var path = Path.GetTempFileName();
        try
        {
            SceneSerializer.Save(scene, path);
            var saved = SceneSerializer.Load(path).Appearance(id);
            Assert.Equal(style.Collider, saved.Collider);
            Assert.Equal(a.Frames, saved.Animation!.Frames);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void TapRoutesAroundSolidColliderAndArrives()
    {
        var s = new Scene { Orthogonal = true };
        var actor = s.CreateEntity(new(1, 2));
        s.SetAppearance(actor, new(Collider: new(ColliderShape.Circle, Radius: .3f)));
        var wall = s.CreateEntity(new(3, 2));
        s.SetAppearance(wall, new(Collider: new(Height: 2.5f)));
        var g = new GraphDocument();
        var tap = g.AddNode("control.tap");
        tap.Values["speed"] = 5;
        tap.Values["bounded"] = true;
        s.SetGraph(actor, "actor.drgraph");
        var sim = new SceneGraphs(s, GraphNodeRegistry.CreateDefault(), _ => g, _ => { });
        sim.SetInput(new(Vector2.Zero, new(6, 2)));
        for (int i = 0; i < 200; i++)
        {
            sim.Step();
            Assert.False(s.Appearance(wall).Collider!.Overlaps(s.GetPositionValue(wall), s.Appearance(actor).Collider!, s.GetPositionValue(actor)));
        }
        Assert.Empty(sim.Destinations);
        Assert.Equal(new Vector2(6, 2), s.GetPositionValue(actor));
    }

    [Fact]
    public void CircleSlidesAlongThinBoxAndHonorsMaskAndOffset()
    {
        var s = new Scene();
        var id = s.CreateEntity();
        var wall = s.CreateEntity(new(2, 0));
        s.SetAppearance(id, new(Collider: new(ColliderShape.Circle, Radius: .25f)));
        var box = new Collider2D(Width: .02f, Height: 6, OffsetX: -1, Layer: 2);
        s.SetAppearance(wall, new(Collider: box));
        var result = s.MoveWithCollisions(id, new(4, 1));
        Assert.InRange(result.X, .45f, .75f);
        Assert.Equal(1, result.Y);
        s.SetAppearance(wall, new(Collider: box with { Mask = 0 }));
        Assert.Equal(new Vector2(4, 1), s.MoveWithCollisions(id, new(4, 1)));
    }

    [Fact]
    public void TriggerIsPassableAndFiresOncePerEntry()
    {
        var s = new Scene();
        var owner = s.CreateEntity();
        var visitor = s.CreateEntity();
        s.SetAppearance(owner, new(Collider: new(Trigger: true)));
        s.SetAppearance(visitor, new(Collider: new()));
        var doc = new GraphDocument();
        doc.AddNode("event.trigger", "start");
        doc.AddNode("message", "show").Values["text"] = "Hi";
        doc.Connect("start", "exec", "show", "exec");
        s.SetGraph(owner, "trigger.drgraph");
        int fired = 0;
        var play = new SceneGraphs(s, GraphNodeRegistry.CreateDefault(), _ => doc, _ => fired++);
        play.Step(); play.Step(); play.Step();
        Assert.Equal(1, fired);
        s.MoveWithCollisions(visitor, new(2, 0));
        play.Step();
        Assert.Equal(Vector2.Zero, s.MoveWithCollisions(visitor, Vector2.Zero));
        play.Step(); play.Step();
        Assert.Equal(2, fired);
    }

    [Theory]
    [InlineData(".ase")]
    [InlineData(".aseprite")]
    public void ImportTwoRgbaFramesPreservesTimingAndSource(string extension)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(dir.FullName, "hero" + extension);
            // A 1 x 1 RGBA file with one layer and two uncompressed cels.
            using (var w = new BinaryWriter(File.Create(path)))
            {
                w.Write(0); w.Write((ushort)0xA5E0);
                w.Write((ushort)2); w.Write((ushort)1); w.Write((ushort)1); w.Write((ushort)32);
                w.Write(1); w.Write((ushort)100); w.Write(new byte[108]);
                for (int index = 0; index < 2; index++)
                {
                    int chunks = index == 0 ? 2 : 1;
                    w.Write(index == 0 ? 73 : 46); w.Write((ushort)0xF1FA); w.Write((ushort)chunks);
                    w.Write((ushort)(100 + index * 30)); w.Write((ushort)0); w.Write(chunks);
                    if (index == 0)
                    {
                        w.Write(27); w.Write((ushort)0x2004); w.Write((ushort)1); w.Write(new byte[10]); w.Write((byte)255);
                        w.Write(new byte[3]); w.Write((ushort)3); w.Write("art"u8);
                    }
                    w.Write(30); w.Write((ushort)0x2005); w.Write(new byte[6]); w.Write((byte)255); w.Write(new byte[9]);
                    w.Write((ushort)1); w.Write((ushort)1); w.Write(index == 0 ? 0xff0000ffu : 0xff00ff00u);
                }
                int size = (int)w.BaseStream.Position;
                w.Seek(0, SeekOrigin.Begin); w.Write(size);
            }
            var animation = AsepriteImport.Import(dir.FullName, path);
            Assert.Equal([100, 130], animation.Durations);
            Assert.Equal(1, animation.Idle.Frame(.12, animation.Durations));
            Assert.All(animation.Frames, f => Assert.True(File.Exists(Path.Combine(dir.FullName, f))));
            Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(Path.Combine(dir.FullName, "Assets/hero/hero" + extension)));
        }
        finally { dir.Delete(true); }
    }
}
