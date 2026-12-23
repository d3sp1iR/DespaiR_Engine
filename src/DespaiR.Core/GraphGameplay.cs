using System.Numerics;

namespace DespaiR.Core;

/// <summary>Keyboard axes in screen space and a one-shot pointer destination in scene units.</summary>
public readonly record struct GraphInput(Vector2 Direction, Vector2? Click = null, bool Interact = false, bool Run = false);

// State lives with the instance, never with the graph asset shared by several objects.
internal sealed class GraphGameplay
{
    private readonly Dictionary<string, Vector2> destinations = [];
    private readonly Dictionary<string, Queue<Vector2>> routes = [];
    private readonly HashSet<string> touching = [];
    private readonly Dictionary<string, double> timers = [];
    internal GraphInput Input { get; set; }
    internal double Delta { get; set; } = 1d / 60;
    internal bool HasKeyboard { get; set; }
    internal IEnumerable<Vector2> Destinations => destinations.Values;
    internal string? Result { get; private set; }
    internal double? Remaining => timers.Count == 0 ? null : timers.Values.Min();

    private static float Number(Dictionary<string, object?> values, string key)
    {
        float value = Convert.ToSingle(values[key]);
        if (!float.IsFinite(value) || value < 0 || (key != "radius" && value == 0))
            throw new InvalidDataException("Проверьте скорость, радиус и длительность.");
        return value;
    }

    internal string Execute(GraphExecutionContext ctx, GraphNode node, Dictionary<string, object?> values)
    {
        if (node.Type == "game.end")
        {
            Result = values["text"]?.ToString() ?? "";
            if (string.IsNullOrWhiteSpace(Result)) Result = "Раунд завершён";
            return "";
        }
        if (node.Type == "game.timer")
        {
            double before = timers.GetValueOrDefault(node.Id, Number(values, "seconds"));
            double left = Math.Max(0, before - Delta);
            timers[node.Id] = left < 1e-9 ? 0 : left;
            return before > 0 && timers[node.Id] == 0 ? "elapsed" : "";
        }

        if (ctx.Scene is not { } scene || ctx.Owner is not EntityId owner || !scene.Exists(owner))
            throw new InvalidOperationException("Назначьте граф объекту.");
        var start = scene.GetPositionValue(owner);
        float step = (float)(Number(values, "speed") * Delta);
        if (Input.Run && node.Type is "control.wasd" or "control.tap") step *= 1.7f;
        Vector2 Limit(Vector2 p) => values.GetValueOrDefault("bounded") is true
            ? Vector2.Clamp(p, Vector2.Zero, new(scene.TileMap.Width - 1, scene.TileMap.Height - 1)) : p;
        Vector2 Towards(Vector2 goal)
        {
            var d = goal - start;
            return d.LengthSquared() <= step * step ? goal : start + Vector2.Normalize(d) * step;
        }

        switch (node.Type)
        {
            case "control.wasd":
                if (Input.Direction == Vector2.Zero) return "";
                var axis = scene.Orthogonal ? Input.Direction : new IsometricProjection(64, 32).Unproject(Input.Direction);
                var next = Limit(start + Vector2.Normalize(axis) * step);
                next = scene.MoveWithCollisions(owner, next);
                return next != start ? "moving" : "";
            case "control.tap":
                if (HasKeyboard && Input.Direction != Vector2.Zero)
                {
                    routes.Remove(node.Id);
                    destinations.Remove(node.Id);
                    return "";
                }
                if (Input.Click is { } point)
                {
                    destinations[node.Id] = Limit(point);
                    routes[node.Id] = scene.Route(owner, Limit(point), values.GetValueOrDefault("bounded") is true);
                }
                if (!destinations.TryGetValue(node.Id, out var goal)) return "";
                var route = routes[node.Id];
                if (route.TryPeek(out var waypoint)) goal = waypoint;
                var position = Towards(goal);
                position = scene.MoveWithCollisions(owner, position);
                if (position == start && position != goal) { destinations.Remove(node.Id); return ""; }
                if (position != goal) return "";
                if (route.Count > 0) { route.Dequeue(); return ""; }
                routes.Remove(node.Id);
                destinations.Remove(node.Id);
                return "arrived";
            case "ai.chase":
                if (values["prey"] is not EntityId target || owner == target || !scene.Active(target) || !scene.TryGetPosition(target, out var prey))
                {
                    touching.Remove(node.Id);
                    return "";
                }
                float radius = Number(values, "radius");
                if (Vector2.Distance(start, prey.Value) > radius)
                {
                    var end = Towards(prey.Value);
                    end = scene.MoveWithCollisions(owner, end);
                    if (Vector2.Distance(end, prey.Value) > radius)
                    {
                        touching.Remove(node.Id);
                        return "";
                    }
                }
                return touching.Add(node.Id) ? "caught" : "";
            default: throw new InvalidOperationException(node.Type);
        }
    }
}
