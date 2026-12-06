using System.IO;

namespace DespaiR.Installer;

internal sealed class FileTransaction(string installation, string backup) : IDisposable
{
    private readonly Stack<(string Target, string? Saved)> changes = new();

    public void Apply(string relative, string? source)
    {
        var target = Program.ManagedPath(installation, relative);
        string? saved = null;
        if (File.Exists(target))
        {
            saved = Path.Combine(backup, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
            if (source is null) File.Move(target, saved);
            else File.Replace(source, target, saved);
        }
        else if (source is not null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target);
        }
        if (source is not null || saved is not null) changes.Push((target, saved));
    }

    public void Commit()
    {
        changes.Clear();
        try { if (Directory.Exists(backup)) Directory.Delete(backup, true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose()
    {
        List<Exception> errors = [];
        while (changes.TryPop(out var change))
        {
            try
            {
                if (change.Saved is null) File.Delete(change.Target);
                else File.Move(change.Saved, change.Target, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(ex); }
        }
        if (errors.Count != 0) throw new AggregateException("Не удалось полностью отменить операцию. Резервные копии: " + backup, errors);
    }

    public static bool HasBackups(string path) => Directory.Exists(path) &&
        Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Any();
}
