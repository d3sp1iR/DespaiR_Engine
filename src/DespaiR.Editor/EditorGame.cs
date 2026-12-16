using DespaiR.Core;
using DespaiR.Graphics2D;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using NumVector2 = System.Numerics.Vector2;
using NumVector4 = System.Numerics.Vector4;

namespace DespaiR.Editor;

internal enum EditorTool { Selection, Move, Rotate, Scale, Tiles }

internal sealed partial class EditorGame : Game
{
    private readonly GraphicsDeviceManager graphics;
    private readonly IsometricGrid grid = new(32, 24);
    private readonly GameUI gameUi = new();
    private readonly string? projectPath;
    private readonly string? launchError;
    private Scene scene = new();
    private SceneHistory history = null!;
    private Scene? editScene;
    private SimulationClock? simulationClock;
    private bool isPlaying;
    private string? scenePath;
    private string status = "Новая сцена";
    private string console = "Готово.";
    private object? savedRevision;
    private bool dirty => history is not null && history.Revision != savedRevision;
    private string Root => projectPath is not null ? Path.GetDirectoryName(projectPath)! :
        scenePath is not null ? Path.GetDirectoryName(scenePath)! : Environment.CurrentDirectory;
    private bool saveAsPopup;
    private bool closeRequested;

    private bool exitApproved;
    private string saveAsName = "scene.scene.json";
    private EntityId? selected;

    private MouseState previousMouse;
    private KeyboardState previousKeyboard;
    private (int X, int Y)? hovered;
    private TileType selectedTile = TileType.Grass;
    private EditorTool tool = EditorTool.Selection;
    private readonly List<(int X, int Y, TileType Type)> stroke = [];
    private bool painting;

    private ImGuiRenderer ui = null!;
    private Camera camera = null!;
    private NumVector2 viewportSize;
    private GraphDocument graph = new();
    private GraphValidationResult graphValidation = new([]);
    private GraphRunResult? graphRun;
    private readonly GraphNodeRegistry graphRegistry = GraphNodeRegistry.CreateDefault();
    private string? graphPath;
    private bool graphPanel;
    private GraphNode? selectedGraphNode;
    private int uiClicks;

    public EditorGame(string? projectPath, string? launchError)
    {
        this.projectPath = projectPath;
        this.launchError = launchError;
        graphics = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1280, PreferredBackBufferHeight = 720 };
        IsFixedTimeStep = false;
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "DespaiR Editor";
        Window.FileDrop += (_, e) => dropped.AddRange(e.Files);
        Exiting += OnGameExiting;
    }

    protected override void Initialize()
    {
        base.Initialize();
        viewportSize = new NumVector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        camera = new Camera(viewportSize);
        previousMouse = Mouse.GetState();
        history = new SceneHistory(scene);
        var panel = new Panel("DemoPanel") { Position = new(18, 78), Size = new(250, 132) };
        var title = new Text("GameUI preview", "DemoTitle") { Position = new(14, 12), Size = new(220, 24) };
        var button = new Button("Click me", "DemoButton") { Position = new(14, 58), Size = new(140, 42), Action = "demo.click" };
        panel.Add(title); panel.Add(button); gameUi.Canvas.Add(panel);
        gameUi.RegisterAction("demo.click", () => { uiClicks++; status = $"UI clicked ({uiClicks})"; console = "GameUI button action invoked."; });
        graphRegistry.RegisterAction("demo.click", _ => { uiClicks++; status = $"Graph action ({uiClicks})"; return uiClicks; });
        LoadProjectScene();
        ScanAssets();
        Layout();
        FocusScene();
    }

    protected override void LoadContent()
    {
        ui = new ImGuiRenderer(this);
        ApplyTheme();
    }

    protected override void Update(GameTime gameTime)
    {
        viewportSize = new NumVector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        if (viewportSize.X < 1 || viewportSize.Y < 1) return;
        ui.BeginFrame(gameTime);
        Layout();
        DrawWorkspace();
        ProcessInput();
        if (isPlaying && simulationClock is { IsPaused: false } clock)
            clock.Advance(gameTime.ElapsedGameTime, scene);
        if (!graphPanel) DrawWorld();
        if (gameView) DrawGameUIPreview();
        ui.EndFrame();
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(20, 22, 25));
        ui.RenderDrawData();
        base.Draw(gameTime);
    }

    private void AddGraphNode(string type)
    {
        var node = graph.AddNode(type);
        node.X = 22 + (graph.Nodes.Count - 1) % 3 * 195;
        node.Y = 25 + (graph.Nodes.Count - 1) / 3 * 100;
        if (type == "constant.float") node.Values["value"] = System.Text.Json.Nodes.JsonValue.Create(1f);
        if (type == "invoke.action") node.Values["action"] = System.Text.Json.Nodes.JsonValue.Create("demo.click");
        selectedGraphNode = node; graphValidation = graph.Validate();
    }

    private void AutoWireGraph()
    {
        var start = graph.Nodes.FirstOrDefault(n => n.Type == "event.start");
        var action = graph.Nodes.FirstOrDefault(n => n.Type == "invoke.action");
        if (start is not null && action is not null && !graph.Connections.Contains(new(start.Id, "exec", action.Id, "exec"))) graph.Connect(start.Id, "exec", action.Id, "exec");

        var add = graph.Nodes.FirstOrDefault(n => n.Type == "math.add");
        var constants = graph.Nodes.Where(n => n.Type == "constant.float").OrderBy(n => n.Id).Take(2).ToArray();
        if (add is not null)
            for (var i = 0; i < constants.Length; i++)
            {
                var connection = new GraphConnection(constants[i].Id, "value", add.Id, i == 0 ? "a" : "b");
                if (!graph.Connections.Contains(connection)) graph.Connections.Add(connection);
            }
        graphValidation = graph.Validate();
        console = graphValidation.IsValid ? "Graph auto-wired (exec and compatible float ports)." : string.Join("\n", graphValidation.Diagnostics);
    }

    private void DrawGameUIPreview()
    {
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(viewMin, viewMax, true);
        foreach (var element in EnumerateUi(gameUi.Canvas))
        {
            var r = element.LayoutRect;
            var min = viewMin + new NumVector2(r.X, r.Y); var max = min + new NumVector2(r.Z, r.W);
            var color = element switch { Button b when b.IsHovered => ImGui.GetColorU32(new NumVector4(.25f, .7f, .95f, .95f)), Panel => ImGui.GetColorU32(new NumVector4(.08f, .1f, .16f, .92f)), _ => ImGui.GetColorU32(new NumVector4(.18f, .22f, .3f, .95f)) };
            draw.AddRectFilled(min, max, color, 4);
            if (element is Button button) draw.AddText(min + new NumVector2(10, 12), ImGui.GetColorU32(new NumVector4(1, 1, 1, 1)), button.Label);
            if (element is Text text) draw.AddText(min, ImGui.GetColorU32(new NumVector4(1, 1, 1, 1)), text.Value);
        }
        draw.PopClipRect();
    }

    private static IEnumerable<UiElement> EnumerateUi(UiElement root)
    {
        foreach (var child in root.Children) { yield return child; foreach (var nested in EnumerateUi(child)) yield return nested; }
    }

    private void StartPlay()
    {
        if (isPlaying) return;
        CancelGesture();
        graphPanel = false;
        gameView = true;
        editScene = scene;
        scene = scene.Clone();
        simulationClock = new SimulationClock(TimeSpan.FromSeconds(1d / 60d));
        isPlaying = true;
        status = "Игра запущена";
        graphRun = new GraphInterpreter(graphRegistry).Run(graph);
        console = graphRun.Success ? $"Play: сцена запущена; graph operations={graphRun.Operations}." : string.Join("\n", graphRun.Diagnostics);
    }

    private void StepPlay()
    {
        if (!isPlaying || simulationClock is null) return;
        if (!simulationClock.IsPaused) simulationClock.Pause();
        simulationClock.Step(scene);
        status = "Пауза";
    }

    private void StopPlay()
    {
        if (!isPlaying) return;
        scene = editScene ?? scene;
        editScene = null;
        simulationClock = null;
        isPlaying = false;
        gameView = false;
        if (selected is { } id && !scene.Exists(id)) selected = null;
        status = "Редактирование";
        console = "Stop: изменения игровой копии отброшены.";
    }

    private void Undo()
    {
        CancelGesture();
        NavigateHistory(true);
    }

    private void Redo()
    {
        CancelGesture();
        NavigateHistory(false);
    }

    private void NavigateHistory(bool undo)
    {
        if (isPlaying) return;
        var center = Cell(ViewCenter);
        if (!(undo ? history.Undo() : history.Redo())) return;
        PruneSelection();
        camera.Pan(ViewCenter - Screen(center));
        nameTarget = null;
        console = undo ? T("Действие отменено", "Undo") : T("Действие возвращено", "Redo");
    }

    private void ReplaceScene(Scene replacement, string? path)
    {
        CancelGesture();
        scene = replacement;
        history = new SceneHistory(scene);
        savedRevision = null;
        scenePath = path;
        Select(null);
        SetTool(EditorTool.Selection);
        graphPanel = gameView = false;
        ScanAssets();
        FocusScene();
        console = path ?? "Новая сцена";
    }

    private bool Save()
    {
        if (isPlaying) { console = "Остановите Play перед сохранением."; return false; }
        if (scenePath is null) { saveAsPopup = true; return false; }
        try
        {
            SceneSerializer.Save(scene, scenePath);
            savedRevision = history.Revision; console = $"Сохранено: {scenePath}"; status = "Сцена сохранена";
            return true;
        }
        catch (Exception ex) { console = $"Ошибка сохранения: {ex.Message}"; return false; }
    }

    private void ExitEditor()
    {
        exitApproved = true;
        savedRevision = history.Revision;
        base.Exit();
    }

    private bool SaveAs(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            if (projectPath is not null && !Path.IsPathRooted(path)) path = Path.Combine(Path.GetDirectoryName(projectPath)!, path);
            var fullPath = Path.GetFullPath(path);
            CopyLooseAssets(Path.GetDirectoryName(fullPath)!);
            SceneSerializer.Save(scene, fullPath);
            scenePath = fullPath; ScanAssets(); savedRevision = history.Revision; console = $"Сохранено: {scenePath}"; status = "Сцена сохранена";
            return true;
        }
        catch (Exception ex) { console = $"Ошибка сохранения: {ex.Message}"; return false; }
    }

    private void LoadProjectScene()
    {
        if (launchError is not null || projectPath is null) return;
        var resolved = EditorLaunch.ResolveScene(projectPath);
        if (resolved.Error is not null) { console = resolved.Error; HubLaunch.Report(resolved.Error); return; }
        try
        {
            scene = SceneSerializer.Load(resolved.ScenePath);
            history = new SceneHistory(scene); scenePath = resolved.ScenePath; status = $"Загружено: {scene.EntityCount} entities"; savedRevision = history.Revision;
            HubLaunch.Report(null);
        }
        catch (Exception ex) { console = $"Ошибка загрузки сцены: {ex.Message}"; HubLaunch.Report(console); history = new SceneHistory(scene); }
    }

    private void OnGameExiting(object? sender, ExitingEventArgs args)
    {
        if (exitApproved || !dirty) return;

        // Window-manager close requests are cancellable. Keep the game alive while
        // the modal asks whether the in-memory scene should be saved.
        args.Cancel = true;
        closeRequested = true;
    }

    protected override void UnloadContent()
    {
        ui?.Dispose(); base.UnloadContent();
    }
}
