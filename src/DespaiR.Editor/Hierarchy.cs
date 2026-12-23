using DespaiR.Core;
using ImGuiNET;
using Microsoft.Xna.Framework.Input;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private const float TreeHeight = 32;
    private bool treeFocused;
    private List<EntityId> visibleRows = [];
    private bool Filtering => !string.IsNullOrWhiteSpace(search);

    private string Kinds(EntityId id)
    {
        if (scene.IsGroup(id)) return "группа папка group folder";
        var a = scene.Appearance(id);
        return "объект object " + (a.Image != null ? "спрайт sprite " : "") +
            (a.Collider != null ? "коллайдер collider " : "") + (a.Animation != null ? "анимация animation " : "")
            + (scene.GraphPath(id) != null ? "граф graph " : "");
    }

    private void Hierarchy()
    {
        Tab(T("Иерархия", "Hierarchy"), true, () => { });
        ImGui.SameLine(left - 47);
        if (ActionButton("...", false, T("Действия с деревом", "Tree options"), 33)) ImGui.OpenPopup("##options");
        if (ImGui.BeginPopup("##options"))
        {
            if (ImGui.MenuItem(T("Раскрыть всё", "Expand all"))) { folded.Clear(); WriteTree(); }
            if (ImGui.MenuItem(T("Свернуть всё", "Collapse all")))
            {
                folded.UnionWith(scene.EntityIds.Where(id => scene.Children(id).Count != 0)); WriteTree();
            }
            if (ImGui.MenuItem(T("Найти выбранное", "Reveal selection"), "", false, selected != null))
            { search = ""; Reveal(selected!.Value); }
            ImGui.Separator();
            if (ImGui.MenuItem(T("Показать все объекты", "Show all"))) { hidden.Clear(); WriteTree(); }
            if (ImGui.MenuItem(T("Снять все блокировки", "Unlock all"))) { locked.Clear(); WriteTree(); }
            ImGui.EndPopup();
        }

        bool filtered = Filtering;
        ImGui.SetNextItemWidth(-40 - (filtered ? 31 : 0));
        if (focusSearch) { ImGui.SetKeyboardFocusHere(); focusSearch = false; }
        ImGui.InputTextWithHint("##objects", T("Имя или тип", "Name or type"), ref search, 120, ImGuiInputTextFlags.AutoSelectAll);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(T("Ctrl+F   Имя, #ID, группа, граф, спрайт, коллайдер", "Ctrl+F   Name, #ID, group, graph, sprite, collider"));
        if (filtered)
        {
            ImGui.SameLine();
            if (ActionButton("x", false, T("Очистить", "Clear"), 24)) search = "";
            if (!Filtering && selected is { } found) Reveal(found);
        }
        ImGui.SameLine();
        ImGui.BeginDisabled(isPlaying);
        if (ActionButton("+", false, T("Добавить", "Add"), 32)) ImGui.OpenPopup("##new");
        if (ImGui.BeginPopup("##new"))
        {
            if (ImGui.MenuItem(T("Объект", "Object"))) CreateAt(ViewCenter);
            if (ImGui.MenuItem(T("Пустая группа", "Empty group"))) NewGroup(false);
            if (ImGui.MenuItem(T("Сгруппировать выбранное", "Group selection"), "Ctrl+G", false, CanEdit)) NewGroup(true);
            if (ImGui.BeginMenu(T("Пресеты", "Presets")))
            {
                foreach (var p in Presets) if (ImGui.MenuItem(p.Name)) AddPreset(p.File, ViewCenter);
                ImGui.EndMenu();
            }
            ImGui.EndPopup();
        }
        ImGui.EndDisabled();

        if (treeDrag != null && (isPlaying || ImGui.IsKeyPressed(ImGuiKey.Escape) || !IsActive)) treeDrag = null;
        var rows = new List<(EntityId Id, int Depth)>();
        var matches = new HashSet<EntityId>();
        var keep = new HashSet<EntityId>();
        if (Filtering)
        {
            var term = search.Trim();
            foreach (var id in scene.EntityIds)
                if (scene.GetName(id).Contains(term, StringComparison.OrdinalIgnoreCase) || $"#{id}" == term
                    || Kinds(id).Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(id); keep.Add(id);
                    keep.UnionWith(scene.Ancestors(id));
                }
        }
        var stack = new Stack<(EntityId Id, int Depth)>();
        stack.Push((default, 0));
        while (stack.TryPop(out var row))
        {
            if (Filtering && row.Id.IsValid && !keep.Contains(row.Id)) continue;
            rows.Add(row);
            if (!Filtering && folded.Contains(row.Id)) continue;
            var children = scene.Children(row.Id);
            for (int i = children.Count - 1; i >= 0; i--) stack.Push((children[i], row.Depth + 1));
        }
        visibleRows = rows.Skip(1).Select(r => r.Id).ToList();
        ImGui.Separator();
        ImGui.BeginChild("##sceneTree", new(0, -26));
        treeFocused = ImGui.IsWindowFocused();
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, V.Zero);
        foreach (var (id, depth) in rows)
        {
            if (id.IsValid && !scene.Exists(id)) continue;
            TreeRow(id, depth, Filtering && !matches.Contains(id));
        }
        ImGui.PopStyleVar();
        if (Filtering && matches.Count == 0) ImGui.TextDisabled(T("Совпадений нет", "No matches"));
        else if (scene.EntityCount == 0) ImGui.TextWrapped(T("Добавьте объект через +", "Use + to add an object"));
        float free = ImGui.GetContentRegionAvail().Y;
        if (free > 4)
        {
            ImGui.InvisibleButton("##space", new(ImGui.GetContentRegionAvail().X, free));
            if (ImGui.IsItemClicked() && treeDrag == null) Select(null);
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem) && treeDrag != null)
            {
                ImGui.SetTooltip(T("В корень сцены", "Move to scene root"));
                if (ImGui.IsMouseReleased(0)) MoveBranches(default);
            }
            if (ImGui.BeginPopupContextItem("##blank"))
            {
                ImGui.BeginDisabled(isPlaying);
                if (ImGui.MenuItem(T("Объект", "Object"))) CreateAt(ViewCenter);
                if (ImGui.MenuItem(T("Пустая группа", "Empty group"))) NewGroup(false);
                if (ImGui.MenuItem(T("Вставить", "Paste"), "Ctrl+V", false, clipboard.Count > 0)) Paste();
                ImGui.EndDisabled();
                ImGui.EndPopup();
            }
        }
        if (treeDrag != null)
        {
            if (!ImGui.IsMouseDown(0)) treeDrag = null;
            else if (ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
            {
                float y = ImGui.GetMousePos().Y - ImGui.GetWindowPos().Y;
                if (y < 15 || y > ImGui.GetWindowHeight() - 15)
                    ImGui.SetScrollY(ImGui.GetScrollY() + (y < 15 ? -5 : 5));
            }
        }
        ImGui.EndChild();
        ImGui.Separator();
        ImGui.TextDisabled(Filtering ? $"{T("Найдено", "Matches")}  {matches.Count}" :
            $"{T("Объекты", "Objects")}  {scene.EntityCount}");
        if (selection.Count > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Rgb(Accent), $"  {T("Выбрано", "Selected")}  {selection.Count}");
        }
    }

    private void TreeSelect(EntityId id)
    {
        var io = ImGui.GetIO();
        int start = visibleRows.IndexOf(rangeAnchor ?? selected ?? default);
        int end = visibleRows.IndexOf(id);
        if (io.KeyShift && start >= 0 && end >= 0)
        {
            rangeAnchor ??= selected;
            if (!io.KeyCtrl) selection.Clear();
            for (int i = Math.Min(start, end); i <= Math.Max(start, end); i++) selection.Add(visibleRows[i]);
            selected = id; nameTarget = null;
        }
        else Select(id, io.KeyCtrl);
    }

    private void TreeKeys(KeyboardState keys, KeyboardState previous)
    {
        if (!treeFocused || visibleRows.Count == 0) return;
        bool Press(Keys k) => keys.IsKeyDown(k) && previous.IsKeyUp(k);
        int i = visibleRows.IndexOf(selected ?? default);
        if (ImGui.GetIO().KeyCtrl && Press(Keys.A))
        {
            selection.Clear(); selection.UnionWith(visibleRows); selected = visibleRows[^1]; rangeAnchor = visibleRows[0];
            return;
        }
        if (Press(Keys.Down)) i++;
        else if (Press(Keys.Up)) i--;
        else if (i >= 0 && Press(Keys.Left))
        {
            var id = visibleRows[i];
            if (!Filtering && scene.Children(id).Count > 0 && folded.Add(id)) { WriteTree(); return; }
            if (scene.Parent(id).IsValid) i = visibleRows.IndexOf(scene.Parent(id));
        }
        else if (i >= 0 && Press(Keys.Right))
        {
            if (!Filtering && folded.Remove(visibleRows[i])) { WriteTree(); return; }
            if (i + 1 < visibleRows.Count && scene.Parent(visibleRows[i + 1]) == visibleRows[i]) i++;
        }
        else return;
        var target = visibleRows[Math.Clamp(i, 0, visibleRows.Count - 1)];
        TreeSelect(target);
        reveal = target;
    }

    private void TreeRow(EntityId id, int depth, bool dim)
    {
        bool root = !id.IsValid;
        bool chosen = !root && selection.Contains(id);
        bool open = Filtering || !folded.Contains(id);
        string label = root ? SceneName : scene.GetName(id);
        var p = ImGui.GetCursorScreenPos();
        float width = ImGui.GetContentRegionAvail().X;
        float indent = Math.Min(depth * 14, Math.Max(0, width - 132));
        var end = p + new V(width, TreeHeight);
        var center = p + new V(indent + 7, TreeHeight / 2);
        var mouse = ImGui.GetMousePos();
        bool arrow = (root || scene.Children(id).Count > 0) && mouse.X < center.X + 9;
        bool padlock = !root && mouse.X >= end.X - 21;
        bool eye = !root && !padlock && mouse.X >= end.X - 43;
        ImGui.PushID("tree" + id);
        bool clicked = ImGui.InvisibleButton("##item", new(width, TreeHeight));
        bool hovered = ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem);
        if (id == reveal) { ImGui.SetScrollHereY(.45f); reveal = null; }
        if (hovered && treeDrag == null)
        {
            if (arrow || eye || padlock) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            if (padlock || eye)
            {
                var source = Restriction(eye ? hidden : locked, id);
                string tip = source.IsValid && source != id ? T("Задано родителем  ", "Inherited from  ") + scene.GetName(source)
                    : eye ? T("Видимость в редакторе", "Editor visibility") : T("Блокировка правки", "Lock editing");
                ImGui.SetTooltip(tip);
            }
            else if (ImGui.IsItemHovered(ImGuiHoveredFlags.DelayNormal))
                ImGui.SetTooltip(root ? label : $"{label}   #{id}\n{T("Двойной щелчок для фокуса", "Double-click to focus")}");
            if (!root && !eye && !padlock && !arrow && ImGui.IsMouseDoubleClicked(0))
            { Select(id); FocusScene(); }
        }
        if (clicked && treeDrag == null)
        {
            if (arrow) { if (!Filtering) Toggle(folded, id); }
            else if (eye || padlock)
            {
                var set = eye ? hidden : locked;
                var source = Restriction(set, id);
                if (!source.IsValid || source == id) Toggle(set, id);
                else Reveal(source);
            }
            else if (root) Select(null);
            else TreeSelect(id);
        }
        if (!root && !isPlaying && !Locked(id) && ImGui.IsItemActive() && ImGui.IsMouseDragging(0) && treeDrag == null)
        {
            if (!chosen) Select(id);
            if (CanEdit) treeDrag = id;
        }
        var d = ImGui.GetWindowDrawList();
        if (chosen || hovered)
            d.AddRectFilled(p, end, Ink(chosen ? 0x483036 : 0x30353D), 3);
        if (chosen) d.AddRectFilled(p, new(p.X + 3, end.Y), Ink(Accent), 1);
        if (root || scene.Children(id).Count > 0)
        {
            var dir = open ? V.UnitX : V.UnitY;
            var tip = open ? V.UnitY : V.UnitX;
            d.AddLine(center - dir * 4 - tip * 2, center + tip * 2, Ink(Muted), 1.5f);
            d.AddLine(center + tip * 2, center + dir * 4 - tip * 2, Ink(Muted), 1.5f);
        }
        TreeIcon(d, center + new V(18, 0), id, chosen);
        var text = center + new V(32, -ImGui.GetFontSize() / 2);
        var limit = end.X - (root ? 2 : 46);
        d.PushClipRect(p, new(limit, end.Y), true);
        bool activeSelf = root || scene.Active(id);
        d.AddText(text, Ink(!activeSelf || Hidden(id) || dim ? 0x89919D : Light), label);
        if (!activeSelf) d.AddLine(text + new V(0, 8), text + new V(ImGui.CalcTextSize(label).X, 8), Ink(Muted));
        d.PopClipRect();
        if (!root) TreeControls(d, new(end.X - 32, center.Y), id, hovered);
        if (hovered && treeDrag != null)
        {
            int side = root || Filtering ? 0 : mouse.Y < p.Y + 8 ? -1 : mouse.Y > end.Y - 8 ? 1 : 0;
            EntityId parent = side == 0 ? id : scene.Parent(id);
            bool invalid = Locked(parent) || selection.Contains(parent) || scene.Ancestors(parent).Any(selection.Contains);
            var ink = Ink(invalid ? Accent : Green);
            if (side == 0) d.AddRect(p, end, ink, 4, 0, 2);
            else
            {
                float y = side < 0 ? p.Y : end.Y - 1;
                d.AddLine(new(center.X, y), new(end.X, y), ink, 2);
                d.AddCircleFilled(new(center.X, y), 3, ink);
            }
            ImGui.SetTooltip(invalid ? T("Цикл или блокировка", "Cycle or lock") :
                (side == 0 ? T("Внутрь  ", "Inside  ") : side < 0 ? T("Перед  ", "Before  ") : T("После  ", "After  ")) + label);
            if (!invalid && ImGui.IsMouseReleased(0))
                MoveBranches(parent, side == 0 ? null : scene.Index(id) + (side > 0 ? 1 : 0));
        }
        if (ImGui.BeginPopupContextItem("##actions"))
        {
            if (root)
            {
                if (ImGui.MenuItem(T("Добавить объект", "Add object"), "", false, !isPlaying)) CreateAt(ViewCenter);
                if (ImGui.MenuItem(T("Пустая группа", "Empty group"), "", false, !isPlaying)) NewGroup(false);
            }
            else TreeMenu(id);
            ImGui.EndPopup();
        }
        ImGui.PopID();
    }

    private void TreeMenu(EntityId id)
    {
        if (!selection.Contains(id)) Select(id);
        if (ImGui.MenuItem(T("Показать в сцене", "Focus"), "F")) FocusScene();
        if (scene.GraphPath(id) is { } path && ImGui.MenuItem(T("Открыть граф", "Open graph"))) ShowGraph(path);
        if (ImGui.MenuItem(T("Переименовать", "Rename"), "F2", false, CanEdit && selection.Count == 1)) rename = true;
        ImGui.Separator();
        if (ImGui.MenuItem(T("Добавить дочерний объект", "Add child"), "", false, CanEdit))
        {
            int start = history.UndoCount;
            CreateAt(Screen(scene.GetPositionValue(id)));
            MoveBranches(id);
            history.GroupSince(start);
        }
        if (ImGui.MenuItem(T("Вложенная группа", "New subgroup"), "", false, CanEdit)) NewGroup(false, id);
        if (ImGui.MenuItem(T("Сгруппировать", "Group"), "Ctrl+G", false, CanEdit)) NewGroup(true);
        if (scene.IsGroup(id) && ImGui.MenuItem(T("Разгруппировать", "Ungroup"), "Ctrl+Shift+G", false, CanEdit && selection.Count == 1)) Ungroup();
        if (ImGui.MenuItem(T("В корень сцены", "Move to root"), "", false, CanEdit && selection.Any(i => scene.Parent(i).IsValid))) MoveBranches(default);
        ImGui.Separator();
        if (ImGui.MenuItem(T("Копировать", "Copy"), "Ctrl+C")) CopySelection();
        if (ImGui.MenuItem(T("Вставить", "Paste"), "Ctrl+V", false, !isPlaying && clipboard.Count > 0)) Paste();
        if (ImGui.MenuItem(T("Дублировать", "Duplicate"), "Ctrl+D", false, CanEdit)) Duplicate();
        if (ImGui.MenuItem(T("Удалить...", "Delete..."), "Del", false, CanChangeBranch)) DeleteSelected();
    }
}
