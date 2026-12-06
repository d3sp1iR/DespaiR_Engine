using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DespaiR.Core;

public static class GameUISerializer
{
    public const string Format = "despair.game-ui";
    public const int CurrentVersion = 1;
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, IncludeFields = true, Converters = { new JsonStringEnumConverter() } };

    public static void Save(GameUI ui, string path)
    {
        ArgumentNullException.ThrowIfNull(ui); ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var resource = new Resource { Format = Format, Version = CurrentVersion, Elements = Flatten(ui.Canvas).ToList() };
        var fullPath = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, JsonSerializer.Serialize(resource, Options));
    }

    public static GameUI Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var resource = JsonSerializer.Deserialize<Resource>(File.ReadAllText(path), Options) ?? throw new InvalidDataException("UI file is empty.");
        if (resource.Format != Format || resource.Version != CurrentVersion) throw new InvalidDataException("Unsupported GameUI format.");
        var ui = new GameUI();
        var elements = new Dictionary<string, UiElement>(StringComparer.Ordinal) { ["root"] = ui.Canvas };
        foreach (var item in resource.Elements)
        {
            if (item.Id == "root") continue;
            UiElement element = item.Kind switch { "panel" => new Panel(item.Name), "text" => new Text(item.Value ?? "", item.Name), "button" => new Button(item.Value ?? "", item.Name) { Action = item.Action }, _ => throw new InvalidDataException($"Unknown UI element kind '{item.Kind}'.") };
            element.Position = item.Position; element.Size = item.Size; element.Anchor = item.Anchor; element.Visible = item.Visible; element.Enabled = item.Enabled;
            if (!elements.TryGetValue(item.ParentId, out var parent)) throw new InvalidDataException($"Missing UI parent '{item.ParentId}'.");
            parent.Add(element); elements.Add(item.Id, element);
        }
        return ui;
    }

    private static IEnumerable<Item> Flatten(UiElement root)
    {
        yield return Item.From(root, "root", "");
        foreach (var child in root.Children) foreach (var item in Flatten(child, "root")) yield return item;
    }
    private static IEnumerable<Item> Flatten(UiElement element, string parentId)
    {
        var id = Guid.NewGuid().ToString("N");
        yield return Item.From(element, id, parentId);
        foreach (var child in element.Children) foreach (var item in Flatten(child, id)) yield return item;
    }

    private sealed class Resource { public string Format { get; set; } = ""; public int Version { get; set; } public List<Item> Elements { get; set; } = []; }
    private sealed class Item
    {
        public string Id { get; set; } = ""; public string ParentId { get; set; } = ""; public string Kind { get; set; } = ""; public string Name { get; set; } = ""; public string? Value { get; set; } public string? Action { get; set; }
        public Vector2 Position { get; set; } public Vector2 Size { get; set; } public Vector2 Anchor { get; set; } public bool Visible { get; set; } = true; public bool Enabled { get; set; } = true;
        public static Item From(UiElement e, string id, string parent) => new() { Id = id, ParentId = parent, Kind = e switch { Canvas => "canvas", Panel => "panel", Text => "text", Button => "button", _ => throw new InvalidDataException() }, Name = e.Name, Value = e switch { Text text => text.Value, Button button => button.Label, _ => null }, Action = (e as Button)?.Action, Position = e.Position, Size = e.Size, Anchor = e.Anchor, Visible = e.Visible, Enabled = e.Enabled };
    }
}
