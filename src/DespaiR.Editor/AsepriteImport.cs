using System.Text.Json;
using AsepriteDotNet.Aseprite.Types;
using AsepriteDotNet.IO;
using DespaiR.Core;

namespace DespaiR.Editor;

internal static class AsepriteImport
{
    public static SpriteAnimation Import(string root, string file)
    {
        var doc = AsepriteFileLoader.FromFile(file, false);
        int width = doc.CanvasWidth, height = doc.CanvasHeight, count = doc.Frames.Length;
        if (count == 0 || width < 1 || height < 1 || (long)width * height * count > 64_000_000) throw new InvalidDataException("Слишком большой или пустой спрайт.");
        var name = Path.GetFileNameWithoutExtension(file);
        var parent = Path.Combine(root, "Assets");
        var dir = Path.Combine(parent, name);
        for (int i = 2; Directory.Exists(dir) || File.Exists(dir); i++) dir = Path.Combine(parent, name + "_" + i);
        var stage = Path.Combine(parent, ".import-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var frames = new string[count];
        var times = new int[count];
        try
        {
            File.Copy(file, Path.Combine(stage, Path.GetFileName(file)));
            for (int i = 0; i < count; i++)
            {
                var frame = doc.Frames[i];
                var pixels = frame.FlattenFrame();
                string png = i == 0 ? name + ".png" : $"{name}_{i:000}.png";
                PngWriter.SaveTo(Path.Combine(stage, png), width, height, pixels);
                frames[i] = Path.GetRelativePath(root, Path.Combine(dir, png)).Replace('\\', '/');
                times[i] = Math.Max(1, (int)frame.Duration.TotalMilliseconds);
            }
            var tags = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (var tag in doc.Tags) tags[tag.Name] = new(tag.From, tag.To);
            var idle = tags.GetValueOrDefault("idle", new AnimationClip(0, count - 1));
            var walk = tags.GetValueOrDefault("walk", idle);
            var animation = new SpriteAnimation(frames, times, idle, walk, tags.GetValueOrDefault("run", walk), Tags: tags);
            new SpriteAppearance(frames[0], Animation: animation).Validate();
            File.WriteAllText(Path.Combine(stage, name + ".animation.json"), JsonSerializer.Serialize(animation, new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
            Directory.Move(stage, dir);
            return animation;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
}
