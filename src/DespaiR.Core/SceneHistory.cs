using System.Numerics;

namespace DespaiR.Core;

/// <summary>Provides undoable scene edits without any dependency on a window or editor UI.</summary>
public sealed class SceneHistory
{
    private readonly List<IHistoryOperation> undo = [];
    private readonly List<IHistoryOperation> redo = [];

    public SceneHistory(Scene scene)
    {
        Scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    public Scene Scene { get; }
    public bool CanUndo => undo.Count != 0;
    public bool CanRedo => redo.Count != 0;
    public int UndoCount => undo.Count;
    public int RedoCount => redo.Count;

    public EntityId CreateEntity(Vector2 position = default, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = Scene.CreateEntity(position);
        undo.Add(new CreateOperation(id, position, Scene.GetName(id)));
        redo.Clear();
        return id;
    }

    public bool DeleteEntity(EntityId entity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Scene.TryGetPosition(entity, out var position)) return false;
        var name = Scene.GetName(entity);
        Scene.DestroyEntity(entity);
        undo.Add(new DeleteOperation(entity, position.Value, name));
        redo.Clear();
        return true;
    }

    /// <summary>Moves an entity to an absolute position.</summary>
    public void MoveEntity(EntityId entity, Vector2 position, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var oldPosition = Scene.GetPositionValue(entity);
        if (oldPosition == position) return;
        Scene.SetPosition(entity, position);
        undo.Add(new MoveOperation(entity, oldPosition, position));
        redo.Clear();
    }

    public void Move(EntityId entity, Vector2 position, CancellationToken cancellationToken = default) =>
        MoveEntity(entity, position, cancellationToken);

    public EntityId DuplicateEntity(EntityId entity, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var copy = Scene.DuplicateEntity(entity);
        undo.Add(new CreateOperation(copy, Scene.GetPositionValue(copy), Scene.GetName(copy)));
        redo.Clear();
        return copy;
    }

    public void RenameEntity(EntityId entity, string name, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var oldName = Scene.GetName(entity);
        Scene.SetName(entity, name);
        if (oldName != Scene.GetName(entity)) { undo.Add(new RenameOperation(entity, oldName, Scene.GetName(entity))); redo.Clear(); }
    }

    public void PaintStroke(IEnumerable<(int X, int Y, TileType Type)> cells, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var changes = new List<TileChange>();
        var seen = new HashSet<(int X, int Y)>();
        foreach (var paint in cells)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Scene.TileMap.Contains(paint.X, paint.Y) || !seen.Add((paint.X, paint.Y))) continue;
            var before = Scene.TileMap[paint.X, paint.Y];
            var after = new TileCell(paint.Type);
            if (before != after) { Scene.TileMap[paint.X, paint.Y] = after; changes.Add(new(paint.X, paint.Y, before, after)); }
        }
        if (changes.Count != 0) { undo.Add(new TileStrokeOperation(changes)); redo.Clear(); }
    }

    public bool Undo(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (undo.Count == 0) return false;
        var operation = undo[^1];
        operation.Undo(Scene);
        undo.RemoveAt(undo.Count - 1);
        redo.Add(operation);
        return true;
    }

    public bool Redo(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (redo.Count == 0) return false;
        var operation = redo[^1];
        operation.Redo(Scene);
        redo.RemoveAt(redo.Count - 1);
        undo.Add(operation);
        return true;
    }

    /// <summary>Repeats the most recently executed edit as a new history entry.</summary>
    public bool Repeat(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (undo.Count == 0) return false;
        var operation = undo[^1].Repeat(Scene);
        undo.Add(operation);
        redo.Clear();
        return true;
    }

    public void Clear()
    {
        undo.Clear();
        redo.Clear();
    }

    private interface IHistoryOperation
    {
        void Undo(Scene scene);
        void Redo(Scene scene);
        IHistoryOperation Repeat(Scene scene);
    }

    private sealed record CreateOperation(EntityId Entity, Vector2 Position, string Name) : IHistoryOperation
    {
        public void Undo(Scene scene) => scene.DestroyEntity(Entity);
        public void Redo(Scene scene) { scene.RestoreEntity(Entity, Position); scene.SetName(Entity, Name); }
        public IHistoryOperation Repeat(Scene scene)
        {
            var id = scene.CreateEntity(Position);
            return new CreateOperation(id, Position, scene.GetName(id));
        }
    }

    private sealed record DeleteOperation(EntityId Entity, Vector2 Position, string Name) : IHistoryOperation
    {
        public void Undo(Scene scene) { scene.RestoreEntity(Entity, Position); scene.SetName(Entity, Name); }
        public void Redo(Scene scene) => scene.DestroyEntity(Entity);
        public IHistoryOperation Repeat(Scene scene)
        {
            if (!scene.TryGetPosition(Entity, out var current))
                throw new InvalidOperationException($"Entity {Entity} does not exist.");
            var name = scene.GetName(Entity);
            scene.DestroyEntity(Entity);
            return new DeleteOperation(Entity, current.Value, name);
        }
    }

    private readonly record struct TileChange(int X, int Y, TileCell Before, TileCell After);

    private sealed class TileStrokeOperation(List<TileChange> changes) : IHistoryOperation
    {
        public void Undo(Scene scene) { foreach (var c in changes) scene.TileMap[c.X, c.Y] = c.Before; }
        public void Redo(Scene scene) { foreach (var c in changes) scene.TileMap[c.X, c.Y] = c.After; }
        public IHistoryOperation Repeat(Scene scene)
        {
            var repeated = changes.Select(c => (c.X, c.Y, c.After.Type));
            var copy = new List<TileChange>();
            foreach (var (x, y, type) in repeated)
            {
                var before = scene.TileMap[x, y];
                var after = new TileCell(type);
                scene.TileMap[x, y] = after;
                copy.Add(new(x, y, before, after));
            }
            return new TileStrokeOperation(copy);
        }
    }

    private sealed record RenameOperation(EntityId Entity, string From, string To) : IHistoryOperation
    {
        public void Undo(Scene scene) => scene.SetName(Entity, From);
        public void Redo(Scene scene) => scene.SetName(Entity, To);
        public IHistoryOperation Repeat(Scene scene)
        {
            var from = scene.GetName(Entity);
            scene.SetName(Entity, To);
            return new RenameOperation(Entity, from, To);
        }
    }

    private sealed record MoveOperation(EntityId Entity, Vector2 From, Vector2 To) : IHistoryOperation
    {
        public void Undo(Scene scene) => scene.SetPosition(Entity, From);
        public void Redo(Scene scene) => scene.SetPosition(Entity, To);
        public IHistoryOperation Repeat(Scene scene)
        {
            var from = scene.GetPositionValue(Entity);
            scene.SetPosition(Entity, To);
            return new MoveOperation(Entity, from, To);
        }
    }
}

/// <summary>Short alias for code that treats the history as an undo/redo manager.</summary>
public sealed class UndoRedoHistory
{
    private readonly SceneHistory history;
    public UndoRedoHistory(Scene scene) => history = new SceneHistory(scene);
    public Scene Scene => history.Scene;
    public bool CanUndo => history.CanUndo;
    public bool CanRedo => history.CanRedo;
    public EntityId CreateEntity(Vector2 position = default, CancellationToken cancellationToken = default) => history.CreateEntity(position, cancellationToken);
    public bool DeleteEntity(EntityId entity, CancellationToken cancellationToken = default) => history.DeleteEntity(entity, cancellationToken);
    public void MoveEntity(EntityId entity, Vector2 position, CancellationToken cancellationToken = default) => history.MoveEntity(entity, position, cancellationToken);
    public bool Undo(CancellationToken cancellationToken = default) => history.Undo(cancellationToken);
    public bool Redo(CancellationToken cancellationToken = default) => history.Redo(cancellationToken);
    public bool Repeat(CancellationToken cancellationToken = default) => history.Repeat(cancellationToken);
}
