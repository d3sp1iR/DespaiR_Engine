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
    private static readonly TimeSpan PlayStep = TimeSpan.FromSeconds(1d / 60d);
    private SimulationClock? simulationClock;
    private bool AcceptGameInput => IsActive && gameView && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup) &&
        !ImGui.GetIO().WantTextInput && !ImGui.IsAnyItemActive();
    private bool isPlaying;
    private string? scenePath;
    private string status = "Новая сцена";
    private string console = "Готово.";
    private object? savedRevision;
    private bool dirty => history is not null && (history.Revision != savedRevision || GraphDirty);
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
    private GraphValidationResult graphValidation = new([]);
    private GraphRunResult? graphRun;
    private readonly GraphNodeRegistry graphRegistry = GraphNodeRegistry.CreateDefault();
    private bool graphPanel;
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
        var panel = new Panel("DemoPanel") { Position = new(12, 12), Size = new(194, 100) };
        var title = new Text("DespaiR Graph", "DemoTitle") { Position = new(14, 12), Size = new(160, 24) };
        var button = new Button("Действие", "DemoButton") { Position = new(14, 43), Size = new(140, 42), Action = "demo.click" };
        panel.Add(title); panel.Add(button); gameUi.Canvas.Add(panel);
        gameUi.RegisterAction("demo.click", () => { playingGraphs?.Send("event.ui"); });
        graphRegistry.RegisterAction("demo.click", _ => { uiClicks++; status = $"Graph action ({uiClicks})"; return uiClicks; });
        LoadProjectScene();
        ReadTree();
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
        if (isPlaying && AcceptGameInput && playingGraphs?.RoundResult == null && simulationClock is { IsPaused: false } clock)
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

    private void DrawGameUIPreview()
    {
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(viewMin, viewMax, true);
        if (playingGraphs is { } running)
        {
            foreach (var goal in running.Destinations)
            {
                var point = Screen(goal);
                draw.AddCircle(point, 10, Ink(0xFBD786), 24, 2);
                draw.AddCircleFilled(point, 3, Ink(0xFBD786));
            }
            if (running.Nearby is { } interaction && running.RoundResult == null)
            {
                var hint = "E   " + interaction.Prompt;
                var size = ImGui.CalcTextSize(hint) + new NumVector2(24, 14);
                var pos = Screen(scene.GetPositionValue(interaction.Owner)) - new NumVector2(size.X / 2, 68);
                pos = NumVector2.Max(viewMin, NumVector2.Min(pos, viewMax - size));
                draw.AddRectFilled(pos, pos + size, Ink(Field), 5);
                draw.AddText(pos + new NumVector2(12, 7), Ink(0xFAD79A), hint);
            }
            if (running.Inventory.Count != 0 && running.RoundResult == null)
                draw.AddText(viewMin + new NumVector2(14, 10), Ink(0xFAD79A), "Сумка   /   " + string.Join("   ·   ", running.Inventory));
            if (running.RoundResult is { } result)
            {
                draw.AddRectFilled(viewMin, viewMax, 0x88000000);
                var center = ViewCenter;
                var heading = ImGui.CalcTextSize(result);
                var half = new NumVector2(Math.Max(153, heading.X / 2 + 26), 52);
                draw.AddRectFilled(center - half, center + half, Ink(Surface), 9);
                draw.AddRect(center - half, center + half, Ink(Edge), 9);
                draw.AddText(center - new NumVector2(heading.X / 2, 26), Ink(Light), result);
                const string again = "R   /   Сыграть ещё";
                draw.AddText(center + new NumVector2(-ImGui.CalcTextSize(again).X / 2, 10), Ink(Green), again);
            }
        }
        if (playingGraphs?.HasButton == true)
            foreach (var element in EnumerateUi(gameUi.Canvas))
            {
                var r = element.LayoutRect;
                var min = viewMin + new NumVector2(r.X, r.Y); var max = min + new NumVector2(r.Z, r.W);
                var color = element switch { Button b when b.IsHovered => ImGui.GetColorU32(new NumVector4(.25f, .7f, .95f, .95f)), Panel => ImGui.GetColorU32(new NumVector4(.08f, .1f, .16f, .92f)), _ => ImGui.GetColorU32(new NumVector4(.18f, .22f, .3f, .95f)) };
                draw.AddRectFilled(min, max, color, 4);
                if (element is Button button) draw.AddText(min + new NumVector2(10, 12), ImGui.GetColorU32(new NumVector4(1, 1, 1, 1)), button.Label);
                if (element is Text text) draw.AddText(min, ImGui.GetColorU32(new NumVector4(1, 1, 1, 1)), text.Value);
            }
        if (gameMessage != "" && playingGraphs?.RoundResult == null)
        {
            var a = new NumVector2(viewMin.X + 16, viewMax.Y - 48);
            draw.AddRectFilled(a, new(viewMax.X - 16, viewMax.Y - 10), Ink(Surface), 5);
            draw.AddText(a + new NumVector2(12, 10), Ink(Green), gameMessage);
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
        var copy = scene.Clone();
        if (!PreparePlay(copy)) return;
        returnToGraph = graphPanel;
        CancelGesture();
        graphPanel = false;
        gameView = true;
        editScene = scene;
        scene = copy;
        simulationClock = new SimulationClock(PlayStep);
        simulationClock.BeforeStep += playingGraphs!.Step;
        isPlaying = true;
        status = "Игра запущена";
        console = "Игровая копия запущена";
    }

    private void RestartPlay()
    {
        StopPlay();
        StartPlay();
    }

    private void StepPlay()
    {
        if (!isPlaying || simulationClock is null || playingGraphs?.RoundResult != null) return;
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
        graphPanel = returnToGraph;
        playingGraphs = null;
        gameMessage = "";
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
        if (graphPanel) { GraphUndo(undo); return; }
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
        animationOwner = null;
        tabs.Clear(); active = null; selectedGraphNode = null; nodeClipboard = null; ResetWiring();
        scene = replacement;
        history = new SceneHistory(scene);
        savedRevision = null;
        scenePath = path;
        clipboard.Clear(); ReadTree();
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
            SaveGraphs();
            SceneSerializer.Save(scene, scenePath);
            WriteTree();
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
            var folder = Path.GetDirectoryName(fullPath)!;
            bool relocating = projectPath == null && !tabs.Comparer.Equals(folder, Root);
            SaveGraphs(relocating ? folder : null);
            if (relocating) CopyLooseAssets(folder);
            SceneSerializer.Save(scene, fullPath);
            if (relocating) RelocateGraphs(folder);
            scenePath = fullPath; WriteTree(); ScanAssets(); savedRevision = history.Revision; console = $"Сохранено: {scenePath}"; status = "Сцена сохранена";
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
