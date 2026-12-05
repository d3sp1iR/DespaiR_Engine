using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DespaiR.Hub;

public sealed record HubProject(string Path, string Name, string EngineVersion, DateTime? LastOpened)
{
    public string LastOpenedText => LastOpened is null ? "Не открывался" : LastOpened.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
}

public sealed class ProjectLibrary
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static string SettingsPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Hub", "settings.json");

    public List<HubProject> Projects { get; private set; } = [];

    public void Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
                Projects = JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(SettingsPath), JsonOptions)?.Projects ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException) { Projects = []; }
    }

    public void Add(string projectJsonPath)
    {
        var fullPath = NormalizeProjectPath(projectJsonPath);
        var metadata = ReadMetadata(fullPath);
        Projects.RemoveAll(p => PathsEqual(p.Path, fullPath));
        Projects.Add(new HubProject(fullPath, metadata.Name, metadata.EngineVersion, null));
        Save();
    }

    public void AddCreated(string folder, string name, string engineVersion)
    {
        var projectPath = Path.Combine(Path.GetFullPath(folder), "project.json");
        WriteProject(projectPath, name, engineVersion);
        Add(projectPath);
    }

    public void MarkOpened(HubProject project)
    {
        Projects = Projects.Select(p => PathsEqual(p.Path, project.Path) ? p with { LastOpened = DateTime.UtcNow } : p).ToList();
        Save();
    }

    public void Remove(HubProject project)
    {
        Projects.RemoveAll(p => PathsEqual(p.Path, project.Path));
        Save();
    }

    public static (string Name, string EngineVersion) ReadMetadata(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Корень project.json должен быть объектом.");
        var root = document.RootElement;
        var name = ReadString(root, "name") ?? Path.GetFileName(Path.GetDirectoryName(path) ?? path);
        var engine = ReadString(root, "engineVersion") ?? "Не указана";
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("В project.json не указано имя проекта.");
        return (name, engine);
    }

    public static bool IsEmptyOrMissing(string folder)
    {
        if (!Directory.Exists(folder)) return true;
        return !Directory.EnumerateFileSystemEntries(folder).Any();
    }

    private static void WriteProject(string path, string name, string engineVersion)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var json = JsonSerializer.Serialize(new { format = "despair.project", version = 1, name, engineVersion, startScene = "Scenes/start.scene.json" }, JsonOptions);
        File.WriteAllText(path, json);
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        var temp = SettingsPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new HubSettings(Projects), JsonOptions));
        File.Move(temp, SettingsPath, true);
    }

    private static string NormalizeProjectPath(string path)
    {
        var full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException("project.json не найден.", full);
        return full;
    }

    private static string? ReadString(JsonElement root, string property)
    {
        foreach (var item in root.EnumerateObject())
            if (string.Equals(item.Name, property, StringComparison.OrdinalIgnoreCase) && item.Value.ValueKind == JsonValueKind.String)
                return item.Value.GetString();
        return null;
    }

    private static bool PathsEqual(string left, string right) => string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)), StringComparison.OrdinalIgnoreCase);
    private sealed record HubSettings(List<HubProject> Projects);
}
