using DespaiR.Core;
using DespaiR.Graphics2D;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using NumVector2 = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed class EditorGame : Game
{
    private readonly GraphicsDeviceManager graphics;
    private readonly IsometricGrid grid = new();
    private readonly string? projectPath;
    private readonly string? launchError;
    private Scene? loadedScene;
    private string sceneStatus = "Демо-сетка M0 (сцена не загружена)";

    public EditorGame(string? projectPath, string? launchError)
    {
        this.projectPath = projectPath;
        this.launchError = launchError;
        graphics = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1280, PreferredBackBufferHeight = 720 };
        IsFixedTimeStep = false;
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "DespaiR Editor — M0";
    }
    private SpriteBatch spriteBatch = null!;
    private Texture2D pixel = null!;
    private ImGuiRenderer ui = null!;
    private Camera camera = null!;
    private NumVector2 viewportSize;
    private (int X, int Y)? selected;
    private (int X, int Y)? hovered;
    private MouseState previousMouse;
    private bool dragging;

    protected override void Initialize()
    {
        base.Initialize();
        viewportSize = new NumVector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        camera = new Camera(viewportSize, ViewCenter());
        previousMouse = Mouse.GetState();
        LoadProjectScene();
    }

    protected override void LoadContent()
    {
        spriteBatch = new SpriteBatch(GraphicsDevice);
        pixel = new Texture2D(GraphicsDevice, 1, 1);
        pixel.SetData(new[] { Color.White });
        ui = new ImGuiRenderer(this);
    }

    protected override void Update(GameTime gameTime)
    {
        var size = new NumVector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        if (size.X > 0 && size.Y > 0 && size != viewportSize)
        {
            camera.Pan((size - viewportSize) / 2f);
            camera.SetViewport(size);
            viewportSize = size;
        }
        ui.BeginFrame(gameTime);
        ImGui.SetNextWindowPos(new NumVector2(12, 12), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new NumVector2(320, 190), ImGuiCond.FirstUseEver);
        ImGui.Begin("Редактор сетки");
        ImGui.Text("Изометрическая сетка: 16 × 16");
        ImGui.TextWrapped(sceneStatus);
        if (projectPath is not null) ImGui.TextWrapped($"Проект: {projectPath}");
        ImGui.Separator();
        ImGui.Text(selected is { } s ? $"Выбрана клетка: {s.X}, {s.Y}" : "Клетка не выбрана");
        ImGui.Text(hovered is { } h ? $"Под курсором: {h.X}, {h.Y}" : "Под курсором: —");
        ImGui.Text($"Масштаб: {camera.Zoom:P0}");
        ImGui.Separator();
        ImGui.Text("ЛКМ — выбрать клетку");
        ImGui.Text("Средняя кнопка — панорама");
        ImGui.Text("Колесо — масштаб");
        if (ImGui.Button("Сбросить вид")) { camera.Position = ViewCenter(); camera.SetZoom(1f); }
        ImGui.End();

        var mouse = Mouse.GetState();
        var mousePosition = new NumVector2(mouse.X, mouse.Y);
        bool overUi = ImGui.GetIO().WantCaptureMouse || ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        if (!IsActive) { dragging = false; hovered = null; }
        else
        {
            if (mouse.MiddleButton == ButtonState.Released) dragging = false;
            if (!overUi && mouse.MiddleButton == ButtonState.Pressed && previousMouse.MiddleButton == ButtonState.Released) dragging = true;
            if (dragging) camera.Pan(new NumVector2(mouse.X - previousMouse.X, mouse.Y - previousMouse.Y));
            int wheelDelta = mouse.ScrollWheelValue - previousMouse.ScrollWheelValue;
            if (!overUi && wheelDelta != 0)
            {
                camera.ZoomAt(Math.Clamp(camera.Zoom * MathF.Pow(1.15f, wheelDelta / 120f), 0.25f, 4f), mousePosition);
            }
            hovered = overUi ? null : grid.ScreenToGrid(mousePosition, camera);
            if (!overUi && mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released)
                selected = hovered;
        }
        previousMouse = mouse;
        base.Update(gameTime);
    }

    private void LoadProjectScene()
    {
        if (launchError is not null)
        {
            sceneStatus = $"Ошибка запуска: {launchError}";
            return;
        }
        if (projectPath is null) return;

        var (scenePath, error) = EditorLaunch.ResolveScene(projectPath);
        if (error is not null)
        {
            sceneStatus = $"Ошибка проекта: {error}";
            return;
        }
        try
        {
            loadedScene = SceneSerializer.Load(scenePath);
            sceneStatus = $"Сцена загружена: {scenePath} (объектов: {loadedScene.EntityCount}). Редактирование пока не реализовано — показана демо-сетка M0.";
        }
        catch (SceneSerializationException ex)
        {
            sceneStatus = $"Ошибка загрузки сцены: {ex.Message}. Показана демо-сетка M0.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            sceneStatus = $"Ошибка доступа к сцене: {ex.Message}. Показана демо-сетка M0.";
        }
    }

    private NumVector2 ViewCenter() => viewportSize / 2f - grid.Projection.Project(new NumVector2((grid.Columns - 1) / 2f, (grid.Rows - 1) / 2f));

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(28, 31, 38));
        spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        for (int y = 0; y < grid.Rows; y++)
        for (int x = 0; x < grid.Columns; x++)
        {
            DrawTile(x, y, new Color(104, 119, 137));
        }
        if (hovered is { } h && hovered != selected) DrawTile(h.X, h.Y, new Color(95, 220, 220));
        if (selected is { } s) DrawTile(s.X, s.Y, new Color(255, 195, 72));
        spriteBatch.End();
        ui.EndFrame();
        base.Draw(gameTime);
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

    protected override void UnloadContent()
    {
        ui?.Dispose();
        spriteBatch?.Dispose();
        pixel?.Dispose();
        base.UnloadContent();
    }
}
