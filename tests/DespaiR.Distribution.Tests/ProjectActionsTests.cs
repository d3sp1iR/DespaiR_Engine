using DespaiR.Hub;

namespace DespaiR.Distribution.Tests;

public sealed class ProjectActionsTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory().FullName;
    private string Projects => Path.Combine(root, "Projects");
    private ProjectLibrary Library => new(Path.Combine(root, "profile"));
    public void Dispose() => Directory.Delete(root, true);

    [Theory]
    [InlineData(ProjectTemplate.Outpost, "Graphs/Player.drgraph")]
    [InlineData(ProjectTemplate.CatMouse, "Graphs/Mouse.drgraph")]
    public void TemplateExtractsIntoOwnDirectory(ProjectTemplate template, string graph)
    {
        var lib = Library;
        string folder = Path.Combine(Projects, "Demo");
        Assert.Throws<InvalidDataException>(() => lib.Create(folder, "Demo", "0.1.12", false, null, template));
        Assert.False(Directory.Exists(folder));
        lib.Create(folder, "Demo", "0.1.13", false, null, template);
        Assert.True(File.Exists(Path.Combine(folder, graph)));
        Assert.True(File.Exists(Path.Combine(folder, "Scenes/start.scene.json")));
    }

    [Theory]
    [InlineData("0.1.13", 2, 18)]
    [InlineData("0.1.14", 3, 23)]
    public void OutpostUsesHierarchyOnlyWithCompatibleEditor(string version, int format, int count)
    {
        string folder = Path.Combine(Projects, "Outpost");
        Library.Create(folder, "Outpost", version, false, null, ProjectTemplate.Outpost);
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "Scenes/start.scene.json")));
        Assert.Equal(format, json.RootElement.GetProperty("version").GetInt32());
        var nodes = json.RootElement.GetProperty("entities");
        Assert.Equal(count, nodes.GetArrayLength());
        Assert.Equal(format == 3, nodes[0].TryGetProperty("parent", out _));
        var player = File.ReadAllText(Path.Combine(folder, "Graphs/Player.drgraph"));
        Assert.Equal(format == 3, player.Contains("input.axes"));
    }

    [Fact]
    public void RenamePinDuplicateAndRestorePreserveFiles()
    {
        var lib = Library;
        var original = lib.Create(Path.Combine(Projects, "Old"), "Old", "0.1.12", false, null);
        var nameOnly = lib.Rename(original, "New", false, Projects, root);
        Assert.Equal(original.Path, nameOnly.Path);
        Assert.Equal("New", ProjectLibrary.Read(original.Path).Name);
        var renamed = lib.Rename(nameOnly, "Проект", true, Projects, root);
        Assert.False(File.Exists(original.Path));
        var changed = lib.PinVersion(renamed, "0.1.13");
        Assert.Equal("0.1.13", changed.EngineVersion);
        Assert.Throws<InvalidDataException>(() => lib.PinVersion(changed, "0.1.11"));
        var duplicate = lib.CopyForVersion(changed, Path.Combine(Projects, "Copy"), "0.1.12", "Copy");
        Assert.Equal("Copy", duplicate.Name);
        var folder = Path.GetDirectoryName(changed.Path)!;
        var marker = Path.Combine(folder, "myfile.txt");
        File.WriteAllText(marker, "test");
        lib.MoveToTrash(changed, Projects, root);
        Assert.False(File.Exists(changed.Path));
        var reopened = Library;
        reopened.Load();
        var entry = Assert.Single(reopened.Settings.Trash);
        Directory.CreateDirectory(folder);
        Assert.Throws<IOException>(() => reopened.Restore(entry));
        Directory.Delete(folder);
        Assert.Equal(changed, reopened.Restore(entry));
        Assert.Equal("test", File.ReadAllText(marker));
        Assert.True(File.Exists(duplicate.Path));
        Assert.Empty(reopened.Settings.Trash);
    }

    [Fact]
    public void LegacyAndNestedContainersAreProtected()
    {
        var lib = Library;
        var legacy = lib.Create(Projects, "Legacy", "0.1.13", false, null);
        Assert.Throws<IOException>(() => lib.MoveToTrash(legacy, Projects, root));
        var outer = lib.Create(Path.Combine(Projects, "Parent"), "P", "0.1.13", false, null);
        var nested = lib.Create(Path.Combine(Projects, "Parent", "Child"), "C", "0.1.13", false, null);
        lib.Remove(nested);
        Assert.Throws<IOException>(() => lib.MoveToTrash(outer, Projects, root));
        Assert.True(File.Exists(nested.Path));
    }
}
