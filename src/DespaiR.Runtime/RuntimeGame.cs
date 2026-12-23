using System.Numerics;
using DespaiR.Core;
using DespaiR.Graphics2D;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using NumVector2 = System.Numerics.Vector2;

namespace DespaiR.Runtime;

internal sealed class RuntimeGame : Game
{
    private readonly GraphicsDeviceManager graphics;
    private readonly IsometricGrid grid = new();
    private readonly RuntimeScene runtimeScene;
    private Scene Scene => runtimeScene.Scene;
    private SimulationClock Clock => runtimeScene.Clock;
    private SpriteBatch spriteBatch = null!;
    private Texture2D pixel = null!;
    private Camera camera = null!;
    private NumVector2 viewportSize;
    private EntityId hero;
    private MouseState previousMouse;
    private KeyboardState previousKeyboard;
    private (int X, int Y)? hovered;
    private readonly bool project;
    private readonly Dictionary<string, Texture2D> images = [];
    public RuntimeGame(string? scenePath = null)
    {
        project = scenePath != null;
        runtimeScene = new RuntimeScene(scenePath ?? Path.Combine(AppContext.BaseDirectory, "Scenes", "start.scene.json"), project ? TimeSpan.FromSeconds(1d / 60) : null);
        graphics = new GraphicsDeviceManager(this) { PreferredBackBufferWidth = 1280, PreferredBackBufferHeight = 720 };
        IsFixedTimeStep = false;
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "DespaiR Runtime — M1";
    }

    protected override void Initialize()
    {
        base.Initialize();
        viewportSize = new NumVector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        camera = new Camera(viewportSize, ViewCenter());
        if (project)
        {
            var center = new NumVector2((Scene.TileMap.Width - 1) / 2f, (Scene.TileMap.Height - 1) / 2f);
            var extent = Scene.Orthogonal ? new NumVector2((Scene.TileMap.Width + 2) * 32, (Scene.TileMap.Height + 2) * 32) : new NumVector2(32, 16) * (Scene.TileMap.Width + Scene.TileMap.Height + 2);
            camera.Zoom = Math.Min(viewportSize.X / extent.X, viewportSize.Y / extent.Y);
            camera.Position = viewportSize / 2 - Project(center) * camera.Zoom;
        }
        hero = runtimeScene.Hero;
        previousMouse = Mouse.GetState();
        previousKeyboard = Keyboard.GetState();
    }

    protected override void LoadContent()
    {
        spriteBatch = new SpriteBatch(GraphicsDevice);
        pixel = new Texture2D(GraphicsDevice, 1, 1);
        pixel.SetData(new[] { Color.White });
    }

    protected override void Update(GameTime gameTime)
    {
        var size = new NumVector2(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
        if (size != viewportSize)
        {
            camera.Pan((size - viewportSize) / 2f);
            camera.SetViewport(size);
            viewportSize = size;
        }

        var keyboard = Keyboard.GetState();
        if (Pressed(keyboard, Keys.Space))
        {
            if (Clock.IsPaused) runtimeScene.Resume(); else runtimeScene.Pause();
        }
        if (Pressed(keyboard, Keys.Enter) && Clock.IsPaused)
        {
            runtimeScene.Step();
            hero = runtimeScene.Hero;
        }
        if (Pressed(keyboard, Keys.E)) runtimeScene.TriggerButton();
        if (Pressed(keyboard, Keys.R))
        {
            runtimeScene.Reset();
            hero = runtimeScene.Hero;
        }
        if (Pressed(keyboard, Keys.Escape)) Exit();

        var mouse = Mouse.GetState();
        var mousePosition = new NumVector2(mouse.X, mouse.Y);
        hovered = grid.ScreenToGrid(mousePosition, camera);
        if (project && IsActive && !Clock.IsPaused)
        {
            var tap = mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released ||
                mouse.RightButton == ButtonState.Pressed && previousMouse.RightButton == ButtonState.Released;
            var p = camera.ScreenToWorld(mousePosition);
            runtimeScene.Graphs.SetInput(new(PlayInput.Direction(keyboard), tap ? (Scene.Orthogonal ? p / 32 : grid.Projection.Unproject(p)) : null, Pressed(keyboard, Keys.E), keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift)));
        }
        if (!project && IsActive && mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released && hovered is { } cell)
        {
            var target = new NumVector2(cell.X, cell.Y);
            runtimeScene.SetDestination(cell.X, cell.Y);
        }

        if (IsActive) runtimeScene.Update(gameTime.ElapsedGameTime);
        var graphs = runtimeScene.Graphs;
        if (project) Window.Title = "DespaiR   /   " + (graphs.RoundResult is { } result ? result + "    R  Заново" : (graphs.SecondsLeft is { } t ? $"{t:0.0} с    " : "") + (graphs.Nearby is { } focus ? "E   " + focus.Prompt + "    " : "") + runtimeScene.Message);
        else if (runtimeScene.Message != "") Window.Title = runtimeScene.Message;
        previousMouse = mouse;
        previousKeyboard = keyboard;
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(25, 29, 36));
        spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        if (project)
        {
            DrawProject();
            spriteBatch.End();
            base.Draw(gameTime);
            return;
        }
        for (var y = 0; y < grid.Rows; y++)
            for (var x = 0; x < grid.Columns; x++)
                DrawTile(x, y, hovered == (x, y) ? new Color(95, 220, 220) : new Color(104, 119, 137));

        if (runtimeScene.Destination is { } target) DrawTile(target.X, target.Y, new Color(255, 195, 72));
        if (Scene.Active(hero) && !Scene.IsGroup(hero))
        {
            var heroPosition = Scene.GetPositionValue(hero);
            var heroScreen = camera.CellToScreen(grid.Projection, heroPosition);
            spriteBatch.Draw(pixel, new Microsoft.Xna.Framework.Vector2(heroScreen.X - 12, heroScreen.Y - 22), null, new Color(235, 85, 85), 0, Microsoft.Xna.Framework.Vector2.Zero, new Microsoft.Xna.Framework.Vector2(24, 30), SpriteEffects.None, 0);
        }
        spriteBatch.End();
        base.Draw(gameTime);
    }

    private NumVector2 Project(NumVector2 p) => Scene.Orthogonal ? p * 32 : grid.Projection.Project(p);
    private void DrawProject()
    {
        foreach (var (x, y, tile) in Scene.TileMap.Enumerate())
        {
            if (!Scene.Orthogonal) { DrawTile(x, y, new Color(104, 119, 137)); continue; }
            var p = camera.WorldToScreen(Project(new(x - .5f, y - .5f)));
            var size = (int)Math.Ceiling(32 * camera.Zoom);
            spriteBatch.Draw(pixel, new Rectangle((int)p.X, (int)p.Y, size, size), (x + y) % 2 == 0 ? new Color(69, 114, 90) : new Color(80, 125, 96));
        }
        foreach (var id in Scene.EntityIds.OrderBy(i => Scene.Appearance(i).Layer).ThenBy(i => Project(Scene.GetPositionValue(i)).Y))
        {
            var style = Scene.Appearance(id);
            if (style.Hidden || !Scene.Active(id) || Scene.IsGroup(id)) continue;
            var (path, flip) = runtimeScene.Graphs.Animator.Frame(id, style);
            var texture = pixel;
            if (path != null && File.Exists(Path.Combine(runtimeScene.Root, path)))
            {
                if (!images.TryGetValue(path, out texture))
                {
                    using var stream = File.OpenRead(Path.Combine(runtimeScene.Root, path));
                    texture = images[path] = Texture2D.FromStream(GraphicsDevice, stream);
                }
            }
            var p = camera.WorldToScreen(Project(Scene.GetPositionValue(id)));
            spriteBatch.Draw(texture, new Microsoft.Xna.Framework.Vector2(p.X, p.Y), null, Color.White, MathHelper.ToRadians(style.Rotation),
                new Microsoft.Xna.Framework.Vector2(texture.Width / 2f, texture.Height / 2f), style.Scale * camera.Zoom * (texture == pixel ? 24 : 1),
                flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None, 0);
        }
    }

    private bool Pressed(KeyboardState current, Keys key) => current.IsKeyDown(key) && previousKeyboard.IsKeyUp(key);
    private NumVector2 ViewCenter() => viewportSize / 2f - grid.Projection.Project(new NumVector2((grid.Columns - 1) / 2f, (grid.Rows - 1) / 2f));

    private void DrawTile(int x, int y, Color color)
    {
        var corners = grid.TileCorners(x, y, camera);
        for (var i = 0; i < 4; i++) DrawLine(corners[i], corners[(i + 1) % 4], color);
    }

    private void DrawLine(NumVector2 a, NumVector2 b, Color color)
    {
        var delta = b - a;
        spriteBatch.Draw(pixel, new Microsoft.Xna.Framework.Vector2(a.X, a.Y), null, color, MathF.Atan2(delta.Y, delta.X), Microsoft.Xna.Framework.Vector2.Zero, new Microsoft.Xna.Framework.Vector2(delta.Length(), 1.5f), SpriteEffects.None, 0);
    }

    protected override void UnloadContent()
    {
        foreach (var texture in images.Values) texture.Dispose();
        spriteBatch?.Dispose();
        pixel?.Dispose();
        base.UnloadContent();
    }
}
