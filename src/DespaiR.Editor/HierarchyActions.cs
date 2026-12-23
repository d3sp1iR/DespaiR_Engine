using DespaiR.Core;
using ImGuiNET;
using System.Text.Json;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private readonly HashSet<EntityId> hidden = [], locked = [], folded = [];
    private EntityId? reveal, rangeAnchor, treeDrag;
    private bool localPose = true, focusSearch;
    private sealed record PersonalTree(ulong[] Hidden, ulong[] Locked, ulong[] Folded);
    private string TreeFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "DespaiR", "Hierarchy", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(scenePath!)))) + ".json");

    private void ReadTree()
    {
        search = "";
        rangeAnchor = reveal = treeDrag = null;
        hidden.Clear(); locked.Clear(); folded.Clear();
        try
        {
            if (scenePath != null && File.Exists(TreeFile) && JsonSerializer.Deserialize<PersonalTree>(File.ReadAllText(TreeFile)) is { } settings)
            {
                void Restore(HashSet<EntityId> set, ulong[] values) =>
                    set.UnionWith((values ?? []).Select(value => new EntityId(value)).Where(id => !id.IsValid || scene.Exists(id)));
                Restore(hidden, settings.Hidden);
                Restore(locked, settings.Locked);
                Restore(folded, settings.Folded);
                return;
            }
        }
        catch (Exception ex) { console = ex.Message; }
        foreach (var id in scene.EntityIds)
        {
            if (scene.Appearance(id).Locked) locked.Add(id);
            if (scene.Children(id).Count > 5) folded.Add(id);
        }
    }

    private void WriteTree()
    {
        if (scenePath == null) return;
        try
        {
            ulong[] Ids(HashSet<EntityId> set) => set.Where(id => !id.IsValid || scene.Exists(id)).Select(id => id.Value).ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(TreeFile)!);
            File.WriteAllText(TreeFile, JsonSerializer.Serialize(new PersonalTree(Ids(hidden), Ids(locked), Ids(folded))));
        }
        catch (Exception ex) { console = ex.Message; }
    }

    private void Toggle(HashSet<EntityId> set, EntityId id)
    {
        if (!set.Remove(id)) set.Add(id);
        WriteTree();
    }

    private EntityId Restriction(HashSet<EntityId> set, EntityId id)
    {
        for (; id.IsValid; id = scene.Parent(id)) if (set.Contains(id)) return id;
        return default;
    }
    private bool Locked(EntityId id) => Restriction(locked, id).IsValid;
    private bool Hidden(EntityId id) => Restriction(hidden, id).IsValid;
    private bool CanEdit => !isPlaying && selection.Count > 0 && selection.All(id => scene.Exists(id) && !Locked(id));
    private bool CanChangeBranch => CanEdit && !locked.Any(id => scene.Exists(id) && scene.Ancestors(id).Any(selection.Contains));

    private void Reveal(EntityId id)
    {
        folded.Remove(default);
        reveal = id;
        foreach (var parent in scene.Ancestors(id)) folded.Remove(parent);
    }

    private void ChooseNew(EntityId id)
    {
        search = "";
        Select(id);
        Reveal(id);
    }

    private void MoveBranches(EntityId parent, int? gap = null)
    {
        if (!CanEdit || Locked(parent)) return;
        try
        {
            history.Reparent(selection, parent, gap);
            if (selected is { } id) Reveal(id);
        }
        catch (InvalidOperationException ex) { console = ex.Message; }
    }

    private void NewGroup(bool wrap, EntityId parent = default)
    {
        if (isPlaying || Locked(parent) || (wrap && !CanEdit)) return;
        var roots = wrap ? scene.SelectionRoots(selection) : [];
        int start = history.UndoCount;
        var point = parent.IsValid ? scene.GetPositionValue(parent) : Cell(ViewCenter);
        int? index = null;
        if (wrap)
        {
            point = roots.Aggregate(V.Zero, (p, id) => p + scene.GetPositionValue(id) / roots.Length);
            if (roots.All(id => scene.Parent(id) == scene.Parent(roots[0])))
            {
                parent = scene.Parent(roots[0]);
                index = scene.Index(roots[0]);
            }
        }
        var group = history.CreateGroup(scene.GetUniqueName(T("Группа", "Group")), point, parent, index);
        if (wrap) history.Reparent(roots, group);
        history.GroupSince(start);
        ChooseNew(group);
        rename = true;
    }

    private void Ungroup()
    {
        if (!CanEdit || selected is not { } group || selection.Count != 1 || !scene.IsGroup(group)) return;
        var members = scene.Children(group).ToArray();
        int start = history.UndoCount;
        history.Reparent(members, scene.Parent(group), scene.Index(group));
        history.DeleteEntity(group);
        history.GroupSince(start);
        Select(null);
        foreach (var id in members) Select(id, true);
    }

    private GraphDocument GraphFor(string path)
    {
        var file = Path.GetFullPath(path, Root);
        return tabs.TryGetValue(file, out var tab) ? tab.Document : GraphSerializer.Load(file);
    }

    private IEnumerable<(GraphNode Node, string Port, EntityId Target)> References(GraphDocument doc)
    {
        foreach (var node in doc.Nodes)
            foreach (var (key, value) in node.Values)
                if (graphRegistry.Port(node, key, GraphPortDirection.Input)?.Type == GraphValueType.EntityRef
                    && ulong.TryParse(value?.ToString(), out var target)
                    && !doc.Connections.Any(c => c.ToNode == node.Id && c.ToPort == key))
                    yield return (node, key, new(target));
    }

    private sealed record Clip(EntityId Id, EntityId Parent, bool Root, bool Group, bool Active, string Name,
        V Point, SpriteAppearance Sprite, string? Graph);
    private readonly List<Clip> clipboard = [];

    private List<Clip> CaptureSelection()
    {
        var result = new List<Clip>();
        foreach (var root in scene.SelectionRoots(selection))
            foreach (var id in scene.Walk(root))
                result.Add(new(id, scene.Parent(id), id == root, scene.IsGroup(id), scene.ActiveSelf(id),
                    scene.GetName(id), scene.GetPositionValue(id), scene.Appearance(id), scene.GraphPath(id)));
        return result;
    }

    private void CopySelection() { clipboard.Clear(); clipboard.AddRange(CaptureSelection()); }
    private void Paste() => InsertBranches(clipboard, V.One, false);
    private void Duplicate() { if (CanEdit) InsertBranches(CaptureSelection(), V.UnitX, true); }

    private void InsertBranches(List<Clip> items, V offset, bool duplicate)
    {
        if (isPlaying || items.Count == 0) return;
        var map = new Dictionary<EntityId, EntityId>();
        int start = history.UndoCount;
        Select(null);
        foreach (var n in items)
        {
            var parent = n.Root ? duplicate ? n.Parent : default : map[n.Parent];
            int? index = n.Root && duplicate ? scene.Index(n.Id) + 1 : null;
            string name = n.Root ? scene.GetUniqueName(n.Name + T(" копия", " Copy")) : n.Name;
            var id = n.Group ? history.CreateGroup(name, n.Point + offset, parent, index) : history.CreateEntity(n.Point + offset);
            if (!n.Group)
            {
                history.RenameEntity(id, name);
                if (parent.IsValid || index != null) history.Reparent([id], parent, index);
            }
            history.SetAppearance(id, n.Sprite with { Locked = false });
            history.SetActive(id, n.Active);
            map.Add(n.Id, id);
            if (n.Root) Select(id, true);
        }
        // Shared graphs remain shared unless an internal reference needs a new ID.
        var bindings = new Dictionary<string, string>();
        foreach (var n in items)
        {
            if (n.Graph is not { } path) continue;
            if (!bindings.TryGetValue(path, out var binding))
            {
                binding = path;
                try
                {
                    var copy = GraphSerializer.Deserialize(GraphSerializer.Serialize(GraphFor(path)));
                    var refs = References(copy).Where(r => map.ContainsKey(r.Target)).ToArray();
                    if (refs.Length > 0)
                    {
                        foreach (var r in refs) r.Node.Values[r.Port] = map[r.Target].ToString();
                        copy.Id = Guid.NewGuid().ToString("N");
                        int i = 0;
                        do binding = $"Graphs/{Path.GetFileNameWithoutExtension(path)}_copy{++i}.drgraph";
                        while (File.Exists(Path.Combine(Root, binding)) || tabs.ContainsKey(Path.Combine(Root, binding)));
                        var file = Path.GetFullPath(binding, Root);
                        tabs[file] = new(copy, file);
                    }
                }
                catch (Exception ex) { console = ex.Message; }
                bindings[path] = binding;
            }
            history.SetGraph(map[n.Id], binding);
        }
        history.GroupSince(start);
        search = "";
        if (selected is { } last) Reveal(last);
    }

    private EntityId[] deleteRoots = [];
    private string? deleteText;
    private void DeleteSelected()
    {
        if (!CanChangeBranch) { console = T("Сначала снимите блокировку", "Unlock the selection first"); return; }
        deleteRoots = scene.SelectionRoots(selection);
        var removing = deleteRoots.SelectMany(scene.Walk).ToHashSet();
        var warnings = new HashSet<string>();
        foreach (var owner in scene.EntityIds.Where(id => !removing.Contains(id)))
        {
            if (scene.GraphPath(owner) is not { } path) continue;
            try
            {
                foreach (var r in References(GraphFor(path)).Where(r => removing.Contains(r.Target)))
                    warnings.Add($"{scene.GetName(owner)}  /  {Path.GetFileName(path)}  >  {scene.GetName(r.Target)} #{r.Target}");
            }
            catch { warnings.Add(T("Не удалось проверить ", "Could not check ") + path); }
        }
        deleteText = T("Будут удалены объекты и их потомки", "Objects and descendants to remove") + $" ({removing.Count})\n"
            + string.Join(", ", deleteRoots.Take(4).Select(scene.GetName)) + (deleteRoots.Length > 4 ? "..." : "");
        if (warnings.Count != 0) deleteText += "\n\n" + T("Проверьте ссылки Graph", "Check Graph references") + "\n" + string.Join("\n", warnings);
    }

    private void DeleteDialog()
    {
        const string key = "###deleteBranches";
        string title = T("Удалить из сцены?", "Delete from scene?") + key;
        if (deleteText != null && !ImGui.IsPopupOpen(title)) ImGui.OpenPopup(title);
        if (!ImGui.BeginPopupModal(title, ImGuiWindowFlags.AlwaysAutoResize)) return;
        ImGui.BeginChild("##details", new(410, Math.Clamp(ImGui.CalcTextSize(deleteText!, false, 395).Y + 16, 55, 240)));
        ImGui.TextWrapped(deleteText!);
        ImGui.EndChild();
        bool cancel = ActionButton(T("Отмена", "Cancel")) || ImGui.IsKeyPressed(ImGuiKey.Escape);
        ImGui.SameLine();
        bool remove = ActionButton(T("Удалить", "Delete"), true);
        if (remove && CanChangeBranch)
        {
            int start = history.UndoCount;
            foreach (var id in deleteRoots) history.DeleteEntity(id);
            history.GroupSince(start);
            PruneSelection();
        }
        if (cancel || remove) { deleteText = null; ImGui.CloseCurrentPopup(); }
        ImGui.EndPopup();
    }
}
