using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DespaiR.Hub;

public sealed record HubProject(string Path, string Name, string? EngineVersion, DateTime? LastOpened, string? Cover = null, string? Banner = null)
{
    public string LastOpenedText => LastOpened is null ? "Ещё не открывался" : LastOpened.Value.ToLocalTime().ToString("dd.MM.yyyy HH:mm");
    public string? CoverPath => ImagePath(Cover ?? Banner);
    public string? BannerPath => ImagePath(Banner ?? Cover);

    private string? ImagePath(string? relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || System.IO.Path.IsPathRooted(relative)) return null;
        return relative.Split('/', '\\').Contains("..") ? null : System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Path)!, relative);
    }
}

public enum ProjectTemplate { Empty, Branch, CatMouse, Outpost }

public sealed partial class ProjectLibrary(string? profileDirectory = null)
{
    internal static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    internal static string Profile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Hub");
    private string SettingsPath => Path.Combine(profileDirectory ?? Profile, "settings.json");

    public HubSettings Settings { get; private set; } = new([]);
    public List<HubProject> Projects => Settings.Projects;

    public void Load()
    {
        if (File.Exists(SettingsPath))
            Settings = JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(SettingsPath), JsonOptions) ?? new([]);
    }

    public HubProject Add(string path, HubProject? moved = null)
    {
        var project = Read(path);
        var previous = Projects.Find(p => PathsEqual(p.Path, project.Path));
        project = project with { LastOpened = previous?.LastOpened ?? moved?.LastOpened };
        Projects.RemoveAll(p => PathsEqual(p.Path, project.Path) || p == moved);
        Projects.Add(project);
        Save();
        return project;
    }

    public HubProject Create(string folder, string name, string engineVersion, bool isometric, string? image, ProjectTemplate template = ProjectTemplate.Empty)
    {
        var destination = Path.GetFullPath(folder);
        if (!IsEmptyOrMissing(destination)) throw new IOException("Папка проекта уже занята.");
        var parent = Path.GetDirectoryName(destination) ?? throw new IOException("Выберите отдельную папку для проекта.");
        Directory.CreateDirectory(parent);
        var stage = Path.Combine(parent, ".despair-project-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(stage, "Scenes"));
            const string scene = "Scenes/start.scene.json";
            var entities = new JsonArray();
            void Extract(string resource, string path)
            {
                var file = Path.Combine(stage, path);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                using var input = typeof(ProjectLibrary).Assembly.GetManifestResourceStream(resource) ?? throw new InvalidDataException(resource);
                using var output = File.Create(file);
                input.CopyTo(output);
            }
            if (template is ProjectTemplate.CatMouse or ProjectTemplate.Outpost)
            {
                if (!Version.TryParse(engineVersion, out var selected) || selected < new Version(0, 1, 13))
                    throw new InvalidDataException("Для этого шаблона выберите движок 0.1.13 или новее.");
                var prefix = template + "/";
                foreach (var resource in typeof(ProjectLibrary).Assembly.GetManifestResourceNames().Where(r => r.StartsWith(prefix, StringComparison.Ordinal)))
                    Extract(resource, resource[prefix.Length..].Replace('\\', '/'));
                if (!File.Exists(Path.Combine(stage, scene))) throw new IOException("В шаблоне нет стартовой сцены.");
                if (selected < new Version(0, 1, 14))
                    foreach (var legacyGraph in template == ProjectTemplate.CatMouse ? new[] { "Cat", "Mouse" } : new[] { "Player" })
                        Extract($"Legacy013/{legacyGraph}.drgraph", $"Graphs/{legacyGraph}.drgraph");
                // The previous editor understands the same world poses, but only flat scenes.
                if (template == ProjectTemplate.Outpost && selected < new Version(0, 1, 14))
                {
                    var file = Path.Combine(stage, scene);
                    var data = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
                    var nodes = data["entities"]!.AsArray();
                    foreach (var node in nodes.OfType<JsonObject>().ToArray())
                    {
                        if (node["group"]?.GetValue<bool>() == true) nodes.Remove(node);
                        else node.Remove("parent");
                    }
                    data["version"] = 2;
                    File.WriteAllText(file, data.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                }
            }
            else if (template == ProjectTemplate.Branch)
            {
                if (!Version.TryParse(engineVersion, out var version) || version < new Version(0, 1, 12))
                    throw new InvalidDataException("Для примера DespaiR Graph установите и выберите движок 0.1.12 или новее.");
                Extract("DespaiR.Branch", "Graphs/Branch.drgraph");
                Extract("DespaiR.DemoSprite", "Assets/Dragon.png");
                entities.Add(JsonSerializer.SerializeToNode(new
                {
                    id = "1",
                    name = "Дракон",
                    position = new { x = 15, y = 11 },
                    graph = "Graphs/Branch.drgraph",
                    appearance = new { image = "Assets/Dragon.png", scale = .13f }
                }));
            }
            if (template is ProjectTemplate.Empty or ProjectTemplate.Branch) File.WriteAllText(Path.Combine(stage, scene), JsonSerializer.Serialize(new { format = "despair.scene", version = 1, orthogonal = !isometric, entities }));
            var document = JsonSerializer.SerializeToNode(new { format = "despair.project", version = 1, name, engineVersion, startScene = scene })!.AsObject();
            if (image is not null) document["cover"] = CopyCover(stage, image);
            File.WriteAllText(Path.Combine(stage, "project.json"), document.ToJsonString(JsonOptions));
            if (Directory.Exists(destination)) Directory.Delete(destination);
            Directory.Move(stage, destination);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
        return Add(destination);
    }

    public static bool IsLegacyStarter(HubProject project)
    {
        if (project.EngineVersion != "0.1") return false;
        using var document = JsonDocument.Parse(File.ReadAllText(project.Path));
        var root = document.RootElement;
        return root.EnumerateObject().Count() == 5 &&
            ReadString(root, "format") == "despair.project" &&
            root.TryGetProperty("version", out var schemaVersion) &&
            schemaVersion.ValueKind == JsonValueKind.Number && schemaVersion.TryGetInt32(out int version) && version == 1 &&
            ReadString(root, "name") == project.Name &&
            ReadString(root, "startScene") == "Scenes/start.scene.json" &&
            !File.Exists(Path.Combine(Path.GetDirectoryName(project.Path)!, "Scenes", "start.scene.json"));
    }

    public HubProject RestoreLegacyStarter(HubProject original, string projectsRoot, string engineVersion)
    {
        if (!IsLegacyStarter(Read(original.Path)))
            throw new InvalidDataException("Исходный проект изменился. Откройте его повторно.");
        var safeName = string.Concat(original.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c))
            .Trim().TrimEnd('.');
        if (safeName.Length == 0) safeName = "Проект";
        var folder = Path.Combine(projectsRoot, safeName + " (восстановлен)");
        for (int index = 2; Directory.Exists(folder) || File.Exists(folder); index++)
            folder = Path.Combine(projectsRoot, $"{safeName} (восстановлен {index})");
        var restored = Create(folder, original.Name, engineVersion, false, null);
        Remove(original);
        return restored;
    }

    public HubProject ChangeProject(HubProject project, string property, string value)
    {
        var document = JsonNode.Parse(File.ReadAllText(project.Path))!.AsObject();
        document[property] = property == "cover" ? CopyCover(Path.GetDirectoryName(project.Path)!, value) : value;
        WriteAtomic(project.Path, document.ToJsonString(JsonOptions));
        return Add(project.Path);
    }

    public HubProject CopyForVersion(HubProject project, string destination, string engineVersion, string? name = null)
    {
        if (File.Exists(destination) || Directory.Exists(destination))
            throw new IOException("Папка копии уже существует.");
        var source = Path.GetDirectoryName(project.Path)!;
        var relative = Path.GetRelativePath(source, destination);
        if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new IOException("Выберите папку вне исходного проекта.");
        var metadata = JsonNode.Parse(File.ReadAllText(project.Path))!.AsObject();
        if (metadata["version"]?.GetValue<int>() is > 1)
            throw new InvalidDataException("Hub не может преобразовать более новый формат проекта.");
        foreach (var key in metadata.Select(field => field.Key).Where(key => key.Equals("engineVersion", StringComparison.OrdinalIgnoreCase)).ToArray())
            metadata.Remove(key);
        metadata["engineVersion"] = engineVersion;
        if (name != null) metadata["name"] = name;
        var parent = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(parent);
        var stage = Path.Combine(parent, ".despair-copy-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyTree(source, stage);
            File.WriteAllText(Path.Combine(stage, "project.json"), metadata.ToJsonString(JsonOptions));
            Directory.Move(stage, destination);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
        return Add(destination);
    }

    private static void CopyTree(string source, string destination)
    {
        if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Копирование через ссылку не поддерживается: " + source);
        Directory.CreateDirectory(destination);
        foreach (var entry in Directory.EnumerateFileSystemEntries(source))
        {
            var attributes = File.GetAttributes(entry);
            var target = Path.Combine(destination, Path.GetFileName(entry));
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Копирование через ссылку не поддерживается: " + entry);
            if ((attributes & FileAttributes.Directory) != 0) CopyTree(entry, target);
            else File.Copy(entry, target);
        }
    }

    public void MarkOpened(HubProject project)
    {
        var index = Projects.FindIndex(p => PathsEqual(p.Path, project.Path));
        if (index >= 0)
        {
            Projects[index] = project with { LastOpened = DateTime.UtcNow };
            Save();
        }
    }

    public void Remove(HubProject project)
    {
        Projects.Remove(project);
        Save();
    }

    public static HubProject Read(string path)
    {
        var full = Path.GetFullPath(Directory.Exists(path) ? Path.Combine(path, "project.json") : path);
        if (!string.Equals(Path.GetFileName(full), "project.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Выберите папку проекта или файл project.json.");
        using var document = JsonDocument.Parse(File.ReadAllText(full));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("project.json должен содержать объект.");
        var name = ReadString(root, "name") ?? Path.GetFileName(Path.GetDirectoryName(full))!;
        var version = ReadString(root, "engineVersion");
        return new(full, name, version == "Не указана" ? null : version, null, ReadString(root, "cover"), ReadString(root, "banner"));
    }

    private static string? ReadString(JsonElement root, string property)
    {
        foreach (var item in root.EnumerateObject())
            if (string.Equals(item.Name, property, StringComparison.OrdinalIgnoreCase) && item.Value.ValueKind == JsonValueKind.String)
                return item.Value.GetString();
        return null;
    }

    private static string CopyCover(string folder, string image)
    {
        var name = "cover-" + Guid.NewGuid().ToString("N") + Path.GetExtension(image).ToLowerInvariant();
        File.Copy(image, Path.Combine(folder, name));
        return name;
    }

    private static bool IsEmptyOrMissing(string folder) => !File.Exists(folder) &&
        (!Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any());

    public void Save()
    {
        Directory.CreateDirectory(profileDirectory ?? Profile);
        WriteAtomic(SettingsPath, JsonSerializer.Serialize(Settings, JsonOptions));
    }

    private static void WriteAtomic(string path, string content)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, content);
            File.Move(temporary, path, true);
        }
        finally { File.Delete(temporary); }
    }

    public static bool PathsEqual(string left, string right) => string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
}

public sealed record HubSettings(List<HubProject> Projects)
{
    public List<RemovedProject> Trash { get; init; } = [];
    public bool Tiles { get; set; }
    public bool SortByName { get; set; }
    public string? DefaultVersion { get; set; }
    public string? ProjectsDirectory { get; set; }
    public string? InstallDirectory { get; set; }
    public string? ExternalEditor { get; set; }
}
