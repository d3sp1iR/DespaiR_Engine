using DespaiR.Graphics2D;
using DespaiR.Core;
using ImGuiNET;
using Microsoft.Xna.Framework.Input;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private readonly HashSet<EntityId> selection = [];
    private bool CanEdit => !isPlaying && selection.Any(id => !scene.Appearance(id).Locked);
    private bool hasTiles => scene.TileMap.Enumerate().Any();
    private V origin, pointer;
    private bool dragging, marquee;
    private V axis;
    private V Direction(V unit) => V.Normalize(Project(unit));
    private V AxisAt(V screen)
    {
        if (tool != EditorTool.Move || selected is not { } id || scene.Appearance(id) is { Locked: true } or { Hidden: true }) return V.Zero;
        var delta = screen - Screen(scene.GetPositionValue(id));
        foreach (var unit in new[] { V.UnitX, V.UnitY })
        {
            var dir = Direction(unit);
            var extent = V.Dot(dir, delta);
            if (extent is > 10 and < 77 && (delta - dir * extent).Length() < 8) return unit;
        }
        return V.Zero;
    }

    private void Handles(ImDrawListPtr d, V center)
    {
        foreach (var unit in new[] { V.UnitX, V.UnitY })
        {
            var dir = Direction(unit);
            var normal = new V(-dir.Y, dir.X);
            var tip = center + dir * 70;
            var color = Ink(axis == unit ? Light : unit == V.UnitX ? Accent : Green);
            d.AddLine(center, tip, Ink(Field), 5);
            d.AddLine(center, tip, color, 2);
            d.AddTriangleFilled(tip, tip - dir * 12 + normal * 6, tip - dir * 12 - normal * 6, color);
            d.AddText(tip + dir * 10 - new V(4, 7), color, unit == V.UnitX ? "X" : "Y");
        }
        d.AddRectFilled(center - new V(4), center + new V(4), Ink(Light));
    }
    private V Project(V cell) => scene.Orthogonal ? cell * 32 : grid.Projection.Project(cell);
    private V Screen(V cell) => camera.WorldToScreen(Project(cell));
    private V Cell(V screen) => scene.Orthogonal ? camera.ScreenToWorld(screen) / 32 : grid.Projection.Unproject(camera.ScreenToWorld(screen));
    private static V Round(V p) => new(MathF.Floor(p.X + .5f), MathF.Floor(p.Y + .5f));
    private bool InScene(V p) => p.X >= viewMin.X && p.X < viewMax.X && p.Y >= viewMin.Y && p.Y < viewMax.Y;
    private V MapCenter => new((scene.TileMap.Width - 1) / 2f, (scene.TileMap.Height - 1) / 2f);

    private void FocusScene()
    {
        var ids = selection.Count > 0 ? (IEnumerable<EntityId>)selection : scene.EntityIds;
        var points = new List<V>();
        foreach (var id in ids)
        {
            var center = Project(scene.GetPositionValue(id));
            var style = scene.Appearance(id);
            var size = Size(style) / camera.Zoom;
            var half = (V.Abs(Turn(new(size.X, 0), style.Rotation)) + V.Abs(Turn(new(0, size.Y), style.Rotation))) / 2;
            points.Add(center - half);
            points.Add(center + half);
        }
        if (selection.Count == 0) points.AddRange(scene.TileMap.Enumerate().Select(t => Project(new(t.X, t.Y))));
        if (points.Count == 0) points.Add(Project(MapCenter));
        var min = points.Aggregate(V.Min);
        var max = points.Aggregate(V.Max);
        var fit = camera.ViewportSize / (max - min + new V(110));
        camera.Zoom = Math.Clamp(Math.Min(fit.X, fit.Y), .15f, 1);
        camera.Position = ViewCenter - (min + max) * .5f * camera.Zoom;
    }

    private void Select(EntityId? id, bool toggle = false)
    {
        if (!toggle) selection.Clear();
        if (id is { } value && !selection.Add(value)) selection.Remove(value);
        selected = selection.Count == 0 ? null : selection.Last();
        nameTarget = null;
    }

    private void SelectFromClick(EntityId id)
    {
        if (ImGui.GetIO().KeyShift) { selection.Add(id); selected = id; }
        else Select(id, ImGui.GetIO().KeyCtrl);
    }

    private float FitScale(string image)
    {
        if (Texture(image) is not { } t) return 1;
        V fit = (viewMax - viewMin) * .46f / (t.Size * camera.Zoom);
        return Math.Min(1, Math.Min(fit.X, fit.Y));
    }

    private void PruneSelection()
    {
        selection.RemoveWhere(id => !scene.Exists(id));
        if (selected is { } id && !selection.Contains(id))
            selected = selection.Count == 0 ? null : selection.Last();
    }

    private void CreateAt(V point, string? image = null)
    {
        if (isPlaying) return;
        graphPanel = gameView = false;
        SetTool(EditorTool.Selection);
        var start = history.UndoCount;
        var cell = Cell(point);
        if (snap) cell = Round(cell);
        var id = history.CreateEntity(cell);
        string name = image is null ? T("Объект", "Object") : Path.GetFileNameWithoutExtension(image);
        history.RenameEntity(id, scene.GetUniqueName(string.IsNullOrWhiteSpace(name) ? "Sprite" : name, id));
        if (image is not null) history.SetAppearance(id, new(image, Scale: FitScale(image), Animation: ReadAnimation(image)));
        history.GroupSince(start);
        Select(id);
    }

    private readonly List<(V Position, string Name, SpriteAppearance Appearance, string? Graph)> clipboard = [];
    private void CopySelection()
    {
        clipboard.Clear();
        foreach (var id in selection)
            clipboard.Add((scene.GetPositionValue(id), scene.GetName(id), scene.Appearance(id), scene.GraphPath(id)));
    }

    private void Paste()
    {
        if (clipboard.Count == 0 || isPlaying) return;
        int start = history.UndoCount;
        Select(null);
        foreach (var item in clipboard)
        {
            var id = history.CreateEntity(item.Position + V.One);
            history.RenameEntity(id, scene.GetUniqueName(item.Name, id));
            history.SetAppearance(id, item.Appearance);
            if (item.Graph != null) history.SetGraph(id, item.Graph);
            Select(id, true);
        }
        history.GroupSince(start);
    }

    private void Duplicate()
    {
        if (!CanEdit) return;
        var start = history.UndoCount;
        var sources = selection.Where(id => !scene.Appearance(id).Locked).ToArray();
        Select(null);
        foreach (var id in sources)
        {
            var copy = history.DuplicateEntity(id);
            history.MoveEntity(copy, scene.GetPositionValue(id) + V.UnitX);
            Select(copy, true);
        }
        history.GroupSince(start);
    }

    private void DeleteSelected()
    {
        if (!CanEdit) return;
        var start = history.UndoCount;
        foreach (var id in selection)
            if (!scene.Appearance(id).Locked) history.DeleteEntity(id);
        history.GroupSince(start);
        PruneSelection();
    }

    private void SetTool(EditorTool value)
    {
        CancelGesture();
        tool = value;
        if (value == EditorTool.Tiles) OpenDock(Dock.Palette);
    }

    private void CancelGesture()
    {
        axis = V.Zero;
        painting = dragging = marquee = false;
        stroke.Clear();
    }

    private void ProcessInput()
    {
        var mouse = Mouse.GetState();
        var keys = Keyboard.GetState();
        var prevKeys = previousKeyboard;
        var prev = previousMouse;
        previousMouse = mouse;
        previousKeyboard = keys;
        hovered = null;
        pointer = new(mouse.X, mouse.Y);
        var io = ImGui.GetIO();
        if (!IsActive || ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup))
        {
            CancelGesture();
            assetDrag = null;
            return;
        }
        bool Press(Keys key) => keys.IsKeyDown(key) && prevKeys.IsKeyUp(key);
        if (Press(Keys.Escape)) { CancelGesture(); assetDrag = null; }
        if (!io.WantTextInput && !ImGui.IsAnyItemActive())
        {
            if (graphPanel)
            {
                if (Press(Keys.Escape)) { ResetWiring(); graphNote = ""; }
                if (Press(Keys.F)) fitGraph = true;
                if (!isPlaying)
                {
                    if (Press(Keys.Delete)) DeleteNode();
                    if (io.KeyCtrl && Press(Keys.D)) DuplicateNode();
                    if (io.KeyCtrl && Press(Keys.Z)) Undo();
                    if (io.KeyCtrl && Press(Keys.Y)) Redo();
                    if (io.KeyCtrl && Press(Keys.S)) Save();
                    if (io.KeyCtrl && Press(Keys.O)) PathDialog(FileAction.Graph);
                    if (io.KeyCtrl && Press(Keys.N)) NewGraph();
                }
                return;
            }
            if (Press(Keys.Escape)) SetTool(EditorTool.Selection);
            if (io.KeyShift && Press(Keys.Space)) maximized = !maximized;
            if (io.KeyCtrl && Press(Keys.K)) focusCommands = true;
            if (!isPlaying && io.KeyCtrl)
            {
                if (Press(Keys.Z)) Undo();
                if (Press(Keys.Y)) Redo();
                if (Press(Keys.C) && selection.Count != 0) CopySelection();
                if (Press(Keys.V)) Paste();
                if (Press(Keys.D)) Duplicate();
                if (Press(Keys.S)) { if (io.KeyShift) PathDialog(FileAction.Save); else Save(); }
                if (Press(Keys.N)) Request(NewDocument);
                if (Press(Keys.O)) Request(() => PathDialog(FileAction.Open));
            }
            else if (!gameView && !graphPanel && !isPlaying)
            {
                if (Press(Keys.F)) FocusScene();
                if (Press(Keys.F2) && CanEdit) { rename = true; maximized = false; }
                if (Press(Keys.G)) gridVisible = !gridVisible;
                if (Press(Keys.Delete)) DeleteSelected();
                if (Press(Keys.V)) SetTool(EditorTool.Selection);
                if (Press(Keys.W)) SetTool(EditorTool.Move);
                if (Press(Keys.E)) SetTool(EditorTool.Rotate);
                if (Press(Keys.R)) SetTool(EditorTool.Scale);
                if (Press(Keys.T)) SetTool(EditorTool.Tiles);
            }
        }

        bool down = mouse.LeftButton == ButtonState.Pressed;
        bool click = down && prev.LeftButton == ButtonState.Released;
        bool inside = InScene(pointer) && !ImGui.IsWindowHovered(ImGuiHoveredFlags.AnyWindow);
        if (!down && assetDrag is { } asset)
        {
            assetDrag = null;
            if (InScene(pointer) && !gameView && !graphPanel)
            {
                if (asset.StartsWith("@factory/")) AddPreset(asset[9..], pointer);
                else CreateAt(pointer, asset);
            }
        }
        if (gameView && isPlaying && playingGraphs != null)
        {
            if (AcceptGameInput && Press(Keys.R) && !io.KeyCtrl) { RestartPlay(); return; }
            var local = pointer - viewMin;
            bool onUi = playingGraphs.HasButton && gameUi.Canvas.HitTest(local) is not Canvas and not null;
            if (AcceptGameInput && simulationClock?.IsPaused == false && playingGraphs.RoundResult == null)
            {
                if (playingGraphs.HasButton) gameUi.HandlePointer(local, down, inside && click);
                bool right = mouse.RightButton == ButtonState.Pressed && prev.RightButton == ButtonState.Released;
                var direction = io.KeyCtrl || io.KeyAlt ? V.Zero : PlayInput.Direction(keys);
                playingGraphs.SetInput(new(direction, inside && !onUi && (click || right) ? Cell(pointer) : null, Press(Keys.E), io.KeyShift));
            }
        }
        if (graphPanel || gameView || isPlaying) { CancelGesture(); return; }
        if (inside && !io.WantCaptureMouse)
        {
            var wheel = mouse.ScrollWheelValue - prev.ScrollWheelValue;
            if (wheel != 0) camera.ZoomAt(Math.Clamp(camera.Zoom * MathF.Pow(1.15f, wheel / 120f), .15f, 6f), pointer);
            if (mouse.MiddleButton == ButtonState.Pressed || (down && keys.IsKeyDown(Keys.Space)))
            {
                CancelGesture();
                camera.Pan(pointer - new V(prev.X, prev.Y));
                return;
            }
            if (tool == EditorTool.Tiles)
            {
                var cell = Round(Cell(pointer));
                if (scene.TileMap.Contains((int)cell.X, (int)cell.Y))
                {
                    hovered = ((int)cell.X, (int)cell.Y);
                    if (click) painting = true;
                    if (painting && down && !stroke.Contains((hovered.Value.X, hovered.Value.Y, selectedTile)))
                        stroke.Add((hovered.Value.X, hovered.Value.Y, selectedTile));
                }
            }
            else if (click)
            {
                origin = pointer;
                axis = AxisAt(pointer);
                if (axis != V.Zero) { dragging = true; return; }
                var hit = DrawOrder().Reverse().FirstOrDefault(id => !scene.Appearance(id).Locked && Hit(id));
                if (hit.IsValid)
                {
                    if (io.KeyCtrl || !selection.Contains(hit)) SelectFromClick(hit);
                    dragging = selection.Contains(hit) && !scene.Appearance(hit).Locked;
                }
                else
                {
                    if (!io.KeyCtrl && !io.KeyShift) Select(null);
                    marquee = true;
                }
            }
        }
        if (down) return;
        if (painting) history.PaintStroke(stroke);
        if (marquee && Moved)
            foreach (var id in scene.EntityIds)
            {
                var p = Screen(scene.GetPositionValue(id));
                if (scene.Appearance(id) is { Hidden: false, Locked: false } && V.Clamp(p, V.Min(origin, pointer), V.Max(origin, pointer)) == p)
                    selection.Add(id);
            }
        if (marquee) selected = selection.Count == 0 ? null : selection.Last();
        if (dragging && Moved)
        {
            var start = history.UndoCount;
            foreach (var id in selection)
            {
                var (p, a) = Preview(id);
                history.MoveEntity(id, p);
                history.SetAppearance(id, a);
            }
            history.GroupSince(start);
        }
        CancelGesture();
    }

    private bool Moved => V.DistanceSquared(pointer, origin) >= 16;
    private (V, SpriteAppearance) Preview(EntityId id)
    {
        var p = scene.GetPositionValue(id);
        var a = scene.Appearance(id);
        if (!dragging || !Moved || !selection.Contains(id) || a.Locked) return (p, a);
        var dx = pointer.X - origin.X;
        if (tool == EditorTool.Rotate) return (p, a with { Rotation = snap ? MathF.Round((a.Rotation + dx) / 15) * 15 : a.Rotation + dx });
        if (tool == EditorTool.Scale) return (p, a with { Scale = Math.Clamp(snap ? MathF.Round((a.Scale + dx * .01f) * 10) / 10 : a.Scale + dx * .01f, .01f, 50) });
        var delta = axis == V.Zero ? Cell(pointer) - Cell(origin) :
            axis * (V.Dot(pointer - origin, Direction(axis)) / (Project(axis).Length() * camera.Zoom));
        if (snap)
        {
            var anchor = scene.GetPositionValue(selected ?? id);
            delta = Round(anchor + delta) - anchor;
            if (axis != V.Zero) delta *= axis;
        }
        return (p + delta, a);
    }

    private IEnumerable<EntityId> DrawOrder() => scene.EntityIds.Where(id => !scene.Appearance(id).Hidden)
        .OrderBy(id => scene.Appearance(id).Layer).ThenBy(id => Project(scene.GetPositionValue(id)).Y).ThenBy(id => id);
    private static V Turn(V v, float angle) => V.Transform(v, System.Numerics.Matrix3x2.CreateRotation(angle * MathF.PI / 180));
    private V Size(SpriteAppearance a) => (Texture(a.Image)?.Size ?? new V(30)) * a.Scale * camera.Zoom;
    private bool Hit(EntityId id)
    {
        var a = scene.Appearance(id);
        var d = V.Abs(Turn(pointer - Screen(scene.GetPositionValue(id)), -a.Rotation));
        var bounds = V.Max(Size(a) / 2, new V(6));
        return d.X <= bounds.X && d.Y <= bounds.Y;
    }

    private void DrawWorld()
    {
        var d = ImGui.GetBackgroundDrawList();
        d.PushClipRect(viewMin, viewMax, true);
        d.AddRectFilled(viewMin, viewMax, Ink(Field));
        if (gridVisible && !gameView)
        {
            var lo = new[] { Cell(viewMin), Cell(viewMax), Cell(new(viewMin.X, viewMax.Y)), Cell(new(viewMax.X, viewMin.Y)) };
            var min = lo.Aggregate(V.Min) - V.One;
            var max = lo.Aggregate(V.Max) + V.One;
            int step = camera.Zoom < .45f ? 4 : 1;
            for (float x = MathF.Floor(min.X / step) * step; x <= max.X && x + step > x; x += step)
                d.AddLine(Screen(new(x - .5f, min.Y)), Screen(new(x - .5f, max.Y)), Ink(x % 4 == 0 ? 0x262A30 : 0x21252A));
            for (float y = MathF.Floor(min.Y / step) * step; y <= max.Y && y + step > y; y += step)
                d.AddLine(Screen(new(min.X, y - .5f)), Screen(new(max.X, y - .5f)), Ink(y % 4 == 0 ? 0x262A30 : 0x21252A));
        }
        void Tile(int x, int y, TileType type)
        {
            var p = Screen(new(x, y));
            float z = camera.Zoom;
            var a = Screen(new(x - .5f, y - .5f));
            var b = Screen(new(x + .5f, y - .5f));
            var c = Screen(new(x + .5f, y + .5f));
            var e = Screen(new(x - .5f, y + .5f));
            d.AddQuadFilled(a, b, c, e, Ink(type == TileType.Empty ? Field : (x + y) % 2 == 0 ? 0x45725A : 0x507D60));
            d.AddQuad(a, b, c, e, Ink(0x304F44));
            if (type == TileType.Tree)
            {
                d.AddRectFilled(p - new V(3, 14) * z, p + new V(3, 2) * z, Ink(0x986949));
                for (int i = 0; i < 3; i++)
                {
                    var q = p - new V(0, 8 + 9 * i) * z;
                    d.AddTriangleFilled(q - new V(14, 0) * z, q - new V(0, 21) * z, q + new V(14, 0) * z, Ink(new[] { 0x164537, 0x297055, 0x52AB75 }[i]));
                }
            }
            if (type == TileType.Hero) d.AddCircleFilled(p, 9 * z, Ink(0xFFBD69));
        }
        foreach (var (x, y, t) in scene.TileMap.Enumerate()) Tile(x, y, t.Type);
        foreach (var (x, y, t) in stroke) Tile(x, y, t);
        if (hovered is { } h)
            d.AddQuad(Screen(new(h.X - .5f, h.Y - .5f)), Screen(new(h.X + .5f, h.Y - .5f)), Screen(new(h.X + .5f, h.Y + .5f)), Screen(new(h.X - .5f, h.Y + .5f)), Ink(Accent), 2);
        foreach (var id in DrawOrder())
        {
            var (cell, style) = Preview(id);
            var p = Screen(cell);
            var size = Size(style);
            var x = Turn(new(size.X / 2, 0), style.Rotation);
            var y = Turn(new(0, size.Y / 2), style.Rotation);
            var (image, flip) = playingGraphs?.Animator.Frame(id, style) ?? (style.Image, false);
            if (flip) x = -x;
            if (Texture(image) is { } texture) d.AddImageQuad(texture.Id, p - x - y, p + x - y, p + x + y, p - x + y);
            else
            {
                d.AddQuadFilled(p - y, p + x, p + y, p - x, Ink(style.Image is null ? 0x789BBC : 0xEA468A));
                d.AddQuad(p - y, p + x, p + y, p - x, Ink(Light));
                d.AddCircleFilled(p, 3, Ink(Field));
            }
            if (!gameView && style.Collider is { Enabled: true } collider && (showColliders || selection.Contains(id))) DrawCollider(d, cell, collider);
            if (!gameView && selection.Contains(id))
            {
                d.AddQuad(p - x - y, p + x - y, p + x + y, p - x + y, Ink(Accent), 2);
                foreach (var corner in new[] { p - x - y, p + x - y, p + x + y, p - x + y }) d.AddRectFilled(corner - new V(3), corner + new V(3), Ink(Light));
                d.AddText(p + new V(10, Math.Abs(x.Y) + Math.Abs(y.Y) + 6), Ink(Light), scene.GetName(id));
            }
        }
        if (!gameView && selected is { } primary && scene.Exists(primary))
        {
            var (cell, a) = Preview(primary);
            var center = Screen(cell);
            if (!a.Hidden && !a.Locked)
            {
                if (tool == EditorTool.Move) Handles(d, center);
                if (tool == EditorTool.Rotate) d.AddCircle(center, 42, Ink(Accent), 48, 2);
                if (dragging && Moved)
                    d.AddText(pointer + new V(12, 10), Ink(Light), $"X {cell.X:0.00}   Y {cell.Y:0.00}   {a.Rotation:0}°   x{a.Scale:0.00}");
            }
        }
        if (marquee && Moved)
        {
            d.AddRectFilled(V.Min(origin, pointer), V.Max(origin, pointer), 0x33565CE7);
            d.AddRect(V.Min(origin, pointer), V.Max(origin, pointer), Ink(Accent));
        }
        if (assetDrag is not null && InScene(pointer) && Texture(assetDrag) is { } ghost)
        {
            var half = ghost.Size * (.5f * FitScale(assetDrag) * camera.Zoom);
            d.AddImage(ghost.Id, pointer - half, pointer + half, V.Zero, V.One, 0x88FFFFFF);
        }
        d.PopClipRect();
    }
}
