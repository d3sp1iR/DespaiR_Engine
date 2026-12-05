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
    public const int CurrentVersion = 1;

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
            Version = CurrentVersion,
            Entities = scene.Entities
                .OrderBy(pair => pair.Key)
                .Select(pair => new EntityResource
                {
                    Id = pair.Key.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    Position = new PositionResource { X = pair.Value.Value.X, Y = pair.Value.Value.Y }
                })
                .ToList()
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
            if (version != CurrentVersion)
                throw new UnknownSceneFormatException($"Scene file '{path}' uses unsupported format version {version}; supported version is {CurrentVersion}.");

            if (!root.TryGetProperty("entities", out var entities) || entities.ValueKind != JsonValueKind.Array)
                throw Invalid(path, "'entities' must be an array");

            var scene = new Scene();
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
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public List<EntityResource> Entities { get; set; } = [];
    }

    private sealed class EntityResource
    {
        public string Id { get; set; } = "";
        public PositionResource Position { get; set; } = new();
    }

    private sealed class PositionResource
    {
        public float X { get; set; }
        public float Y { get; set; }
    }
}
