using System.Numerics;

namespace DespaiR.Core;

public enum ColliderShape { Box, Circle }

// Dimensions and offsets are in scene units, independent of sprite pixels and rotation.
public sealed record Collider2D(ColliderShape Shape = ColliderShape.Box, float Width = 1, float Height = 1,
    float Radius = .5f, float OffsetX = 0, float OffsetY = 0, int Layer = 0, int Mask = 255,
    bool Trigger = false, bool Enabled = true)
{
    [System.Text.Json.Serialization.JsonIgnore] public Vector2 Offset => new(OffsetX, OffsetY);
    [System.Text.Json.Serialization.JsonIgnore] public Vector2 Half => new(Width / 2, Height / 2);
    internal float Extent => Shape == ColliderShape.Circle ? Radius : Math.Min(Width, Height) / 2;
    internal void Validate()
    {
        if (!Enum.IsDefined(Shape) || !float.IsFinite(Width + Height + Radius) || !float.IsFinite(OffsetX) || !float.IsFinite(OffsetY) ||
            Width < .02f || Height < .02f || Radius < .01f || Layer is < 0 or > 7 || Mask is < 0 or > 255)
            throw new ArgumentException("Проверьте размеры, слой и маску коллайдера.");
    }

    public bool Overlaps(Vector2 position, Collider2D other, Vector2 target)
    {
        if (!Enabled || !other.Enabled || (Mask & (1 << other.Layer)) == 0 || (other.Mask & (1 << Layer)) == 0) return false;
        var distance = Vector2.Abs(position + Offset - target - other.Offset);
        if (Shape == ColliderShape.Box && other.Shape == ColliderShape.Box)
        {
            var sum = Half + other.Half;
            return distance.X < sum.X && distance.Y < sum.Y;
        }
        if (Shape == ColliderShape.Circle && other.Shape == ColliderShape.Circle)
            return distance.LengthSquared() < (Radius + other.Radius) * (Radius + other.Radius);
        var circle = Shape == ColliderShape.Circle ? this : other;
        var box = Shape == ColliderShape.Box ? this : other;
        return Vector2.Max(distance - box.Half, Vector2.Zero).LengthSquared() < circle.Radius * circle.Radius;
    }
}

public sealed partial class Scene
{
    private bool Blocked(EntityId id, Collider2D own, Vector2 p)
    {
        foreach (var (other, style) in appearances)
            if (other != id && Active(other) && style.Collider is { Enabled: true, Trigger: false } obstacle &&
                own.Overlaps(p, obstacle, GetPositionValue(other))) return true;
        return false;
    }

    // Plan on the finite tile map using the actor's actual collider. Free scenes keep direct movement.
    internal Queue<Vector2> Route(EntityId id, Vector2 goal, bool bounded)
    {
        var path = new Queue<Vector2>();
        if (!bounded || Appearance(id).Collider is not { Enabled: true, Trigger: false } own) return path;
        var start = GetPositionValue(id);
        bool Clear(Vector2 from, Vector2 to)
        {
            int steps = (int)Math.Clamp(MathF.Ceiling(Vector2.Distance(from, to) / own.Extent), 1, 512);
            for (int i = 1; i <= steps; i++)
                if (Blocked(id, own, Vector2.Lerp(from, to, i / (float)steps))) return false;
            return true;
        }
        if (Clear(start, goal)) return path;
        var first = new Vector2(MathF.Round(start.X), MathF.Round(start.Y));
        if (!Clear(start, first)) return path;
        var open = new PriorityQueue<Vector2, float>();
        var cost = new Dictionary<Vector2, int> { { first, 0 } };
        var parent = new Dictionary<Vector2, Vector2>();
        open.Enqueue(first, 0);
        var best = first;
        var offsets = new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY };
        while (open.TryDequeue(out var current, out _) && cost.Count <= 2048)
        {
            if (Vector2.DistanceSquared(current, goal) < Vector2.DistanceSquared(best, goal)) best = current;
            if (Vector2.DistanceSquared(current, goal) <= 1 && Clear(current, goal)) { best = current; break; }
            foreach (var offset in offsets)
            {
                var next = current + offset;
                int steps = cost[current] + 1;
                if (!TileMap.Contains((int)next.X, (int)next.Y) || cost.GetValueOrDefault(next, int.MaxValue) <= steps ||
                    !Clear(current, next)) continue;
                parent[next] = current;
                cost[next] = steps;
                open.Enqueue(next, steps + Vector2.Distance(next, goal));
            }
        }
        var chain = new List<Vector2> { best };
        while (parent.TryGetValue(chain[^1], out var previous)) chain.Add(previous);
        for (int i = chain.Count - 1; i >= 0;)
        {
            int end = i;
            while (end > 0 && Clear(start, chain[end - 1])) end--;
            start = chain[end];
            path.Enqueue(start);
            i = end - 1;
        }
        return path;
    }

    public Vector2 MoveWithCollisions(EntityId id, Vector2 goal)
    {
        if (!float.IsFinite(goal.X) || !float.IsFinite(goal.Y)) throw new ArgumentException("Некорректная точка движения.");
        var start = GetPositionValue(id);
        if (Appearance(id).Collider is not { Enabled: true, Trigger: false } own)
        {
            SetPosition(id, goal);
            return goal;
        }
        // Small substeps prevent crossing thin walls. Resolve each axis separately for sliding.
        var delta = goal - start;
        int steps = (int)Math.Clamp(MathF.Ceiling(delta.Length() / own.Extent), 1, 4096);
        if (delta.Length() > 4096 * own.Extent) throw new ArgumentException("Слишком большой шаг коллизии.");
        var pos = start;
        for (int i = 1; i <= steps; i++)
        {
            var end = i == steps ? goal : start + delta * (i / (float)steps);
            var candidate = new Vector2(pos.X + Math.Clamp(end.X - pos.X, -own.Extent, own.Extent), pos.Y);
            if (!Blocked(id, own, candidate)) pos = candidate;
            candidate = new(pos.X, pos.Y + Math.Clamp(end.Y - pos.Y, -own.Extent, own.Extent));
            if (!Blocked(id, own, candidate)) pos = candidate;
        }
        SetPosition(id, pos);
        return pos;
    }
}
