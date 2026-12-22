using System.Text.Json;
string? path = null;
if (args is ["--project", var project])
{
    string root = Path.GetDirectoryName(Path.GetFullPath(project))!;
    using var doc = JsonDocument.Parse(File.ReadAllText(project));
    path = Path.GetFullPath(doc.RootElement.GetProperty("startScene").GetString()!, root);
    var relative = Path.GetRelativePath(root, path);
    if (Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar)) throw new InvalidDataException("Сцена вне проекта.");
}
using var game = new DespaiR.Runtime.RuntimeGame(path);
game.Run();
