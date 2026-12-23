using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DespaiR.Core;

/// <summary>Raised when a scene file cannot be read or does not contain a valid scene.</summary>
public class SceneSerializationException : Exception
{
    public SceneSerializationException(string message) : base(message) { }
    public SceneSerializationException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>Raised when a scene uses a format version this build does not understand.</summary>
public sealed class UnknownSceneFormatException : SceneSerializationException
{
    public UnknownSceneFormatException(string message) : base(message) { }
}

/// <summary>
/// Reads and writes the versioned, graphics-independent scene resource format.
/// Entity IDs are stored as strings so that they remain exact for all ulong values.
/// </summary>
public static class SceneSerializer
{
    public const string Format = "despair.scene";
    public const int CurrentVersion = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static Scene Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            using var stream = File.OpenRead(path);
            using var document = JsonDocument.Parse(stream);
            return Parse(document.RootElement, path);
        }
        catch (SceneSerializationException)
        {
            throw;
        }
        catch (FileNotFoundException ex)
        {
            throw new SceneSerializationException($"Scene file '{path}' was not found.", ex);
        }
        catch (DirectoryNotFoundException ex)
        {
            throw new SceneSerializationException($"Scene directory for '{path}' was not found.", ex);
        }
        catch (JsonException ex)
        {
            throw new SceneSerializationException($"Scene file '{path}' is not valid JSON: {ex.Message}", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new SceneSerializationException($"Could not read scene file '{path}': access was denied.", ex);
        }
        catch (IOException ex)
        {
            throw new SceneSerializationException($"Could not read scene file '{path}': {ex.Message}", ex);
        }
    }

    public static void Save(Scene scene, string path)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var resource = new SceneResource
        {
            Format = Format,
            Version = scene.EntityIds.Any(id => scene.IsGroup(id) || !scene.ActiveSelf(id) || scene.Parent(id).IsValid) ? CurrentVersion : 2,
            Orthogonal = scene.Orthogonal,
            Entities = scene.Walk()
                .Select(id => new EntityResource
                {
                    Id = id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Name = scene.GetName(id),
                    Parent = scene.Parent(id).IsValid ? scene.Parent(id).ToString() : null,
                    Group = scene.IsGroup(id),
                    Inactive = !scene.ActiveSelf(id),
                    Graph = scene.GraphPath(id),
                    Appearance = scene.Appearance(id),
                    Position = new PositionResource { X = scene.GetPositionValue(id).X, Y = scene.GetPositionValue(id).Y }
                })
                .ToList(),
            TileMap = new TileMapResource
            {
                Width = scene.TileMap.Width,
                Height = scene.TileMap.Height,
                Cells = scene.TileMap.Enumerate().Select(c => new TileResource { X = c.X, Y = c.Y, Type = c.Cell.Type }).ToList()
            }
        };

        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            Validate(resource);
            var json = JsonSerializer.Serialize(resource, JsonOptions);
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(true);
            }

            // The temporary file is in the same directory, so replacement is atomic.
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        catch (SceneSerializationException)
        {
            TryDelete(temporaryPath);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            TryDelete(temporaryPath);
            throw new SceneSerializationException($"Could not save scene file '{path}': {ex.Message}", ex);
        }
    }

    private static Scene Parse(JsonElement root, string path)
    {
        try
        {
            if (root.ValueKind != JsonValueKind.Object)
                throw Invalid(path, "the root must be a JSON object");

            var format = RequiredString(root, "format", path);
            if (!string.Equals(format, Format, StringComparison.Ordinal))
                throw new UnknownSceneFormatException($"Scene file '{path}' has unknown format '{format}'.");

            var version = RequiredInt(root, "version", path);
            if (version is < 1 or > CurrentVersion)
                throw new UnknownSceneFormatException($"Scene file '{path}' uses unsupported format version {version}; supported versions are 1 through {CurrentVersion}.");

            if (!root.TryGetProperty("entities", out var entities) || entities.ValueKind != JsonValueKind.Array)
                throw Invalid(path, "'entities' must be an array");

            var scene = new Scene { Orthogonal = root.TryGetProperty("orthogonal", out var flat) && flat.ValueKind == JsonValueKind.True };
            if (version >= 2 && root.TryGetProperty("tileMap", out var tileMap))
            {
                if (tileMap.ValueKind != JsonValueKind.Object || !tileMap.TryGetProperty("width", out var width) || !width.TryGetInt32(out var w) || !tileMap.TryGetProperty("height", out var height) || !height.TryGetInt32(out var h))
                    throw Invalid(path, "'tileMap' must contain positive width and height");
                try { scene.TileMap = new TileMap(w, h); }
                catch (ArgumentOutOfRangeException) { throw Invalid(path, "tile map dimensions must be positive"); }
                if (tileMap.TryGetProperty("cells", out var cells) && cells.ValueKind == JsonValueKind.Array)
                    foreach (var cell in cells.EnumerateArray())
                    {
                        var x = RequiredInt(cell, "x", path); var y = RequiredInt(cell, "y", path);
                        var type = cell.TryGetProperty("type", out var typeValue) && typeValue.ValueKind == JsonValueKind.String && Enum.TryParse<TileType>(typeValue.GetString(), out var parsed)
                            ? parsed : (TileType)RequiredInt(cell, "type", path);
                        if (!scene.TileMap.Contains(x, y) || !Enum.IsDefined(type)) throw Invalid(path, "tile cell is invalid");
                        scene.TileMap[x, y] = new TileCell(type);
                    }
            }
            var links = new List<(EntityId Child, EntityId Parent)>();
            var ids = new HashSet<EntityId>();
            foreach (var item in entities.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    throw Invalid(path, "each entity must be an object");
                var idText = RequiredString(item, "id", path);
                if (!ulong.TryParse(idText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var value) || value == 0)
                    throw Invalid(path, $"entity id '{idText}' is invalid");
                var id = new EntityId(value);
                if (!ids.Add(id))
                    throw Invalid(path, $"entity id '{idText}' is duplicated");

                if (!item.TryGetProperty("position", out var position) || position.ValueKind != JsonValueKind.Object)
                    throw Invalid(path, "entity 'position' must be an object");
                var x = RequiredFloat(position, "x", path);
                var y = RequiredFloat(position, "y", path);
                scene.AddLoadedEntity(id, new Vector2(x, y));
                if (version >= 3)
                {
                    bool Flag(string key) => item.TryGetProperty(key, out var flag) && (flag.ValueKind switch
                    {
                        JsonValueKind.True => true,
                        JsonValueKind.False => false,
                        _ => throw Invalid(path, $"'{key}' must be a boolean")
                    });
                    scene.Configure(id, Flag("group"), !Flag("inactive"));
                    if (item.TryGetProperty("parent", out _))
                    {
                        if (!ulong.TryParse(RequiredString(item, "parent", path), out var parent) || parent == 0)
                            throw Invalid(path, $"invalid parent for {id}");
                        links.Add((id, new(parent)));
                    }
                }
                if (item.TryGetProperty("graph", out var graph) && graph.ValueKind != JsonValueKind.Null)
                {
                    if (graph.ValueKind != JsonValueKind.String) throw Invalid(path, "graph must be a relative file path");
                    try { scene.SetGraph(id, graph.GetString()); }
                    catch (ArgumentException ex) { throw Invalid(path, ex.Message); }
                }
                if (item.TryGetProperty("appearance", out var appearance))
                {
                    try { scene.SetAppearance(id, appearance.Deserialize<SpriteAppearance>(JsonOptions) ?? throw Invalid(path, "missing appearance")); }
                    catch (ArgumentException ex) { throw Invalid(path, ex.Message); }
                }
                if (item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(name.GetString()))
                    scene.SetName(id, name.GetString()!);
            }
            foreach (var (child, parent) in links)
            {
                if (!scene.Exists(parent)) throw Invalid(path, $"missing parent {parent} for {child}");
                try { scene.Place(child, parent, scene.Children(parent).Count); }
                catch (InvalidOperationException ex) { throw Invalid(path, ex.Message); }
            }
            return scene;
        }
        catch (SceneSerializationException)
        {
            throw;
        }
        catch (JsonException ex)
        {
            throw new SceneSerializationException($"Scene file '{path}' is malformed: {ex.Message}", ex);
        }
    }

    private static string RequiredString(JsonElement objectElement, string name, string path)
    {
        if (!objectElement.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            throw Invalid(path, $"'{name}' must be a non-empty string");
        return value.GetString()!;
    }

    private static int RequiredInt(JsonElement objectElement, string name, string path)
    {
        if (!objectElement.TryGetProperty(name, out var value) || !value.TryGetInt32(out var result))
            throw Invalid(path, $"'{name}' must be an integer");
        return result;
    }

    private static float RequiredFloat(JsonElement objectElement, string name, string path)
    {
        if (!objectElement.TryGetProperty(name, out var value) || !value.TryGetSingle(out var result) || !float.IsFinite(result))
            throw Invalid(path, $"position '{name}' must be a finite number");
        return result;
    }

    private static void Validate(SceneResource resource)
    {
        foreach (var entity in resource.Entities)
            if (!float.IsFinite(entity.Position.X) || !float.IsFinite(entity.Position.Y))
                throw new SceneSerializationException($"Entity {entity.Id} has a non-finite position.");
    }

    private static SceneSerializationException Invalid(string path, string reason) =>
        new($"Scene file '{path}' is invalid: {reason}.");

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }

    private sealed class SceneResource
    {
        public bool Orthogonal { get; set; }
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public List<EntityResource> Entities { get; set; } = [];
        public TileMapResource? TileMap { get; set; }
    }

    private sealed class TileMapResource
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public List<TileResource> Cells { get; set; } = [];
    }

    private sealed class TileResource
    {
        public int X { get; set; }
        public int Y { get; set; }
        public TileType Type { get; set; }
    }

    private sealed class EntityResource
    {
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Parent { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Group { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool Inactive { get; set; }
        public string? Graph { get; set; }
        public SpriteAppearance? Appearance { get; set; }
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public PositionResource Position { get; set; } = new();
    }

    private sealed class PositionResource
    {
        public float X { get; set; }
        public float Y { get; set; }
    }
}
