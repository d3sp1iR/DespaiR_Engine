using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Runtime;

/// <summary>Headless-friendly runtime state used by the game and integration tests.</summary>
public sealed class RuntimeScene
{
    private readonly string scenePath;
    private readonly TimeSpan fixedStep;
    private Scene scene;
    private EntityId hero;
    private SimulationClock clock;
    public SceneGraphs Graphs { get; private set; } = null!;
    public string Root { get; private set; } = "";
    public string Message { get; private set; } = "";
    public void TriggerButton() => Graphs.Send("event.ui");
    private void AttachGraphs()
    {
        var folder = Path.GetDirectoryName(scenePath)!;
        Root = Path.GetFileName(folder).Equals("Scenes", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(folder)! : folder;
        Message = "";
        Graphs = new SceneGraphs(scene, GraphNodeRegistry.CreateDefault(), file => GraphSerializer.Load(Path.Combine(Root, file)), text => Message = text, fixedStep);
        clock.BeforeStep += Graphs.Step;
    }
    private (int X, int Y)? destination;

    public RuntimeScene(string scenePath, TimeSpan? fixedStep = null)
    {
        this.scenePath = Path.GetFullPath(scenePath);
        this.fixedStep = fixedStep ?? TimeSpan.FromMilliseconds(100);
        if (this.fixedStep <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(fixedStep));
        (scene, hero) = Load();
        clock = new SimulationClock(this.fixedStep);
        AttachGraphs();
    }

    public Scene Scene => scene;
    public SimulationClock Clock => clock;
    public bool IsPaused => clock.IsPaused;
    public void Pause() => clock.Pause();
    public void Resume() => clock.Resume();
    public void Step() => clock.Step(scene);
    public EntityId Hero => hero;
    public (int X, int Y)? Destination => destination;

    public void SetDestination(int x, int y)
    {
        if (!scene.Active(hero) || scene.IsGroup(hero)) return;
        destination = (x, y);
        scene.MoveTowards(hero, new Vector2(x, y), 5f);
    }

    public void Update(TimeSpan elapsed) { if (Graphs.RoundResult == null) clock.Advance(elapsed, scene); }

    public void Reset()
    {
        (scene, hero) = Load();
        clock = new SimulationClock(fixedStep);
        AttachGraphs();
        destination = null;
    }

    private (Scene, EntityId) Load()
    {
        var loaded = SceneSerializer.Load(scenePath);
        var entity = loaded.EntityCount == 0
            ? loaded.CreateEntity()
            : loaded.EntityIds.OrderBy(id => loaded.IsGroup(id) || !loaded.Active(id)).ThenBy(id => id).First();
        return (loaded, entity);
    }
}
