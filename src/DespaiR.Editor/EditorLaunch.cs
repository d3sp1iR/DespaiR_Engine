using System.Text.Json;

namespace DespaiR.Editor;

internal sealed record EditorLaunch(string? ProjectPath, string? Error)
{
    public static EditorLaunch TryParse(string[] args)
    {
        if (args.Length == 0) return new(null, null);
        if (args.Length != 2 || !string.Equals(args[0], "--project", StringComparison.Ordinal))
            return new(null, "Аргументы запуска: --project \"path/project.json\" (один проект за запуск)." );

        if (string.IsNullOrWhiteSpace(args[1]))
            return new(null, "Путь проекта после --project не должен быть пустым.");

        try
        {
            var path = Path.GetFullPath(args[1]);
            if (!File.Exists(path)) return new(path, $"Файл проекта не найден: {path}");
            if ((File.GetAttributes(path) & FileAttributes.Directory) != 0)
                return new(path, $"Указанный путь является каталогом, а не файлом: {path}");
            if (!string.Equals(Path.GetFileName(path), "project.json", StringComparison.OrdinalIgnoreCase))
                return new(path, $"Ожидался файл project.json, получен: {path}");
            return new(path, null);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new(null, $"Недопустимый путь проекта: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            return new(null, $"Нет доступа к пути проекта: {ex.Message}");
        }
    }

    public static (string ScenePath, string? Error) ResolveScene(string projectPath)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(projectPath));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ("", "project.json должен содержать JSON-объект.");

            string? scene = null;
            foreach (var name in new[] { "scene", "startScene", "scenePath" })
            {
                if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                {
                    scene = value.GetString();
                    break;
                }
            }
            if (string.IsNullOrWhiteSpace(scene))
                return ("", "В project.json не указан стартовый путь сцены (scene/startScene/scenePath).");

            var projectDirectory = Path.GetDirectoryName(projectPath)!;
            var scenePath = Path.GetFullPath(Path.Combine(projectDirectory, scene));
            return (scenePath, null);
        }
        catch (JsonException ex) { return ("", $"project.json содержит некорректный JSON: {ex.Message}"); }
        catch (IOException ex) { return ("", $"Не удалось прочитать project.json: {ex.Message}"); }
        catch (UnauthorizedAccessException ex) { return ("", $"Нет доступа к project.json: {ex.Message}"); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        { return ("", $"Недопустимый путь сцены в project.json: {ex.Message}"); }
    }
}
