using System.Numerics;

namespace DespaiR.Core;

public sealed partial class SceneHistory
{
    public EntityId CreateGroup(string name, Vector2 position, EntityId parent = default, int? index = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException(nameof(name));
        if (parent.IsValid && !Scene.Exists(parent)) throw new ArgumentException(nameof(parent));
        int gap = index ?? Scene.Children(parent).Count;
        if (gap < 0 || gap > Scene.Children(parent).Count) throw new ArgumentOutOfRangeException(nameof(index));
        var id = Scene.CreateEntity(position);
        Scene.SetName(id, name);
        Scene.Configure(id, true, true);
        Scene.Place(id, parent, gap);
        undo.Add(CaptureBranch(id, true) with { Label = "Создание группы" });
        redo.Clear();
        return id;
    }

    public void SetActive(EntityId id, bool active)
    {
        if (Scene.ActiveSelf(id) == active) return;
        Scene.Configure(id, Scene.IsGroup(id), active);
        undo.Add(new ActiveOperation(id, active));
        redo.Clear();
    }

    // Gap refers to the original list, before extracting the moving branches.
    public void Reparent(IEnumerable<EntityId> selection, EntityId parent = default, int? gap = null)
    {
        var ids = Scene.SelectionRoots(selection);
        if (ids.Length == 0) return;
        var siblings = Scene.Children(parent);
        int insert = gap ?? siblings.Count;
        if (insert < 0 || insert > siblings.Count) throw new ArgumentOutOfRangeException(nameof(gap));
        var moving = ids.ToHashSet();
        if (moving.Contains(parent) || Scene.Ancestors(parent).Any(moving.Contains))
            throw new InvalidOperationException("Нельзя перенести объект в самого себя или своего потомка.");
        if (parent.IsValid && ids.Any(id => !Scene.WorldPose(id).RelativeTo(Scene.WorldPose(parent)).Valid))
            throw new InvalidOperationException("Масштаб родителя не позволяет сохранить мировую позу.");
        var anchor = siblings.Skip(insert).FirstOrDefault(id => !moving.Contains(id));
        if (ids.All(id => Scene.Parent(id) == parent))
        {
            var rest = siblings.Where(id => !moving.Contains(id)).ToList();
            rest.InsertRange(anchor.IsValid ? rest.IndexOf(anchor) : rest.Count, ids);
            if (siblings.SequenceEqual(rest)) return;
        }
        int start = UndoCount;
        foreach (var id in ids)
        {
            var old = Scene.Parent(id);
            int from = Scene.Index(id);
            int to = anchor.IsValid ? Scene.Index(anchor) : Scene.Children(parent).Count;
            if (old == parent && from < to) to--;
            if (old == parent && from == to) continue;
            Scene.Place(id, parent, to);
            undo.Add(new PlaceOperation(id, old, from, parent, to));
        }
        GroupSince(start);
        redo.Clear();
    }

    private sealed record ActiveOperation(EntityId Id, bool Active) : IHistoryOperation
    {
        public void Undo(Scene scene) => scene.Configure(Id, scene.IsGroup(Id), !Active);
        public void Redo(Scene scene) => scene.Configure(Id, scene.IsGroup(Id), Active);
        public IHistoryOperation Repeat(Scene scene) => throw new InvalidOperationException();
    }

    private sealed record PlaceOperation(EntityId Id, EntityId From, int OldIndex, EntityId To, int NewIndex) : IHistoryOperation
    {
        public void Undo(Scene scene) => scene.Place(Id, From, OldIndex);
        public void Redo(Scene scene) => scene.Place(Id, To, NewIndex);
        public IHistoryOperation Repeat(Scene scene) => throw new InvalidOperationException();
    }

    private sealed record Node(EntityId Id, EntityId Parent, int Index, bool Group, bool Active, string Name,
        Vector2 Position, SpriteAppearance Appearance, string? Graph);

    private BranchOperation CaptureBranch(EntityId root, bool created) => new(
        Scene.Walk(root).Select(id => new Node(id, Scene.Parent(id), Scene.Index(id), Scene.IsGroup(id),
            Scene.ActiveSelf(id), Scene.GetName(id), Scene.GetPositionValue(id), Scene.Appearance(id), Scene.GraphPath(id))).ToArray(), created);

    private sealed record BranchOperation(Node[] Nodes, bool Created, string? Label = null) : IHistoryOperation
    {
        private void Apply(Scene scene, bool insert)
        {
            if (!insert) { scene.DestroyEntity(Nodes[0].Id); return; }
            foreach (var n in Nodes)
            {
                scene.RestoreEntity(n.Id, n.Position);
                scene.SetName(n.Id, n.Name);
                scene.SetAppearance(n.Id, n.Appearance);
                scene.SetGraph(n.Id, n.Graph);
                scene.Configure(n.Id, n.Group, n.Active);
                scene.Place(n.Id, n.Parent, n.Index);
            }
        }
        public void Undo(Scene scene) => Apply(scene, !Created);
        public void Redo(Scene scene) => Apply(scene, Created);
        public IHistoryOperation Repeat(Scene scene) => throw new InvalidOperationException();
    }
}
