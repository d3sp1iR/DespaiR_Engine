using DespaiR.Core;
using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private void TreeIcon(ImDrawListPtr d, V c, EntityId id, bool chosen)
    {
        uint ink = Ink(chosen ? Accent : Muted);
        void Line(int x, int y, int u, int v) => d.AddLine(c + new V(x, y), c + new V(u, v), ink, 1.4f);
        if (!id.IsValid)
        {
            d.AddQuad(c - new V(0, 7), c + new V(8, -3), c + new V(0, 1), c + new V(-8, -3), ink, 1.4f);
            Line(-8, 1, 0, 5); Line(0, 5, 8, 1);
        }
        else if (scene.IsGroup(id))
        {
            Line(-7, -3, -7, -6); Line(-7, -6, -2, -6); Line(-2, -6, 1, -3);
            d.AddRect(c + new V(-7, -3), c + new V(7, 6), ink, 2, 0, 1.4f);
        }
        else if (scene.GraphPath(id) != null)
        {
            d.AddQuad(c - new V(0, 8), c + new V(7, -4), c, c + new V(-7, -4), ink, 1.4f);
            Line(-7, -4, -7, 4); Line(7, -4, 7, 4); Line(0, 0, 0, 8);
            Line(-7, 4, 0, 8); Line(7, 4, 0, 8);
        }
        else if (scene.Appearance(id).Image != null)
        {
            d.AddRect(c + new V(-7, -6), c + new V(7, 6), ink, 2, 0, 1.4f);
            Line(-7, 4, -3, -1); Line(-3, -1, 0, 2); Line(0, 2, 3, -2); Line(3, -2, 7, 3);
            d.AddCircleFilled(c + new V(-3, -3), 1.3f, ink);
        }
        else
        {
            d.AddRect(c - new V(6), c + new V(6), ink, 2, 0, 1.4f);
            Line(0, -3, 0, 3); Line(-3, 0, 3, 0);
        }
    }

    private void TreeControls(ImDrawListPtr d, V c, EntityId id, bool hover)
    {
        bool off = Hidden(id);
        uint eyeColor = Ink(off ? Accent : hover ? Light : Muted);
        V a = c - new V(7, 0), b = c + new V(7, 0);
        d.AddBezierQuadratic(a, c - new V(0, 9), b, eyeColor, 1.4f);
        d.AddBezierQuadratic(a, c + new V(0, 9), b, eyeColor, 1.4f);
        if (off) d.AddLine(c + new V(-6, 6), c + new V(6, -6), eyeColor, 1.6f);
        else d.AddCircleFilled(c, 2, eyeColor);
        bool closed = Locked(id);
        uint color = Ink(closed ? 0xE8BB77 : hover ? Muted : 0x626B78);
        c.X += 21;
        d.AddRect(c + new V(-5, -1), c + new V(5, 6), color, 2, 0, 1.4f);
        if (!closed) c.X -= 3;
        d.AddBezierQuadratic(c + new V(-3, -3), c - new V(0, 10), c + new V(3, -3), color, 1.5f);
        d.AddLine(c + new V(3, -3), c + new V(3, -1), color, 1.5f);
        if (closed) d.AddLine(c + new V(-3, -3), c + new V(-3, -1), color, 1.5f);
    }
}
