using System.Text.Json;
using DespaiR.Core;
using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private static bool CanImport(string file) => IsPng(file) || Path.GetExtension(file).ToLowerInvariant() is ".ase" or ".aseprite";
    private static readonly JsonSerializerOptions AssetJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private const string PresetFolder = "Presets/DarkFantasy";
    private static string Factory => Path.Combine(AppContext.BaseDirectory, PresetFolder);
    private static readonly (string File, string Name)[] Presets = [
        ("Knight","Рыцарь"),("Warden","Смотритель"),("Key","Ключ"),("Chest","Сундук"),
        ("Brazier","Жаровня"),("Pine","Ель"),("Stone","Камень"),("Moss","Мох"),("Courtyard","Двор")
    ];

    private SpriteAnimation? ReadAnimation(string path)
    {
        var file = Path.ChangeExtension(Path.Combine(Root, path), ".animation.json");
        if (!File.Exists(file)) return null;
        try
        {
            var animation = JsonSerializer.Deserialize<SpriteAnimation>(File.ReadAllText(file), AssetJson);
            new SpriteAppearance(path, Animation: animation).Validate();
            return animation;
        }
        catch (Exception ex) { console = ex.Message; return null; }
    }

    private void AddPreset(string key, V point, EntityId? target = null)
    {
        try
        {
            var dir = Path.Combine(Root, "Assets", PresetFolder);
            Directory.CreateDirectory(dir);
            foreach (var file in Directory.EnumerateFiles(Factory, key + "*"))
            {
                var dest = Path.Combine(dir, Path.GetFileName(file));
                if (!File.Exists(dest)) File.Copy(file, dest);
                var relative = Path.GetRelativePath(Root, dest).Replace('\\', '/');
                if (IsPng(dest) && !assets.Contains(relative)) assets.Add(relative);
            }
            var path = "Assets/" + PresetFolder + "/" + key + ".png";
            if (Texture(path) == null) throw new IOException("Не удалось загрузить пресет.");
            if (target is { } id) history.SetAppearance(id, scene.Appearance(id) with { Image = path, Animation = ReadAnimation(path) });
            else CreateAt(point, path);
            console = "Добавлено в проект: " + path;
        }
        catch (Exception ex) { console = ex.Message; OpenDock(Dock.Console); }
    }

    private void DrawPresets()
    {
        ImGui.TextDisabled("Dark Fantasy   /   Двойной щелчок добавит объект в сцену");
        foreach (var (key, name) in Presets)
        {
            var p = ImGui.GetCursorScreenPos();
            ImGui.InvisibleButton("##preset" + key, new(108, 72));
            var draw = ImGui.GetWindowDrawList();
            draw.AddRectFilled(p, p + new V(108, 72), Ink(ImGui.IsItemHovered() ? Edge : Field), 5);
            if (Texture("@factory/" + key + ".png") is { } t)
            {
                var half = t.Size * (24 / Math.Max(t.Size.X, t.Size.Y));
                var center = p + new V(54, 26);
                draw.AddImage(t.Id, center - half, center + half);
            }
            draw.AddText(p + new V((108 - ImGui.CalcTextSize(name).X) / 2, 51), Ink(Light), name);
            if (ImGui.IsItemClicked()) assetDrag = "@factory/" + key;
            if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(0)) { assetDrag = null; AddPreset(key, ViewCenter); }
            if (key != Presets[^1].File && ImGui.GetItemRectMax().X + 122 < viewMax.X) ImGui.SameLine();
        }
    }

    private void ImportAnimation(string file, V point, EntityId? target)
    {
        var animation = AsepriteImport.Import(Root, file);
        var frames = animation.Frames;
        assets.AddRange(frames);
        if (target is { } id) history.SetAppearance(id, scene.Appearance(id) with { Image = frames[0], Animation = animation, Scale = FitScale(frames[0]) });
        else CreateAt(point, frames[0]);
        OpenDock(Dock.Resources);
        console = $"{Path.GetFileName(file)}  /  {frames.Length} кадров";
    }
}
