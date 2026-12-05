using System.Numerics;

namespace DespaiR.Core;

/// <summary>A monotonically allocated identifier for an entity in a scene.</summary>
public readonly record struct EntityId(ulong Value) : IComparable<EntityId>
{
    public bool IsValid => Value != 0;
    public int CompareTo(EntityId other) => Value.CompareTo(other.Value);
    public override string ToString() => Value.ToString();
}

/// <summary>The minimum transform data currently owned by the simulation.</summary>
public struct Position
{
    public Vector2 Value { get; set; }

    public Position(Vector2 value) => Value = value;
}

/// <summary>Command executed exactly once at the beginning of a simulation step.</summary>
public interface ISceneCommand
{
    void Execute(Scene scene, TimeSpan elapsed);
}

/// <summary>Translates an entity by a fixed amount when the command is executed.</summary>
public readonly record struct MoveEntityCommand(EntityId Entity, Vector2 Delta) : ISceneCommand
{
    public void Execute(Scene scene, TimeSpan elapsed) => scene.Translate(Entity, Delta);
}

/// <summary>
/// A small, graphics-independent scene model. Entity IDs are never reused during
/// the lifetime of a scene, including after an entity is destroyed.
/// </summary>
public sealed class Scene
{
    private readonly Dictionary<EntityId, Position> positions = new();
    private readonly Queue<ISceneCommand> commands = new();
    private ulong nextEntityId = 1;

    public int EntityCount => positions.Count;
    public int PendingCommandCount => commands.Count;

    public EntityId CreateEntity(Vector2 position = default)
    {
        if (nextEntityId == 0) throw new InvalidOperationException("Entity ID space exhausted.");
        var id = new EntityId(nextEntityId);
        nextEntityId = unchecked(nextEntityId + 1);
        positions.Add(id, new Position(position));
        return id;
    }

    public bool DestroyEntity(EntityId entity) => positions.Remove(entity);

    public bool Exists(EntityId entity) => positions.ContainsKey(entity);

    public Position GetPosition(EntityId entity) => positions.TryGetValue(entity, out var position)
        ? position
        : throw new KeyNotFoundException($"Entity {entity} does not exist.");

    public bool TryGetPosition(EntityId entity, out Position position) => positions.TryGetValue(entity, out position);

    public Vector2 GetPositionValue(EntityId entity) => GetPosition(entity).Value;

    public void SetPosition(EntityId entity, Vector2 position)
    {
        EnsureEntity(entity);
        positions[entity] = new Position(position);
    }

    public void Enqueue(ISceneCommand command) => commands.Enqueue(command ?? throw new ArgumentNullException(nameof(command)));

    public void QueueCommand(ISceneCommand command) => Enqueue(command);

    /// <summary>Executes commands queued for one fixed simulation step.</summary>
    public void Simulate(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        var count = commands.Count;
        for (var i = 0; i < count; i++)
            commands.Dequeue().Execute(this, elapsed);
    }

    public void Step(TimeSpan elapsed) => Simulate(elapsed);

    internal void Translate(EntityId entity, Vector2 delta)
    {
        EnsureEntity(entity);
        positions[entity] = new Position(positions[entity].Value + delta);
    }

    private void EnsureEntity(EntityId entity)
    {
        if (!positions.ContainsKey(entity))
            throw new KeyNotFoundException($"Entity {entity} does not exist.");
    }
}
