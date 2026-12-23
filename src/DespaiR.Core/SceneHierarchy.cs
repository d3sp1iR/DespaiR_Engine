using System.Numerics;

namespace DespaiR.Core;

// World transforms are authoritative in both the simulator and scene files.
// With uniform positive scale, a relative transform is always another similarity.
public readonly record struct Pose2D(Vector2 Position, float Rotation, float Scale)
{
    public Pose2D RelativeTo(Pose2D parent) =>
        new(Vector2.Transform(Position - parent.Position, Turn(-parent.Rotation)) / parent.Scale,
            Rotation - parent.Rotation, Scale / parent.Scale);

    public Pose2D Under(Pose2D parent) =>
        new(parent.Position + Vector2.Transform(Position * parent.Scale, Turn(parent.Rotation)),
            Rotation + parent.Rotation, Scale * parent.Scale);

    public bool Valid => float.IsFinite(Position.X) && float.IsFinite(Position.Y)
        && float.IsFinite(Rotation) && float.IsFinite(Scale) && Scale > 0;

    private static Matrix3x2 Turn(float degrees) => Matrix3x2.CreateRotation((degrees % 360) * (MathF.PI / 180));
}

public sealed partial class Scene
{
    // ID zero is the document root. It never denotes a game object.
    private readonly Dictionary<EntityId, List<EntityId>> children = new() { [default] = [] };
    private readonly Dictionary<EntityId, EntityId> parents = [];
    private readonly HashSet<EntityId> groups = [], inactive = [];

    public EntityId Parent(EntityId id) => parents.GetValueOrDefault(id);
    public IReadOnlyList<EntityId> Children(EntityId parent = default) =>
        children.TryGetValue(parent, out var list) ? list.AsReadOnly() : Array.Empty<EntityId>();
    public int Index(EntityId id) => children[Parent(id)].IndexOf(id);
    public bool IsGroup(EntityId id) => groups.Contains(id);
    public bool ActiveSelf(EntityId id) => !inactive.Contains(id);
    public bool Active(EntityId id)
    {
        for (; id.IsValid; id = Parent(id))
            if (inactive.Contains(id)) return false;
        return true;
    }

    internal void Configure(EntityId id, bool group, bool active)
    {
        EnsureEntity(id);
        if (group) groups.Add(id); else groups.Remove(id);
        if (active) inactive.Remove(id); else inactive.Add(id);
    }

    public IEnumerable<EntityId> Ancestors(EntityId id)
    {
        for (var p = Parent(id); p.IsValid; p = Parent(p)) yield return p;
    }

    // Iterative traversal also handles deeply nested imported scenes.
    public IEnumerable<EntityId> Walk(EntityId root = default)
    {
        var stack = new Stack<EntityId>();
        stack.Push(root);
        while (stack.TryPop(out var id))
        {
            if (id.IsValid) yield return id;
            if (!children.TryGetValue(id, out var list)) continue;
            for (int i = list.Count - 1; i >= 0; i--) stack.Push(list[i]);
        }
    }

    public EntityId[] SelectionRoots(IEnumerable<EntityId> ids)
    {
        var set = ids.ToHashSet();
        return Walk().Where(id => set.Contains(id) && !Ancestors(id).Any(set.Contains)).ToArray();
    }

    public Pose2D WorldPose(EntityId id)
    {
        var a = Appearance(id);
        return new(GetPositionValue(id), a.Rotation, a.Scale);
    }

    public Pose2D LocalPose(EntityId id) => Parent(id) is { IsValid: true } parent
        ? WorldPose(id).RelativeTo(WorldPose(parent)) : WorldPose(id);

    internal void Place(EntityId id, EntityId parent, int index)
    {
        EnsureEntity(id);
        if (parent.IsValid) EnsureEntity(parent);
        if (parent == id || Ancestors(parent).Contains(id))
            throw new InvalidOperationException("Нельзя перенести объект в самого себя или своего потомка.");
        if (parent.IsValid && !WorldPose(id).RelativeTo(WorldPose(parent)).Valid)
            throw new InvalidOperationException("Масштаб родителя не позволяет сохранить мировую позу.");
        var target = children.GetValueOrDefault(parent);
        int count = (target?.Count ?? 0) - (Parent(id) == parent ? 1 : 0);
        if (index < 0 || index > count) throw new ArgumentOutOfRangeException(nameof(index));
        children[Parent(id)].Remove(id);
        if (target == null) children[parent] = target = [];
        target.Insert(index, id);
        if (parent.IsValid) parents[id] = parent; else parents.Remove(id);
    }

    private void TransformDescendants(EntityId id, Pose2D next)
    {
        if (!children.TryGetValue(id, out var list) || list.Count == 0) return;
        var old = WorldPose(id);
        if (old == next) return;
        var updates = new List<(EntityId, Pose2D)>();
        foreach (var child in Walk(id).Skip(1))
        {
            var pose = WorldPose(child);
            var result = old.Scale == next.Scale && old.Rotation == next.Rotation
                ? pose with { Position = pose.Position + (next.Position - old.Position) }
                : pose.RelativeTo(old).Under(next);
            if (!result.Valid) throw new ArgumentException("Преобразование выходит за допустимый диапазон.");
            updates.Add((child, result));
        }
        foreach (var (child, pose) in updates)
        {
            positions[child] = new(pose.Position);
            appearances[child] = Appearance(child) with { Rotation = pose.Rotation, Scale = pose.Scale };
        }
    }
}
