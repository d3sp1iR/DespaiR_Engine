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

public sealed record SpriteAppearance(string? Image = null, float Rotation = 0, float Scale = 1, bool Hidden = false, bool Locked = false, int Layer = 0, SpriteAnimation? Animation = null, Collider2D? Collider = null)
{
    public void Validate()
    {
        Animation?.Validate();
        Collider?.Validate();
        if (!float.IsFinite(Rotation) || !float.IsFinite(Scale) || Scale <= 0 ||
            (Image is not null && (string.IsNullOrWhiteSpace(Image) || Image.Contains(':') || Image.Contains('\\')
                || Image.Split('/').Any(part => part is "" or "." or "..") || !Image.EndsWith(".png", StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException("Некорректный путь PNG, угол или масштаб.");
    }
}

/// <summary>
/// A small, graphics-independent scene model. Entity IDs are never reused during
/// the lifetime of a scene, including after an entity is destroyed.
/// </summary>
public sealed partial class Scene
{
    private readonly Dictionary<EntityId, SpriteAppearance> appearances = [];
    private readonly Dictionary<EntityId, string> graphs = [];
    public string? GraphPath(EntityId id) => graphs.GetValueOrDefault(id);
    public void SetGraph(EntityId id, string? path)
    {
        EnsureEntity(id);
        if (path is null) { graphs.Remove(id); return; }
        if (path.Contains(':') || path.Contains('\\') || path.Split('/').Any(part => part is "" or "." or "..") ||
            !path.EndsWith(".drgraph", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Укажите файл .drgraph внутри проекта.");
        graphs[id] = path;
    }

    public bool Orthogonal { get; set; }
    public SpriteAppearance Appearance(EntityId entity)
    {
        EnsureEntity(entity);
        return appearances.GetValueOrDefault(entity) ?? new();
    }

    public void SetAppearance(EntityId entity, SpriteAppearance appearance)
    {
        EnsureEntity(entity);
        appearance.Validate();
        appearances[entity] = appearance;
    }

    private readonly Dictionary<EntityId, Position> positions = new();
    private readonly Dictionary<EntityId, string> names = new();
    private readonly Queue<ISceneCommand> commands = new();
    private readonly Dictionary<EntityId, Movement> movements = new();
    private ulong nextEntityId = 1;
    public TileMap TileMap { get; internal set; } = new();

    public int EntityCount => positions.Count;
    public int PendingCommandCount => commands.Count;

    internal IReadOnlyDictionary<EntityId, Position> Entities => positions;
    public IReadOnlyCollection<EntityId> EntityIds => positions.Keys;

    /// <summary>Creates a detached runtime snapshot, including entities, movement and tiles.</summary>
    public Scene Clone()
    {
        var copy = new Scene { Orthogonal = Orthogonal, TileMap = TileMap.Clone(), nextEntityId = nextEntityId };
        foreach (var item in graphs) copy.graphs.Add(item.Key, item.Value);
        foreach (var item in appearances) copy.appearances.Add(item.Key, item.Value);
        foreach (var (entity, position) in positions) copy.positions.Add(entity, position);
        foreach (var (entity, name) in names) copy.names.Add(entity, name);
        foreach (var (entity, movement) in movements) copy.movements.Add(entity, movement);
        foreach (var command in commands) copy.commands.Enqueue(command);
        return copy;
    }

    public EntityId CreateEntity(Vector2 position = default)
    {
        if (nextEntityId == 0) throw new InvalidOperationException("Entity ID space exhausted.");
        var id = new EntityId(nextEntityId);
        nextEntityId = unchecked(nextEntityId + 1);
        positions.Add(id, new Position(position));
        names.Add(id, $"Entity {id}");
        return id;
    }

    public string GetName(EntityId entity) => names.TryGetValue(entity, out var name)
        ? name : throw new KeyNotFoundException($"Entity {entity} does not exist.");

    public void SetName(EntityId entity, string name)
    {
        EnsureEntity(entity);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Name must not be empty.", nameof(name));
        names[entity] = name.Trim();
    }

    /// <summary>Creates an independent entity copy with a newly allocated ID and a unique display name.</summary>
    public EntityId DuplicateEntity(EntityId entity)
    {
        EnsureEntity(entity);
        var sourceName = GetName(entity);
        var copy = CreateEntity(GetPositionValue(entity));
        SetGraph(copy, GraphPath(entity));
        appearances[copy] = Appearance(entity);
        names[copy] = GetUniqueName(sourceName + " Copy", copy);
        return copy;
    }

    /// <summary>Returns a name that is not used by another entity in this scene.</summary>
    public string GetUniqueName(string preferredName, EntityId? ignoredEntity = null)
    {
        if (string.IsNullOrWhiteSpace(preferredName)) throw new ArgumentException("Name must not be empty.", nameof(preferredName));
        var baseName = preferredName.Trim();
        if (!names.Any(pair => pair.Value.Equals(baseName, StringComparison.OrdinalIgnoreCase) && pair.Key != ignoredEntity))
            return baseName;

        for (var suffix = 2; ; suffix++)
        {
            var candidate = $"{baseName} {suffix}";
            if (!names.Any(pair => pair.Value.Equals(candidate, StringComparison.OrdinalIgnoreCase) && pair.Key != ignoredEntity))
                return candidate;
        }
    }

    internal void AddLoadedEntity(EntityId entity, Vector2 position)
    {
        if (!entity.IsValid || positions.ContainsKey(entity))
            throw new InvalidOperationException($"Entity {entity} cannot be loaded.");
        positions.Add(entity, new Position(position));
        names.Add(entity, $"Entity {entity}");
        if (entity.Value >= nextEntityId)
        {
            nextEntityId = unchecked(entity.Value + 1);
            if (nextEntityId == 0) nextEntityId = 0;
        }
    }

    internal void RestoreEntity(EntityId entity, Vector2 position)
    {
        if (!entity.IsValid || positions.ContainsKey(entity))
            throw new InvalidOperationException($"Entity {entity} cannot be restored.");
        positions.Add(entity, new Position(position));
        names.Add(entity, $"Entity {entity}");
    }

    public bool DestroyEntity(EntityId entity)
    {
        graphs.Remove(entity);
        appearances.Remove(entity);
        names.Remove(entity);
        return positions.Remove(entity);
    }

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

    public void MoveTowards(EntityId entity, Vector2 target, float speed)
    {
        EnsureEntity(entity);
        if (!float.IsFinite(speed) || speed <= 0) throw new ArgumentOutOfRangeException(nameof(speed));
        if (!float.IsFinite(target.X) || !float.IsFinite(target.Y)) throw new ArgumentException("Target must be finite.", nameof(target));
        movements[entity] = new Movement(target, speed);
    }

    public bool IsMoving(EntityId entity) => movements.ContainsKey(entity);

    public void Enqueue(ISceneCommand command) => commands.Enqueue(command ?? throw new ArgumentNullException(nameof(command)));

    public void QueueCommand(ISceneCommand command) => Enqueue(command);

    /// <summary>Executes commands queued for one fixed simulation step.</summary>
    public void Simulate(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        var count = commands.Count;
        for (var i = 0; i < count; i++)
            commands.Dequeue().Execute(this, elapsed);

        foreach (var (entity, movement) in movements.ToArray())
        {
            if (!positions.TryGetValue(entity, out var position))
            {
                movements.Remove(entity);
                continue;
            }

            var distance = movement.Target - position.Value;
            var step = movement.Speed * (float)elapsed.TotalSeconds;
            if (distance.LengthSquared() <= step * step)
            {
                positions[entity] = new Position(movement.Target);
                movements.Remove(entity);
            }
            else if (step > 0)
            {
                positions[entity] = new Position(position.Value + Vector2.Normalize(distance) * step);
            }
        }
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

    private readonly record struct Movement(Vector2 Target, float Speed);
}
