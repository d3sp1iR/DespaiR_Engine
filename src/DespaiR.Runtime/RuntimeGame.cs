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
    public RuntimeGame()
    {
        runtimeScene = new RuntimeScene(Path.Combine(AppContext.BaseDirectory, "Scenes", "start.scene.json"));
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
        if (IsActive && mouse.LeftButton == ButtonState.Pressed && previousMouse.LeftButton == ButtonState.Released && hovered is { } cell)
        {
            var target = new NumVector2(cell.X, cell.Y);
            runtimeScene.SetDestination(cell.X, cell.Y);
        }

        runtimeScene.Update(gameTime.ElapsedGameTime);
        if (runtimeScene.Message != "") Window.Title = runtimeScene.Message;
        previousMouse = mouse;
        previousKeyboard = keyboard;
        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(new Color(25, 29, 36));
        spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        for (var y = 0; y < grid.Rows; y++)
            for (var x = 0; x < grid.Columns; x++)
                DrawTile(x, y, hovered == (x, y) ? new Color(95, 220, 220) : new Color(104, 119, 137));

        if (runtimeScene.Destination is { } target) DrawTile(target.X, target.Y, new Color(255, 195, 72));
        var heroPosition = Scene.GetPositionValue(hero);
        var heroScreen = camera.CellToScreen(grid.Projection, heroPosition);
        spriteBatch.Draw(pixel, new Microsoft.Xna.Framework.Vector2(heroScreen.X - 12, heroScreen.Y - 22), null, new Color(235, 85, 85), 0, Microsoft.Xna.Framework.Vector2.Zero, new Microsoft.Xna.Framework.Vector2(24, 30), SpriteEffects.None, 0);
        spriteBatch.End();
        base.Draw(gameTime);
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
        spriteBatch?.Dispose();
        pixel?.Dispose();
        base.UnloadContent();
    }
}
