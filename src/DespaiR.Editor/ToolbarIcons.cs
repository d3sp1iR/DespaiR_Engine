using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private enum Glyph { Select, Move, Rotate, Scale, Tiles, Play, Pause, Stop, Step, Save, Undo, Redo }

    private static bool Icon(Glyph glyph, string tip, bool active = false)
    {
        var d = ImGui.GetWindowDrawList();
        var p = ImGui.GetCursorScreenPos();
        var size = new V(33, 30);
        bool clicked = ImGui.InvisibleButton("##" + glyph, size);
        bool hover = ImGui.IsItemHovered();
        if (hover) ImGui.SetTooltip(tip);
        var center = p + size / 2;
        uint color = ImGui.GetColorU32(Rgb(active ? Accent : glyph == Glyph.Play ? Green : Light));
        d.AddRectFilled(p, p + size, ImGui.GetColorU32(Rgb(hover ? Edge : active ? 0x43292E : 0x292D33)), 4);
        if (active) d.AddRect(p, p + size, Ink(0x9F4243), 4);
        V At(float x, float y) => center + new V(x, y);
        void Line(float a, float b, float x, float y) => d.AddLine(At(a, b), At(x, y), color, 1.5f);
        switch (glyph)
        {
            case Glyph.Select:
                Line(-6, -8, 6, 0); Line(6, 0, 0, 1); Line(0, 1, -2, 8); Line(-2, 8, -6, -8);
                break;
            case Glyph.Move:
                Line(-8, 0, 8, 0); Line(0, -8, 0, 8);
                foreach (int i in new[] { -1, 1 })
                {
                    Line(8 * i, 0, 5 * i, -3); Line(8 * i, 0, 5 * i, 3);
                    Line(0, 8 * i, -3, 5 * i); Line(0, 8 * i, 3, 5 * i);
                }
                break;
            case Glyph.Scale:
                Line(-7, 7, 7, -7); Line(7, -7, 7, -1); Line(7, -7, 1, -7);
                Line(-7, 7, -7, 1); Line(-7, 7, -1, 7);
                break;
            case Glyph.Tiles:
                d.AddRect(At(-8, -8), At(8, 8), color, 2);
                Line(0, -8, 0, 8); Line(-8, 0, 8, 0);
                break;
            case Glyph.Play:
            case Glyph.Step:
                d.AddTriangleFilled(At(-5, -6), At(6, 0), At(-5, 6), color);
                if (glyph == Glyph.Step) Line(8, -7, 8, 7);
                break;
            case Glyph.Pause:
                Line(-2, -6, -2, 6); Line(2, -6, 2, 6);
                break;
            case Glyph.Stop: d.AddRectFilled(At(-6, -6), At(6, 6), color); break;
            case Glyph.Save:
                d.AddRect(At(-8, -8), At(8, 8), color, 2);
                d.AddRect(At(-4, -8), At(3, -2), color);
                d.AddRect(At(-5, 2), At(5, 8), color);
                break;
            case Glyph.Rotate:
                d.PathArcTo(center, 6, -1.7f, 3.8f);
                d.PathStroke(color, ImDrawFlags.None, 1.5f);
                Line(-5, -4, -1, -4); Line(-5, -4, -5, 0);
                break;
            default:
                int s = glyph == Glyph.Undo ? 1 : -1;
                d.AddBezierCubic(At(-7 * s, 1), At(-4 * s, -7), At(6 * s, -7), At(7 * s, 2), color, 1.5f);
                Line(-7 * s, 1, -7 * s, -4); Line(-7 * s, 1, -2 * s, 1);
                break;
        }
        return clicked;
    }
}
