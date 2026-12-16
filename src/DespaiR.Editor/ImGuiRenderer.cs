using System.Runtime.InteropServices;
using ImGuiNET;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using NumVector2 = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed class ImGuiRenderer : IDisposable
{
    private readonly Game game;
    private readonly GraphicsDevice device;
    private readonly BasicEffect effect;
    private readonly RasterizerState rasterizer = new() { CullMode = CullMode.None, ScissorTestEnable = true };
    private Texture2D fontTexture = null!;
    private readonly Dictionary<IntPtr, Texture2D> textures = [];
    private int nextTexture = 2;
    public ImFontPtr Heading { get; }
    public IntPtr Logo { get; }
    public IntPtr Register(Texture2D texture)
    {
        IntPtr key = nextTexture++;
        textures.Add(key, texture);
        return key;
    }

    public void Release(IntPtr key)
    {
        if (textures.Remove(key, out var texture)) texture.Dispose();
    }

    private int wheel;
    private bool frameBegun;
    private bool disposed;

    public ImGuiRenderer(Game game)
    {
        this.game = game;
        device = game.GraphicsDevice;
        ImGui.CreateContext();
        var io = ImGui.GetIO();
        io.ConfigFlags |= ImGuiConfigFlags.NavEnableKeyboard;
        io.BackendFlags |= ImGuiBackendFlags.RendererHasVtxOffset;
        var font = FindFont();
        if (font is not null)
        {
            io.Fonts.AddFontFromFileTTF(font, 15, null, io.Fonts.GetGlyphRangesCyrillic());
            Heading = io.Fonts.AddFontFromFileTTF(font, 22, null, io.Fonts.GetGlyphRangesCyrillic());
        }
        else
            Heading = io.Fonts.AddFontDefault();
        io.Fonts.GetTexDataAsRGBA32(out IntPtr pixels, out int width, out int height, out int bytesPerPixel);
        var data = new byte[width * height * bytesPerPixel];
        Marshal.Copy(pixels, data, 0, data.Length);
        fontTexture = new Texture2D(device, width, height, false, SurfaceFormat.Color);
        fontTexture.SetData(data);
        io.Fonts.SetTexID((IntPtr)1);
        io.Fonts.ClearTexData();
        effect = new BasicEffect(device) { VertexColorEnabled = true, TextureEnabled = true, World = Matrix.Identity, View = Matrix.Identity };
        using var artwork = typeof(ImGuiRenderer).Assembly.GetManifestResourceStream("DespaiR.Dragon")!;
        Logo = Register(Texture2D.FromStream(device, artwork));
        game.Window.TextInput += OnTextInput;
    }

    private static string? FindFont()
    {
        string[] paths = [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "segoeui.ttf"),
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf",
            "/usr/share/fonts/truetype/liberation2/LiberationSans-Regular.ttf",
            "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf",
            "/usr/share/fonts/TTF/DejaVuSans.ttf",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "arial.ttf"),
            "/Library/Fonts/Arial.ttf"
        ];
        return paths.FirstOrDefault(File.Exists);
    }

    private void OnTextInput(object? sender, TextInputEventArgs e)
    {
        if (!char.IsControl(e.Character)) ImGui.GetIO().AddInputCharacter(e.Character);
    }

    public void BeginFrame(GameTime time)
    {
        if (disposed) throw new ObjectDisposedException(nameof(ImGuiRenderer));
        if (frameBegun) return;
        var io = ImGui.GetIO();
        io.DisplaySize = new NumVector2(device.PresentationParameters.BackBufferWidth, device.PresentationParameters.BackBufferHeight);
        io.DisplayFramebufferScale = NumVector2.One;
        io.DeltaTime = Math.Max((float)time.ElapsedGameTime.TotalSeconds, 1f / 1000f);
        var mouse = Mouse.GetState();
        io.AddMousePosEvent(mouse.X, mouse.Y);
        io.AddMouseButtonEvent(0, mouse.LeftButton == ButtonState.Pressed);
        io.AddMouseButtonEvent(1, mouse.RightButton == ButtonState.Pressed);
        io.AddMouseButtonEvent(2, mouse.MiddleButton == ButtonState.Pressed);
        io.AddMouseWheelEvent(0, (mouse.ScrollWheelValue - wheel) / 120f);
        wheel = mouse.ScrollWheelValue;
        var keyboard = Keyboard.GetState();
        io.AddKeyEvent(ImGuiKey.ModCtrl, keyboard.IsKeyDown(Keys.LeftControl) || keyboard.IsKeyDown(Keys.RightControl));
        io.AddKeyEvent(ImGuiKey.ModShift, keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift));
        io.AddKeyEvent(ImGuiKey.ModAlt, keyboard.IsKeyDown(Keys.LeftAlt) || keyboard.IsKeyDown(Keys.RightAlt));
        foreach (var (key, imguiKey) in KeyMap)
            io.AddKeyEvent(imguiKey, keyboard.IsKeyDown(key));
        ImGui.NewFrame();
        frameBegun = true;
    }

    private static readonly (Keys, ImGuiKey)[] KeyMap = [
        (Keys.Tab, ImGuiKey.Tab), (Keys.Left, ImGuiKey.LeftArrow), (Keys.Right, ImGuiKey.RightArrow),
        (Keys.Up, ImGuiKey.UpArrow), (Keys.Down, ImGuiKey.DownArrow), (Keys.PageUp, ImGuiKey.PageUp),
        (Keys.PageDown, ImGuiKey.PageDown), (Keys.Home, ImGuiKey.Home), (Keys.End, ImGuiKey.End),
        (Keys.Insert, ImGuiKey.Insert), (Keys.Delete, ImGuiKey.Delete), (Keys.Back, ImGuiKey.Backspace),
        (Keys.Space, ImGuiKey.Space), (Keys.Enter, ImGuiKey.Enter), (Keys.Escape, ImGuiKey.Escape),
        (Keys.A, ImGuiKey.A), (Keys.C, ImGuiKey.C), (Keys.V, ImGuiKey.V), (Keys.X, ImGuiKey.X),
        (Keys.Y, ImGuiKey.Y), (Keys.Z, ImGuiKey.Z)
    ];

    public void EndFrame()
    {
        if (!frameBegun) return;
        frameBegun = false;
        ImGui.Render();
    }

    public void RenderDrawData()
    {
        var drawData = ImGui.GetDrawData();
        if (drawData.DisplaySize.X <= 0 || drawData.DisplaySize.Y <= 0) return;
        effect.Projection = Matrix.CreateOrthographicOffCenter(drawData.DisplayPos.X, drawData.DisplayPos.X + drawData.DisplaySize.X,
            drawData.DisplayPos.Y + drawData.DisplaySize.Y, drawData.DisplayPos.Y, -1, 1);
        effect.Texture = fontTexture;
        device.BlendState = BlendState.NonPremultiplied;
        device.DepthStencilState = DepthStencilState.None;
        device.RasterizerState = rasterizer;
        device.SamplerStates[0] = SamplerState.LinearClamp;
        for (int n = 0; n < drawData.CmdListsCount; n++)
        {
            var list = drawData.CmdLists[n];
            var vertices = new VertexPositionColorTexture[list.VtxBuffer.Size];
            for (int i = 0; i < vertices.Length; i++)
            {
                var v = list.VtxBuffer[i];
                vertices[i] = new VertexPositionColorTexture(new Vector3(v.pos.X, v.pos.Y, 0), new Color(v.col), new Vector2(v.uv.X, v.uv.Y));
            }
            for (int c = 0; c < list.CmdBuffer.Size; c++)
            {
                var command = list.CmdBuffer[c];
                if (command.UserCallback != IntPtr.Zero) continue;
                if (command.TextureId == (IntPtr)1) effect.Texture = fontTexture;
                else if (textures.TryGetValue(command.TextureId, out var texture)) effect.Texture = texture;
                else continue;
                var clip = command.ClipRect;
                int x = Math.Max(0, (int)(clip.X - drawData.DisplayPos.X));
                int y = Math.Max(0, (int)(clip.Y - drawData.DisplayPos.Y));
                int right = Math.Min(device.Viewport.Width, (int)(clip.Z - drawData.DisplayPos.X));
                int bottom = Math.Min(device.Viewport.Height, (int)(clip.W - drawData.DisplayPos.Y));
                if (right <= x || bottom <= y || command.ElemCount == 0) continue;
                device.ScissorRectangle = new Rectangle(x, y, right - x, bottom - y);
                var indices = new int[command.ElemCount];
                for (int i = 0; i < indices.Length; i++) indices[i] = list.IdxBuffer[(int)command.IdxOffset + i] + (int)command.VtxOffset;
                foreach (var pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    device.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertices, 0, vertices.Length, indices, 0, indices.Length / 3);
                }
            }
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        game.Window.TextInput -= OnTextInput;
        foreach (var texture in textures.Values) texture.Dispose();
        fontTexture.Dispose();
        effect.Dispose();
        rasterizer.Dispose();
        ImGui.DestroyContext();
    }
}
