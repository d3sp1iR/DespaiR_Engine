using Microsoft.Xna.Framework.Input;
using System.Numerics;

namespace DespaiR.Graphics2D;

public static class PlayInput
{
    public static Vector2 Direction(KeyboardState keyboard)
    {
        int Axis(Keys key, Keys arrow) => keyboard.IsKeyDown(key) || keyboard.IsKeyDown(arrow) ? 1 : 0;
        return new(Axis(Keys.D, Keys.Right) - Axis(Keys.A, Keys.Left), Axis(Keys.S, Keys.Down) - Axis(Keys.W, Keys.Up));
    }
}
