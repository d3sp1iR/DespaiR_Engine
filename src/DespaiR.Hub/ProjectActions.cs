using System.IO;
using System.Text.Json.Nodes;

namespace DespaiR.Hub;

public sealed record RemovedProject(HubProject Original, string Folder);

public sealed partial class ProjectLibrary
{
    private const string TrashName = ".DespaiR-Trash";

    public static string FolderName(string value)
    {
        var name = value.Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.') ||
            name.Equals(TrashName, StringComparison.OrdinalIgnoreCase) ||
            System.Text.RegularExpressions.Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]) *(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            throw new InvalidDataException("Введите допустимое имя папки проекта.");
        return name;
    }

    private T WithClosedProject<T>(HubProject project, Func<T> change)
    {
        using var mutex = OperatingSystem.IsWindows() ? ProjectLock.Open(project.Path) : null;
        try
        {
            if (mutex?.WaitOne(0) == false) throw new IOException("Сначала закройте проект в редакторе.");
        }
        catch (AbandonedMutexException) { }
        try
        {
            var current = Read(project.Path);
            if (current.Name != project.Name || current.EngineVersion != project.EngineVersion)
                throw new IOException("Проект изменился на диске. Откройте его заново.");
            return change();
        }
        finally { mutex?.ReleaseMutex(); }
    }

    // A legacy Hub could put project.json directly in Projects. Never move that container.
    private string MovableFolder(HubProject project, string projectsRoot, string installRoot)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(project.Path))!);
        var protectedPaths = new[] { projectsRoot, installRoot, Path.Combine(installRoot,"Projects"),
            profileDirectory ?? Profile, AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) };
        if (dir.Parent == null || protectedPaths.Any(p => !string.IsNullOrWhiteSpace(p) && ContainsPath(dir.FullName, p)) ||
            Projects.Any(p => !PathsEqual(p.Path, project.Path) && ContainsPath(dir.FullName, p.Path)) ||
            Settings.Trash.Any(t => ContainsPath(dir.FullName, t.Folder)))
            throw new IOException("Это общая папка или папка с другими проектами. Можно убрать запись из списка.");
        for (var d = dir; d != null; d = d.Parent)
            if ((d.Attributes & FileAttributes.ReparsePoint) != 0 || d.Name.Equals(TrashName, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Перемещение проекта через ссылку или из корзины запрещено.");
        var data = JsonNode.Parse(File.ReadAllText(project.Path))!;
        if (data["format"]?.ToString() != "despair.project" || (File.GetAttributes(project.Path) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidDataException("В этой папке нет обычного проекта DespaiR.");
        if (Directory.EnumerateFiles(dir.FullName, "project.json", new EnumerationOptions
        { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint, MatchCasing = MatchCasing.CaseInsensitive })
            .Any(file => !PathsEqual(file, project.Path)))
            throw new IOException("В папке есть вложенные проекты. Перенесите их отдельно.");
        return dir.FullName;
    }

    private static bool ContainsPath(string folder, string path)
    {
        var relative = Path.GetRelativePath(folder, path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
    }

    public HubProject Rename(HubProject project, string name, bool move, string projectsRoot, string installRoot)
        => WithClosedProject(project, () =>
        {
            name = name.Trim();
            if (string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("Укажите название.");
            var source = Path.GetDirectoryName(project.Path)!;
            var target = move ? Path.Combine(Path.GetDirectoryName(MovableFolder(project, projectsRoot, installRoot))!, FolderName(name)) : source;
            return EditProject(project, "name", name, target);
        });

    public HubProject PinVersion(HubProject project, string version) => WithClosedProject(project, () =>
    {
        if (!Version.TryParse(version, out var target) || Version.TryParse(project.EngineVersion, out var old) && target < old)
            throw new InvalidDataException("Для более раннего редактора используйте отдельную копию.");
        return EditProject(project, "engineVersion", version, Path.GetDirectoryName(project.Path)!);
    });

    private HubProject EditProject(HubProject project, string key, string value, string destination)
    {
        var original = File.ReadAllText(project.Path);
        var data = JsonNode.Parse(original)!.AsObject();
        if (data["version"]?.GetValue<int>() is > 1) throw new InvalidDataException("Формат этого проекта новее Hub.");
        foreach (var field in data.Select(pair => pair.Key).Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)).ToArray()) data.Remove(field);
        data[key] = value;
        var source = Path.GetDirectoryName(project.Path)!;
        bool move = !PathsEqual(source, destination);
        if (!move) destination = source;
        var path = Path.Combine(destination, Path.GetFileName(project.Path));
        var previous = Projects.ToArray();
        if (move) Directory.Move(source, destination);
        try
        {
            WriteAtomic(path, data.ToJsonString(JsonOptions));
            return Add(path, project);
        }
        catch
        {
            Projects.Clear();
            Projects.AddRange(previous);
            if (move) Directory.Move(destination, source);
            if (File.ReadAllText(project.Path) != original) WriteAtomic(project.Path, original);
            throw;
        }
    }

    public RemovedProject MoveToTrash(HubProject project, string projectsRoot, string installRoot)
        => WithClosedProject(project, () =>
        {
            var folder = MovableFolder(project, projectsRoot, installRoot);
            var trash = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(folder)!, TrashName));
            if ((trash.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Папка корзины является ссылкой.");
            var entry = new RemovedProject(project, Path.Combine(trash.FullName, Guid.NewGuid().ToString("N")));
            Directory.Move(folder, entry.Folder);
            Settings.Trash.Add(entry);
            Projects.Remove(project);
            try { Save(); }
            catch
            {
                Settings.Trash.Remove(entry);
                Projects.Add(project);
                Directory.Move(entry.Folder, folder);
                throw;
            }
            return entry;
        });

    public HubProject Restore(RemovedProject entry)
    {
        var folder = Path.GetDirectoryName(entry.Original.Path)!;
        var trash = Path.Combine(Path.GetDirectoryName(folder)!, TrashName);
        if (!Settings.Trash.Contains(entry) || !PathsEqual(Path.GetDirectoryName(entry.Folder)!, trash) ||
            !Guid.TryParseExact(Path.GetFileName(entry.Folder), "N", out _) ||
            (File.GetAttributes(trash) & FileAttributes.ReparsePoint) != 0 ||
            (File.GetAttributes(entry.Folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Не удалось подтвердить расположение проекта в корзине.");
        if (File.Exists(folder) || Directory.Exists(folder)) throw new IOException("Исходная папка занята. Освободите её перед восстановлением.");
        var previous = Projects.ToArray();
        Directory.Move(entry.Folder, folder);
        Settings.Trash.Remove(entry);
        try { return Add(entry.Original.Path, entry.Original); }
        catch
        {
            Projects.Clear();
            Projects.AddRange(previous);
            Settings.Trash.Add(entry);
            Directory.Move(folder, entry.Folder);
            throw;
        }
    }
}
