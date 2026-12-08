using DespaiR.Core;
using DespaiR.Graphics2D;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using NumVector2 = System.Numerics.Vector2;
using NumVector4 = System.Numerics.Vector4;

namespace DespaiR.Editor;

internal enum EditorTool { Selection, Tiles }

internal sealed class EditorGame : Game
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
    private bool dirty;
    private bool saveAsPopup;
    private bool closeRequested;
    private bool closeAfterSave;
    private bool exitApproved;
    private string saveAsName = "scene.scene.json";
    private EntityId? selected;
    private EntityId? draggingEntity;
    private MouseState previousMouse;
    private KeyboardState previousKeyboard;
    private (int X, int Y)? hovered;
    private TileType selectedTile = TileType.Grass;
    private EditorTool tool = EditorTool.Selection;
    private readonly List<(int X, int Y, TileType Type)> stroke = [];
    private bool painting;
    private SpriteBatch spriteBatch = null!;
    private Texture2D pixel = null!;
    private ImGuiRenderer ui = null!;
    private Camera camera = null!;
    private NumVector2 viewportSize;
    private GraphDocument graph = new();
    private GraphValidationResult graphValidation = new([]);
    private GraphRunResult? graphRun;
    private readonly GraphNodeRegistry graphRegistry = GraphNodeRegistry.CreateDefault();
    private string? graphPath;
    private bool graphPanel = true;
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
        Window.Title = "DespaiR Editor — M3/M4";
        Exiting += OnGameExiting;
    }

    protected override void Initialize()
    {
        base.Initialize();
        viewportSize = new NumVector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        camera = new Camera(viewportSize, ViewCenter());
        previousMouse = Mouse.GetState();
        history = new SceneHistory(scene);
        var panel = new Panel("DemoPanel") { Position = new(18, 78), Size = new(250, 132) };
        var title = new Text("GameUI preview", "DemoTitle") { Position = new(14, 12), Size = new(220, 24) };
        var button = new Button("Click me", "DemoButton") { Position = new(14, 58), Size = new(140, 42), Action = "demo.click" };
        panel.Add(title); panel.Add(button); gameUi.Canvas.Add(panel);
        gameUi.RegisterAction("demo.click", () => { uiClicks++; status = $"UI clicked ({uiClicks})"; console = "GameUI button action invoked."; });
        graphRegistry.RegisterAction("demo.click", _ => { uiClicks++; status = $"Graph action ({uiClicks})"; return uiClicks; });
        LoadProjectScene();
    }

    protected override void LoadContent()
    {
        spriteBatch = new SpriteBatch(GraphicsDevice);
        pixel = new Texture2D(GraphicsDevice, 1, 1);
        pixel.SetData(new[] { Color.White });
        ui = new ImGuiRenderer(this);
        gameUi.Canvas.Layout(viewportSize);
    }

    protected override void Update(GameTime gameTime)
    {
        var size = new NumVector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        if (size.X > 0 && size.Y > 0 && size != viewportSize)
        {
            camera.Pan((size - viewportSize) / 2f);
            camera.SetViewport(size);
            viewportSize = size;
            gameUi.Canvas.Layout(size);
        }

        ui.BeginFrame(gameTime);
        DrawToolbar();
        DrawHierarchy();
        DrawInspector();
        DrawConsole();
        DrawGraphPanel();
        if (isPlaying) DrawGameUIPreview();
        if (saveAsPopup) DrawSaveAsPopup();
        if (closeRequested) DrawClosePopup();

        var mouse = Mouse.GetState();
        var mousePosition = new NumVector2(mouse.X, mouse.Y);
        bool gameUiHit = isPlaying && gameUi.Canvas.HitTest(mousePosition) is not null;
        bool uiClicked = isPlaying && mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released;
        gameUi.HandlePointer(mousePosition, mouse.LeftButton == ButtonState.Pressed, uiClicked);
        bool overUi = gameUiHit || ImGui.GetIO().WantCaptureMouse || ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        bool overKeyboard = ImGui.GetIO().WantCaptureKeyboard;
        if (!IsActive) { draggingEntity = null; hovered = null; }
        else if (!isPlaying)
        {
            if (mouse.MiddleButton == ButtonState.Pressed && previousMouse.MiddleButton == ButtonState.Released && !overUi)
                draggingEntity = null;
            if (mouse.MiddleButton == ButtonState.Pressed && previousMouse.MiddleButton == ButtonState.Pressed && !overUi)
                camera.Pan(new NumVector2(mouse.X - previousMouse.X, mouse.Y - previousMouse.Y));
            int wheelDelta = mouse.ScrollWheelValue - previousMouse.ScrollWheelValue;
            if (!overUi && wheelDelta != 0)
                camera.ZoomAt(Math.Clamp(camera.Zoom * MathF.Pow(1.15f, wheelDelta / 120f), 0.25f, 4f), mousePosition);
            hovered = overUi ? null : grid.ScreenToGrid(mousePosition, camera);
            if (hovered is { } cell && !scene.TileMap.Contains(cell.X, cell.Y)) hovered = null;

            if (tool == EditorTool.Tiles && !overUi && mouse.LeftButton == ButtonState.Pressed && hovered is { } paintCell && HitEntity(mousePosition) is null)
            {
                if (previousMouse.LeftButton == ButtonState.Released) stroke.Clear();
                stroke.Add((paintCell.X, paintCell.Y, selectedTile));
                painting = true;
            }
            if (mouse.LeftButton == ButtonState.Released && previousMouse.LeftButton == ButtonState.Pressed && painting)
            {
                history.PaintStroke(stroke); stroke.Clear(); painting = false; dirty = true;
            }
            if (tool == EditorTool.Selection && !overUi && mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released)
            {
                var hit = HitEntity(mousePosition);
                if (hit is { } entity) { selected = entity; draggingEntity = entity; }
                else if (hovered is { } createCell && scene.TileMap.Contains(createCell.X, createCell.Y))
                {
                    selected = history.CreateEntity(new NumVector2(createCell.X, createCell.Y));
                    dirty = true;
                    console = $"Создана сущность {selected}.";
                }
                else selected = null;
            }
            if (tool == EditorTool.Selection && draggingEntity is { } dragged && mouse.LeftButton == ButtonState.Released && previousMouse.LeftButton == ButtonState.Pressed)
            {
                if (hovered is { } moveCell && scene.Exists(dragged))
                {
                    history.MoveEntity(dragged, new System.Numerics.Vector2(moveCell.X, moveCell.Y));
                    dirty = true;
                    console = $"Перемещена сущность {dragged}.";
                }
                draggingEntity = null;
            }
        }

        var keyboard = Keyboard.GetState();
        bool ctrl = keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl);
        if (!overKeyboard)
        {
            if (Pressed(keyboard, previousKeyboard, Keys.Z) && ctrl) Undo();
            if (Pressed(keyboard, previousKeyboard, Keys.Y) && ctrl) Redo();
            if (Pressed(keyboard, previousKeyboard, Keys.S) && ctrl && !isPlaying) Save();
            if (Pressed(keyboard, previousKeyboard, Keys.Delete) && !isPlaying) DeleteSelected();
        }
        previousKeyboard = keyboard;
        previousMouse = mouse;

        if (isPlaying && simulationClock is { IsPaused: false } clock)
            clock.Advance(gameTime.ElapsedGameTime, scene);
        base.Update(gameTime);
    }

    private static bool Pressed(KeyboardState current, KeyboardState previous, Keys key) => current.IsKeyDown(key) && !previous.IsKeyDown(key);

    private void DrawToolbar()
    {
        ImGui.SetNextWindowPos(new NumVector2(0, 0), ImGuiCond.Always);
        ImGui.SetNextWindowSize(new NumVector2(viewportSize.X, 42), ImGuiCond.Always);
        ImGui.Begin("##Toolbar", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoResize);
        if (ImGui.Button("New") && !isPlaying) NewScene(); ImGui.SameLine();
        if (ImGui.Button("Save") && !isPlaying) Save(); ImGui.SameLine();
        if (ImGui.Button("Save As") && !isPlaying) saveAsPopup = true; ImGui.SameLine();
        if (ImGui.Button("Undo") && !isPlaying) Undo(); ImGui.SameLine();
        if (ImGui.Button("Redo") && !isPlaying) Redo(); ImGui.SameLine();
        if (ImGui.Button("Repeat") && !isPlaying) Repeat(); ImGui.SameLine();
        ImGui.Separator(); ImGui.SameLine();
        if (!isPlaying)
        {
            if (ImGui.Button("Play")) StartPlay();
        }
        else
        {
            if (ImGui.Button(simulationClock?.IsPaused == true ? "Resume" : "Pause"))
            {
                if (simulationClock!.IsPaused) simulationClock.Resume(); else simulationClock.Pause();
                status = simulationClock.IsPaused ? "Пауза" : "Игра запущена";
            }
            ImGui.SameLine();
            if (ImGui.Button("Step")) StepPlay();
            ImGui.SameLine();
            if (ImGui.Button("Stop")) StopPlay();
        }
        ImGui.SameLine();
        ImGui.Text(isPlaying ? $"▶ {status} | шаг {simulationClock?.StepCount ?? 0}" : (dirty ? "● Изменено" : "Сохранено")); ImGui.SameLine();
        ImGui.Text($"{(scenePath is null ? "Без имени" : Path.GetFileName(scenePath))}  |  {scene.EntityCount} entities | map {scene.TileMap.Width}x{scene.TileMap.Height}");
        ImGui.End();
    }

    private void DrawHierarchy()
    {
        ImGui.SetNextWindowPos(new NumVector2(12, 54), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new NumVector2(270, 420), ImGuiCond.FirstUseEver);
        ImGui.Begin("Hierarchy");
        ImGui.Text("Scene"); ImGui.Separator();
        ImGui.Text("Tool");
        if (ImGui.RadioButton("Selection", tool == EditorTool.Selection)) tool = EditorTool.Selection;
        ImGui.SameLine();
        if (ImGui.RadioButton("Tiles", tool == EditorTool.Tiles)) tool = EditorTool.Tiles;
        if (tool == EditorTool.Tiles)
        {
            ImGui.Text("Palette");
            foreach (var tile in Enum.GetValues<TileType>()) { if (ImGui.RadioButton(tile.ToString(), selectedTile == tile)) selectedTile = tile; }
        }
        ImGui.TextDisabled(tool == EditorTool.Tiles ? "ЛКМ: paint; Empty: erase" : "ЛКМ: select/drag; пустота снимает выбор");
        ImGui.Separator();
        foreach (var id in scene.EntityIds.OrderBy(x => x))
        {
            bool isSelected = selected == id;
            if (ImGui.Selectable($"{scene.GetName(id)}##entity-{id}", isSelected)) selected = id;
        }
        ImGui.Separator();
        if (ImGui.Button("+ Entity") && !isPlaying)
        {
            selected = history.CreateEntity(); dirty = true;
        }
        ImGui.SameLine();
        if (ImGui.Button("Delete") && !isPlaying) DeleteSelected();
        ImGui.End();
    }

    private void DrawInspector()
    {
        ImGui.SetNextWindowPos(new NumVector2(MathF.Max(0, viewportSize.X - 300), 54), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new NumVector2(MathF.Min(288, MathF.Max(160, viewportSize.X - 24)), 300), ImGuiCond.FirstUseEver);
        ImGui.Begin("Inspector");
        if (selected is not { } id || !scene.TryGetPosition(id, out var position))
            ImGui.TextDisabled("Выберите сущность");
        else
        {
            ImGui.Text($"{scene.GetName(id)} ({id})"); ImGui.Separator();
            var name = scene.GetName(id);
            if (!isPlaying && ImGui.InputText("Name", ref name, 128) && !string.IsNullOrWhiteSpace(name))
            {
                history.RenameEntity(id, name); dirty = true;
            }
            if (!isPlaying && ImGui.Button("Duplicate") )
            {
                selected = history.DuplicateEntity(id); dirty = true; console = $"Скопирована сущность {id}.";
            }
            var x = position.Value.X;
            var y = position.Value.Y;
            bool changed = false;
            if (!isPlaying) changed |= ImGui.InputFloat("X", ref x, 0.1f, 1f, "%.3f");
            if (!isPlaying) changed |= ImGui.InputFloat("Y", ref y, 0.1f, 1f, "%.3f");
            if (changed && float.IsFinite(x) && float.IsFinite(y))
            {
                history.MoveEntity(id, new NumVector2(x, y)); dirty = true;
            }
            ImGui.TextWrapped(isPlaying ? "Редактирование отключено во время Play." : "ЛКМ по сущности — выбрать и перетащить. ЛКМ по пустой клетке — создать.");
            if (ImGui.Button("Delete entity") && !isPlaying) DeleteSelected();
        }
        ImGui.End();
    }

    private void DrawGraphPanel()
    {
        if (!graphPanel) return;
        ImGui.SetNextWindowPos(new NumVector2(300, 54), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new NumVector2(430, 300), ImGuiCond.FirstUseEver);
        ImGui.Begin("Graph");
        ImGui.Text($"Graph {graph.Id[..Math.Min(8, graph.Id.Length)]} | {graph.Nodes.Count} nodes");
        if (ImGui.Button("Load .drgraph") && !isPlaying && projectPath is not null)
        {
            var candidate = Directory.Exists(projectPath) ? Directory.GetFiles(projectPath, "*.drgraph", SearchOption.AllDirectories).OrderBy(x => x).FirstOrDefault() : null;
            if (candidate is not null) try { graph = GraphSerializer.Load(candidate); graphPath = candidate; graphValidation = graph.Validate(); console = graphValidation.IsValid ? $"Graph loaded: {Path.GetFileName(candidate)}" : string.Join("\\n", graphValidation.Diagnostics); } catch (Exception ex) { console = ex.Message; }
        }
        ImGui.SameLine();
        if (ImGui.Button("Validate")) { graphValidation = graph.Validate(); console = graphValidation.IsValid ? "Graph is valid." : string.Join("\\n", graphValidation.Diagnostics); }
        ImGui.SameLine();
        if (ImGui.Button("Run")) { graphRun = new GraphInterpreter(graphRegistry).Run(graph); console = graphRun.Success ? $"Graph ran ({graphRun.Operations} operations)." : string.Join("\\n", graphRun.Diagnostics); }
        ImGui.SameLine();
        if (ImGui.Button("Save") && !isPlaying)
        {
            graphPath ??= projectPath is null ? Path.Combine(Environment.CurrentDirectory, "editor.drgraph") : Path.Combine(Directory.Exists(projectPath) ? projectPath : Path.GetDirectoryName(projectPath)!, "editor.drgraph");
            try { GraphSerializer.Save(graph, graphPath); console = $"Graph saved: {Path.GetFileName(graphPath)}"; } catch (Exception ex) { console = $"Graph save failed: {ex.Message}"; }
        }
        ImGui.SameLine();
        if (ImGui.Button("+ Start") && !isPlaying) AddGraphNode("event.start"); ImGui.SameLine();
        if (ImGui.Button("+ Constant") && !isPlaying) AddGraphNode("constant.float"); ImGui.SameLine();
        if (ImGui.Button("+ Add") && !isPlaying) AddGraphNode("math.add"); ImGui.SameLine();
        if (ImGui.Button("+ Action") && !isPlaying) AddGraphNode("invoke.action");
        if (ImGui.Button("Auto-wire") && !isPlaying) AutoWireGraph();
        if (graphPath is not null) { ImGui.TextDisabled(graphPath); }
        foreach (var node in graph.Nodes.OrderBy(n => n.Id))
        {
            bool selectedNode = selectedGraphNode == node;
            if (ImGui.Selectable($"{node.Type} [{node.Id[..Math.Min(8, node.Id.Length)]}] ({node.X:0},{node.Y:0})", selectedNode)) selectedGraphNode = node;
        }
        if (!graphValidation.IsValid) foreach (var error in graphValidation.Diagnostics) ImGui.TextColored(new NumVector4(1, .35f, .25f, 1), error.ToString());
        ImGui.End();
    }

    private void AddGraphNode(string type)
    {
        var node = graph.AddNode(type);
        node.X = graph.Nodes.Count * 24;
        node.Y = graph.Nodes.Count * 18;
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
        var draw = ImGui.GetForegroundDrawList();
        foreach (var element in EnumerateUi(gameUi.Canvas))
        {
            var r = element.LayoutRect;
            var min = new NumVector2(r.X, r.Y); var max = new NumVector2(r.X + r.Z, r.Y + r.W);
            var color = element switch { Button b when b.IsHovered => ImGui.GetColorU32(new NumVector4(.25f, .7f, .95f, .95f)), Panel => ImGui.GetColorU32(new NumVector4(.08f, .1f, .16f, .92f)), _ => ImGui.GetColorU32(new NumVector4(.18f, .22f, .3f, .95f)) };
            draw.AddRectFilled(min, max, color, 4);
            if (element is Button button) draw.AddText(new NumVector2(r.X + 10, r.Y + 12), ImGui.GetColorU32(new NumVector4(1, 1, 1, 1)), button.Label);
            if (element is Text text) draw.AddText(new NumVector2(r.X, r.Y), ImGui.GetColorU32(new NumVector4(1, 1, 1, 1)), text.Value);
        }
    }

    private static IEnumerable<UiElement> EnumerateUi(UiElement root)
    {
        foreach (var child in root.Children) { yield return child; foreach (var nested in EnumerateUi(child)) yield return nested; }
    }

    private void DrawConsole()
    {
        ImGui.SetNextWindowPos(new NumVector2(12, MathF.Max(54, viewportSize.Y - 130)), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new NumVector2(MathF.Max(160, viewportSize.X - 324), 118), ImGuiCond.FirstUseEver);
        ImGui.Begin("Console");
        ImGui.TextWrapped(console);
        if (launchError is not null) ImGui.TextColored(new NumVector4(1, .4f, .3f, 1), launchError);
        ImGui.End();
    }

    private void DrawSaveAsPopup()
    {
        // OpenPopup must be called only for the frame in which the request is raised.
        // Passing the request flag itself as p_open would immediately close the modal.
        ImGui.OpenPopup("Save scene as"); saveAsPopup = false;
        bool open = true;
        if (ImGui.BeginPopupModal("Save scene as", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.Text("Путь относительно каталога проекта или полный путь:");
            ImGui.InputText("##path", ref saveAsName, 512);
            if (ImGui.Button("Save") && SaveAs(saveAsName))
            {
                ImGui.CloseCurrentPopup();
                if (closeAfterSave) { closeAfterSave = false; ExitEditor(); }
            }
            ImGui.SameLine();
            if (ImGui.Button("Cancel"))
            {
                closeAfterSave = false;
                ImGui.CloseCurrentPopup();
            }
            ImGui.EndPopup();
        }
    }

    private void DrawClosePopup()
    {
        ImGui.OpenPopup("Unsaved changes"); closeRequested = false;
        bool open = true;
        if (ImGui.BeginPopupModal("Unsaved changes", ref open, ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.Text("Есть несохранённые изменения. Закрыть редактор?");
            if (ImGui.Button("Save and close"))
            {
                closeAfterSave = true;
                if (Save()) { closeAfterSave = false; ExitEditor(); ImGui.CloseCurrentPopup(); }
            }
            ImGui.SameLine(); if (ImGui.Button("Close without saving")) { ExitEditor(); ImGui.CloseCurrentPopup(); }
            ImGui.SameLine(); if (ImGui.Button("Cancel")) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }

    private void StartPlay()
    {
        if (isPlaying) return;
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
        history = new SceneHistory(scene);
        if (selected is { } id && !scene.Exists(id)) selected = null;
        status = "Редактирование";
        console = "Stop: изменения игровой копии отброшены.";
    }

    private void Undo() { if (!isPlaying && history.Undo()) { dirty = true; console = "Undo."; } }
    private void Redo() { if (!isPlaying && history.Redo()) { dirty = true; console = "Redo."; } }
    private void Repeat() { if (!isPlaying && history.Repeat()) { dirty = true; console = "Repeat."; } }

    private void DeleteSelected()
    {
        if (!isPlaying && selected is { } id && history.DeleteEntity(id))
        {
            selected = null; dirty = true; console = $"Удалена сущность {id}.";
        }
    }

    private void NewScene()
    {
        if (dirty) { console = "Сначала сохраните сцену или используйте Save As."; return; }
        scene = new Scene(); history = new SceneHistory(scene); scenePath = null; selected = null; status = "Новая сцена";
    }

    private bool Save()
    {
        if (isPlaying) { console = "Остановите Play перед сохранением."; return false; }
        if (scenePath is null) { saveAsPopup = true; return false; }
        try
        {
            SceneSerializer.Save(scene, scenePath);
            dirty = false; console = $"Сохранено: {scenePath}"; status = "Сцена сохранена";
            return true;
        }
        catch (Exception ex) { console = $"Ошибка сохранения: {ex.Message}"; return false; }
    }

    private void ExitEditor()
    {
        exitApproved = true;
        dirty = false;
        base.Exit();
    }

    private bool SaveAs(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            if (projectPath is not null && !Path.IsPathRooted(path)) path = Path.Combine(Path.GetDirectoryName(projectPath)!, path);
            var fullPath = Path.GetFullPath(path);
            SceneSerializer.Save(scene, fullPath);
            scenePath = fullPath; dirty = false; console = $"Сохранено: {scenePath}"; status = "Сцена сохранена";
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
            history = new SceneHistory(scene); scenePath = resolved.ScenePath; status = $"Загружено: {scene.EntityCount} entities"; dirty = false;
            HubLaunch.Report(null);
        }
        catch (Exception ex) { console = $"Ошибка загрузки сцены: {ex.Message}"; HubLaunch.Report(console); history = new SceneHistory(scene); }
    }

    private EntityId? HitEntity(NumVector2 screen)
    {
        EntityId? result = null; float best = 18f * 18f;
        foreach (var id in scene.EntityIds)
        {
            var p = scene.GetPositionValue(id);
            var delta = camera.CellToScreen(grid.Projection, p) - screen;
            var distance = delta.LengthSquared();
            if (distance < best) { best = distance; result = id; }
        }
        return result;
    }

    private NumVector2 ViewCenter() => viewportSize / 2f - grid.Projection.Project(new NumVector2((grid.Columns - 1) / 2f, (grid.Rows - 1) / 2f));

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(28, 31, 38));
        spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        for (int y = 0; y < scene.TileMap.Height; y++) for (int x = 0; x < scene.TileMap.Width; x++)
        {
            var tile = scene.TileMap[x, y].Type;
            DrawTile(x, y, tile switch { TileType.Grass => new Color(70, 145, 75), TileType.Tree => new Color(40, 100, 55), TileType.Hero => new Color(210, 170, 55), _ => new Color(104, 119, 137) });
        }
        if (hovered is { } h && hovered != null) DrawTile(h.X, h.Y, new Color(95, 220, 220));
        if (selected is { } s && scene.TryGetPosition(s, out var pos)) DrawEntity(pos.Value, new Color(255, 195, 72));
        foreach (var id in scene.EntityIds)
            if (id != selected && scene.TryGetPosition(id, out var entityPos)) DrawEntity(entityPos.Value, new Color(220, 100, 130));
        spriteBatch.End();
        ui.EndFrame();
        ui.RenderDrawData();
        base.Draw(gameTime);
    }

    private void DrawEntity(System.Numerics.Vector2 position, Color color)
    {
        var center = camera.CellToScreen(grid.Projection, position);
        float r = 7f * camera.Zoom;
        DrawLine(center + new NumVector2(0, -r), center + new NumVector2(r, 0), color);
        DrawLine(center + new NumVector2(r, 0), center + new NumVector2(0, r), color);
        DrawLine(center + new NumVector2(0, r), center + new NumVector2(-r, 0), color);
        DrawLine(center + new NumVector2(-r, 0), center + new NumVector2(0, -r), color);
    }

    private void DrawTile(int x, int y, Color color)
    {
        var corners = grid.TileCorners(x, y, camera);
        for (int i = 0; i < 4; i++) DrawLine(corners[i], corners[(i + 1) % 4], color);
    }

    private void DrawLine(NumVector2 a, NumVector2 b, Color color)
    {
        var delta = b - a;
        spriteBatch.Draw(pixel, new Vector2(a.X, a.Y), null, color, MathF.Atan2(delta.Y, delta.X), Vector2.Zero, new Vector2(delta.Length(), 1.5f), SpriteEffects.None, 0);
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
        ui?.Dispose(); spriteBatch?.Dispose(); pixel?.Dispose(); base.UnloadContent();
    }
}
