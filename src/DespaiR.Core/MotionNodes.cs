using System.Numerics;

namespace DespaiR.Core;

public sealed partial class GraphNodeRegistry
{
    private void RegisterMotion()
    {
        const GraphValueType xy = GraphValueType.Vector2, number = GraphValueType.Float, flag = GraphValueType.Bool;
        static GraphPort In(string id, GraphValueType type, bool required = true) => new(id, id, type, GraphPortDirection.Input, required);
        static GraphPort Out(string id, GraphValueType type) => new(id, id, type, GraphPortDirection.Output);
        static Dictionary<string, object?> Result(object value) => new() { ["result"] = value };
        var target = In("target", GraphValueType.EntityRef, false);
        Register(new()
        {
            Type = "scene.read",
            Ports = [target, Out("result", xy)],
            Evaluate = (ctx, _, v) => ctx.Scene is { } scene && (v.GetValueOrDefault("target") ?? ctx.Owner) is EntityId id
                && scene.Exists(id) ? Result(scene.GetPositionValue(id)) : throw new InvalidOperationException("Выберите существующий объект.")
        });
        Register(new() { Type = "time.delta", Ports = [Out("result", number)], Evaluate = (ctx, _, _) => Result(ctx.Gameplay.Delta) });
        Register(new()
        {
            Type = "input.axes",
            Ports = [Out("vector", xy), Out("run", flag), Out("pressed", flag)],
            Evaluate = (ctx, _, _) =>
            {
                var input = ctx.Gameplay.Input;
                var axis = ctx.Scene?.Orthogonal == false ? new IsometricProjection(64, 32).Unproject(input.Direction) : input.Direction;
                return new Dictionary<string, object?> { ["vector"] = axis, ["run"] = input.Run, ["pressed"] = axis != Vector2.Zero };
            }
        });
        Register(new()
        {
            Type = "select.number",
            Ports = [In("condition", flag), In("a", number), In("b", number), Out("result", number)],
            Evaluate = (_, _, v) => Result(Num(v[v["condition"] is true ? "a" : "b"]))
        });
        Register(new()
        {
            Type = "vector.make",
            Ports = [In("x", number), In("y", number), Out("result", xy)],
            Evaluate = (_, _, v) => Result(new Vector2((float)Num(v["x"]), (float)Num(v["y"])))
        });
        Register(new()
        {
            Type = "vector.split",
            Ports = [In("vector", xy), Out("x", number), Out("y", number)],
            Evaluate = (_, _, v) => new Dictionary<string, object?> { ["x"] = ((Vector2)v["vector"]!).X, ["y"] = ((Vector2)v["vector"]!).Y }
        });
        foreach (var op in new[] { "add", "subtract" })
            Register(new()
            {
                Type = "vector." + op,
                Ports = [In("a", xy), In("b", xy), Out("result", xy)],
                Evaluate = (_, _, v) => Result((Vector2)v["a"]! + (op == "add" ? 1 : -1) * (Vector2)v["b"]!)
            });
        foreach (var op in new[] { "length", "normalize", "scale", "limit" })
        {
            var ports = new List<GraphPort> { In("vector", xy), Out("result", op == "length" ? number : xy) };
            if (op is "scale" or "limit") ports.Add(In(op == "scale" ? "factor" : "limit", number));
            Register(new()
            {
                Type = "vector." + op,
                Ports = ports,
                Evaluate = (_, _, v) =>
                {
                    var vector = (Vector2)v["vector"]!;
                    float length = vector.Length();
                    if (op == "length") return Result(length);
                    if (op == "scale") return Result(vector * (float)Num(v["factor"]));
                    float max = op == "normalize" ? 1 : Math.Max(0, (float)Num(v["limit"]));
                    return Result(length == 0 || op == "limit" && length <= max ? vector : vector / length * max);
                }
            });
        }
        Register(new()
        {
            Type = "motion.offset",
            Ports = [In("exec", GraphValueType.Exec), In("delta", xy), target, In("bounded", flag, false), Out("completed", GraphValueType.Exec)]
        });
    }
}
