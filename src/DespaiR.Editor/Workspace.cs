using DespaiR.Core;
using ImGuiNET;
using Microsoft.Xna.Framework.Input;
using V = System.Numerics.Vector2;
using C = System.Numerics.Vector4;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private enum Dock { Resources, Presets, Console, History, Palette }
    private Dock dock;
    private V viewMin, viewMax;
    private V ViewCenter => (viewMin + viewMax) / 2;
    private float left, right, bottom;
    private float leftWidth, rightWidth, dockHeight;
    private bool gameView, maximized, collapsed, gridVisible = true, snap, english;
    private string search = "", commands = "", pendingName = "";
    private bool focusCommands, rename;
    private EntityId? nameTarget;
    private string T(string ru, string en) => english ? en : ru;
    private string SceneName => scenePath is null ? T("Без названия", "Untitled") : Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(scenePath));
    private const ImGuiWindowFlags Fixed = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize |
        ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBringToFrontOnFocus;
    private static C Rgb(int rgb) => new((rgb >> 16) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, 1);
    private static uint Ink(int rgb) => ImGui.ColorConvertFloat4ToU32(Rgb(rgb));
    private const int Accent = 0xE75C56, Muted = 0xB0B7C1, Light = 0xF1F3F5, Green = 0x75D6AA;
    private const int Field = 0x191C20, Surface = 0x202328, Edge = 0x373C43;

    private static void ApplyTheme()
    {
        var s = ImGui.GetStyle();
        s.WindowPadding = new(12, 8);
        s.FramePadding = new(9, 6);
        s.ItemSpacing = new(7, 6);
        s.WindowBorderSize = 0;
        s.FrameRounding = s.PopupRounding = s.GrabRounding = 4;
        s.ScrollbarSize = 10;
        s.WindowMinSize = new(1, 1);
        s.Colors[(int)ImGuiCol.Text] = Rgb(Light);
        s.Colors[(int)ImGuiCol.TextDisabled] = Rgb(Muted);
        s.Colors[(int)ImGuiCol.WindowBg] = Rgb(Surface);
        s.Colors[(int)ImGuiCol.PopupBg] = Rgb(0x25292F);
        s.Colors[(int)ImGuiCol.MenuBarBg] = Rgb(Field);
        s.Colors[(int)ImGuiCol.FrameBg] = Rgb(Field);
        s.Colors[(int)ImGuiCol.Button] = Rgb(0x2C3037);
        s.Colors[(int)ImGuiCol.Border] = s.Colors[(int)ImGuiCol.Separator] = Rgb(Edge);
        s.Colors[(int)ImGuiCol.Header] = Rgb(0x392B30);
        s.Colors[(int)ImGuiCol.TitleBgActive] = Rgb(0x343941);
        s.Colors[(int)ImGuiCol.ModalWindowDimBg] = new(0, 0, 0, .52f);
        s.Colors[(int)ImGuiCol.CheckMark] = s.Colors[(int)ImGuiCol.SliderGrab] = Rgb(Accent);
        foreach (var color in new[] { ImGuiCol.ButtonHovered, ImGuiCol.HeaderHovered, ImGuiCol.FrameBgHovered })
            s.Colors[(int)color] = Rgb(0x3C424B);
        foreach (var color in new[] { ImGuiCol.ButtonActive, ImGuiCol.HeaderActive, ImGuiCol.FrameBgActive })
            s.Colors[(int)color] = Rgb(0x653539);
    }

    private void Layout()
    {
        var previousCenter = ViewCenter;
        var width = viewportSize.X;
        var height = viewportSize.Y;
        left = maximized || width < 870 ? 0 : Math.Clamp(leftWidth > 0 ? leftWidth : width * .154f, 195, width * .29f);
        right = maximized || width < 640 ? 0 : Math.Clamp(rightWidth > 0 ? rightWidth : width * .202f, 258, Math.Max(258, width * .34f));
        bottom = maximized ? 0 : collapsed || height < 525 ? 40 : Math.Clamp(dockHeight > 0 ? dockHeight : height * .225f, 150, height * .42f);
        viewMin = new(MathF.Round(left) + 3, 166);
        viewMax = new(Math.Max(viewMin.X + 1, MathF.Round(width - right) - 3), Math.Max(167, MathF.Round(height - bottom) - 31));
        camera.Pan(ViewCenter - previousCenter);
        camera.SetViewport(viewMax - viewMin);
        gameUi.Canvas.Layout(viewMax - viewMin);
    }

    private static void PanelAt(string id, V pos, V size, int color = Surface, bool scroll = true)
    {
        ImGui.SetNextWindowPos(pos);
        ImGui.SetNextWindowSize(V.Max(size, V.One));
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Rgb(color));
        ImGui.Begin(id, Fixed | (scroll ? 0 : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse));
        ImGui.PopStyleColor();
    }

    private static void Tab(string label, bool active, Action choose)
    {
        ImGui.PushStyleColor(ImGuiCol.Button, C.Zero);
        ImGui.PushStyleColor(ImGuiCol.Text, Rgb(active ? Light : Muted));
        if (ImGui.Button(label)) choose();
        ImGui.PopStyleColor(2);
        if (!active) return;
        var max = ImGui.GetItemRectMax();
        ImGui.GetWindowDrawList().AddLine(new(ImGui.GetItemRectMin().X, max.Y + 1), max + new V(0, 1), Ink(Accent), 2);
    }

    private static bool ActionButton(string label, bool active = false, string? tip = null, float width = 0)
    {
        if (active) ImGui.PushStyleColor(ImGuiCol.Button, Rgb(0xAF3434));
        bool clicked = ImGui.Button(label, new(width, 28));
        if (active) ImGui.PopStyleColor();
        if (tip is not null && ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        return clicked;
    }

    private void DrawWorkspace()
    {
        PruneSelection();
        DrawMenu();
        DrawToolbar();
        if (left > 0)
        {
            PanelAt("##hierarchy", new(0, 90), new(left, viewMax.Y - 90), scroll: graphPanel);
            if (graphPanel) GraphSidebar(); else Hierarchy();
            ImGui.End();
            Splitter("left", new(left - 1, 90), new(5, viewMax.Y - 90), d => leftWidth = left + d.X);
        }
        if (right > 0)
        {
            PanelAt("##inspector", new(viewMax.X + 3, 90), new(right, viewportSize.Y - 121));
            Inspector();
            ImGui.End();
            Splitter("right", new(viewMax.X, 90), new(5, viewportSize.Y - 121), d => rightWidth = right - d.X);
        }
        if (bottom > 0)
        {
            PanelAt("##bottom", new(0, viewMax.Y + 3), new(viewMax.X, bottom));
            DrawDock();
            ImGui.End();
            if (!collapsed) Splitter("bottom", new(0, viewMax.Y - 1), new(viewMax.X, 5), d => dockHeight = bottom - d.Y);
        }
        DrawDocuments();
        if (graphPanel) DrawGraph();
        else if (assetDrag == null && !gameView && scene.EntityCount == 0 && !hasTiles && tool != EditorTool.Tiles && !isPlaying)
            EmptyHint();
        PanelAt("##status", new(0, viewportSize.Y - 28), new(viewportSize.X, 28), Field, false);
        ImGui.TextColored(Rgb(isPlaying ? Green : Muted), isPlaying ? $"{status}  /  {simulationClock?.StepCount}" :
            dirty ? T("Есть изменения", "Modified") : T("Редактирование", "Editing"));
        ImGui.SameLine(185);
        ImGui.TextDisabled(graphPanel ? "DespaiR Graph" : gameView ? T("Игра", "Game") :
            $"{ToolName(tool)}   /   {scene.EntityCount}   {T("объектов", "objects")}   /   F  {T("Показать", "Focus")}");
        if (viewportSize.X > 860)
        {
            ImGui.SameLine(550);
            ImGui.TextUnformatted(console.Split('\n')[0]);
        }
        ImGui.End();
        DrawDialogs();
        DeleteDialog();
        AnimationWindow();
    }

    private static void Splitter(string id, V pos, V size, Action<V> resize)
    {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, V.Zero);
        PanelAt("##divider" + id, pos, size, 0x141619, false);
        ImGui.InvisibleButton("##resize", size);
        if (ImGui.IsItemHovered() || ImGui.IsItemActive())
        {
            ImGui.SetMouseCursor(size.X < size.Y ? ImGuiMouseCursor.ResizeEW : ImGuiMouseCursor.ResizeNS);
            ImGui.GetWindowDrawList().AddRectFilled(pos, pos + size, Ink(Accent));
        }
        if (ImGui.IsItemActive()) resize(ImGui.GetIO().MouseDelta);
        ImGui.End();
        ImGui.PopStyleVar();
    }

    private void DrawMenu()
    {
        PanelAt("##menu", V.Zero, new(viewportSize.X, 40), Field, false);
        ImGui.Image(ui.Logo, new(26, 26));
        var entries = new (string Category, string Name, string Keys, bool Enabled, Action Run)[]
        {
            ("Файл",T("Новая сцена","New scene"),"Ctrl+N",!isPlaying,() => Request(NewDocument)),
            ("Файл",T("Открыть сцену","Open scene"),"Ctrl+O",!isPlaying,() => Request(() => PathDialog(FileAction.Open))),
            ("Файл",T("Сохранить","Save"),"Ctrl+S",!isPlaying,() => Save()),
            ("Файл",T("Сохранить как…","Save as…"),"Ctrl+Shift+S",!isPlaying,() => PathDialog(FileAction.Save)),
            ("Файл",T("Импорт PNG / Aseprite","Import PNG / Aseprite"),"",!isPlaying,() => PathDialog(FileAction.Import)),
            ("Файл",T("Выход","Exit"),"",true,() => Request(ExitEditor)),
            ("Правка",T("Отменить","Undo"),"Ctrl+Z",!isPlaying && CanUndo,Undo),
            ("Правка",T("Вернуть","Redo"),"Ctrl+Y",!isPlaying && CanRedo,Redo),
            ("Правка",T("Повторить","Repeat"),"",!graphPanel && !isPlaying && history.CanRepeat,Repeat),
            ("Объект",T("Создать объект","Create object"),"",!isPlaying,() => CreateAt(ViewCenter)),
            ("Объект",T("Копировать","Copy"),"Ctrl+C",graphPanel ? marked.Count!=0 : selection.Count!=0,graphPanel ? CopyNodes : CopySelection),
            ("Объект",T("Вставить","Paste"),"Ctrl+V",!isPlaying && (graphPanel ? active!=null && nodeClipboard!=null : clipboard.Count!=0),graphPanel ? PasteNodes : Paste),
            ("Объект",T("Дублировать","Duplicate"),"Ctrl+D",graphPanel ? !isPlaying && marked.Count>0 : CanEdit,graphPanel ? DuplicateNode : Duplicate),
            ("Объект",T("Сгруппировать","Group"),"Ctrl+G",CanEdit && !graphPanel,() => NewGroup(true)),
            ("Объект",T("Удалить","Delete"),"Del",graphPanel ? !isPlaying && marked.Count>0 : CanChangeBranch,graphPanel ? DeleteNode : DeleteSelected),
            ("Объект",T("Показать","Focus"),"F",true,FocusScene),
            ("Окно",T("Развернуть сцену","Maximize scene"),"Shift+Space",true,() => maximized = !maximized),
            ("Окно",T("Сбросить раскладку","Reset layout"),"",true,ResetLayout),
            ("Окно",T("Показать консоль","Show console"),"",true,() => OpenDock(Dock.Console)),
            ("Справка",T("Управление","Controls"),"",true,() => help = true),
            ("Справка",english ? "Русский" : "English","",true,() => english = !english)
        };
        foreach (var group in entries.GroupBy(c => c.Category))
        {
            ImGui.SameLine();
            string title = !english ? group.Key : group.Key switch { "Файл" => "File", "Правка" => "Edit", "Объект" => "Object", "Окно" => "Window", _ => "Help" };
            Tab(title, false, () => ImGui.OpenPopup(group.Key));
            if (!ImGui.BeginPopup(group.Key)) continue;
            foreach (var entry in group)
                if (ImGui.MenuItem(entry.Name, entry.Keys, false, entry.Enabled)) entry.Run();
            ImGui.EndPopup();
        }
        if (viewportSize.X > 1070)
        {
            ImGui.SameLine(viewportSize.X * .47f);
            ImGui.TextUnformatted($"{(projectPath is null ? SceneName : Path.GetFileName(Root))}    /    DespaiR Editor");
        }
        if (viewportSize.X > 715)
        {
            ImGui.SameLine(viewportSize.X - 240);
            if (ImGui.Button(T("Найти команду     Ctrl+K", "Find command     Ctrl+K"), new(185, 26))) focusCommands = true;
            ImGui.SameLine();
            if (ImGui.Button(english ? "EN" : "RU")) english = !english;
        }
        if (focusCommands) { ImGui.OpenPopup("##commands"); commands = ""; }
        if (ImGui.BeginPopup("##commands"))
        {
            if (focusCommands) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth(315);
            ImGui.InputTextWithHint("##find", T("Команда", "Command"), ref commands, 100);
            foreach (var entry in entries.Where(e => e.Name.Contains(commands, StringComparison.OrdinalIgnoreCase)))
                if (ImGui.MenuItem(entry.Name, entry.Keys, false, entry.Enabled)) entry.Run();
            ImGui.EndPopup();
        }
        focusCommands = false;
        ImGui.End();
    }

    private void DrawToolbar()
    {
        PanelAt("##toolbar", new(0, 41), new(viewportSize.X, 46), Surface, false);
        ImGui.BeginDisabled(isPlaying);
        if (ActionButton(T("+ Создать", "+ Create"))) ImGui.OpenPopup("##create");
        if (ImGui.BeginPopup("##create"))
        {
            if (ImGui.MenuItem(T("Пустой объект", "Empty object"))) CreateAt(ViewCenter);
            if (ImGui.MenuItem(T("Объект из PNG", "Object from PNG"))) PathDialog(FileAction.Import);
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        if (Icon(Glyph.Save, T("Сохранить", "Save") + "  Ctrl+S")) Save();
        if (viewportSize.X > 635)
        {
            ImGui.SameLine();
            ImGui.BeginDisabled(!CanUndo);
            if (Icon(Glyph.Undo, T("Отменить", "Undo") + "  Ctrl+Z")) Undo();
            ImGui.EndDisabled();
            ImGui.SameLine();
            ImGui.BeginDisabled(!CanRedo);
            if (Icon(Glyph.Redo, T("Вернуть", "Redo") + "  Ctrl+Y")) Redo();
            ImGui.EndDisabled();
        }
        ImGui.EndDisabled();
        ImGui.SameLine(Math.Max(ImGui.GetCursorPosX(), viewportSize.X / 2 - 77));
        ImGui.BeginDisabled(isPlaying);
        ImGui.PushStyleColor(ImGuiCol.Text, Rgb(Green));
        if (Icon(Glyph.Play, "Play")) StartPlay();
        ImGui.PopStyleColor();
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(!isPlaying);
        if (Icon(Glyph.Pause, simulationClock?.IsPaused == true ? "Resume" : "Pause", simulationClock?.IsPaused == true) && simulationClock is { } clock)
        {
            if (clock.IsPaused) clock.Resume(); else clock.Pause();
            status = clock.IsPaused ? T("Пауза", "Paused") : T("Игра запущена", "Running");
        }
        ImGui.SameLine();
        if (Icon(Glyph.Step, "Step")) StepPlay();
        ImGui.SameLine();
        if (Icon(Glyph.Stop, "Stop")) StopPlay();
        ImGui.EndDisabled();
        if (viewportSize.X > 740)
        {
            ImGui.SameLine(viewportSize.X - 176);
            if (ActionButton(T("Раскладка", "Layout"))) ImGui.OpenPopup("##layout");
            if (ImGui.BeginPopup("##layout"))
            {
                if (ImGui.MenuItem(T("Стандартная", "Default"))) ResetLayout();
                if (ImGui.MenuItem(T("Только сцена", "Scene only"))) maximized = true;
                if (ImGui.MenuItem(T("Свернуть нижнюю панель", "Collapse bottom dock"))) collapsed = !collapsed;
                ImGui.EndPopup();
            }
            ImGui.SameLine();
            if (ActionButton("F", false, T("Показать выбранное", "Focus selection"))) FocusScene();
        }
        ImGui.End();
    }

    private void ResetLayout()
    {
        leftWidth = rightWidth = dockHeight = 0;
        maximized = collapsed = false;
    }

    private void OpenDock(Dock value)
    {
        dock = value;
        collapsed = maximized = false;
    }

    private void Repeat()
    {
        try { history.Repeat(); }
        catch (InvalidOperationException ex) { console = ex.Message; }
    }

    private string ToolName(EditorTool value) => value switch
    {
        EditorTool.Move => T("Сдвиг", "Move"),
        EditorTool.Rotate => T("Поворот", "Rotate"),
        EditorTool.Scale => T("Размер", "Scale"),
        EditorTool.Tiles => T("Плитки", "Tiles"),
        _ => T("Выбор", "Select")
    };

    private void DrawDocuments()
    {
        float width = viewMax.X - viewMin.X;
        PanelAt("##tabs", new(viewMin.X, 90), new(width, 37), Surface, false);
        ImGui.SetCursorPosY(4);
        Tab(T("Сцена", "Scene"), !graphPanel && !gameView, () => graphPanel = gameView = false);
        ImGui.SameLine();
        Tab(T("Игра", "Game"), gameView, () => { graphPanel = false; gameView = true; });
        ImGui.SameLine();
        Tab(graphPanel && active != null ? Path.GetFileName(active.File) + (active.Dirty ? " *" : "") : "DespaiR Graph", graphPanel, () => ShowGraph(selected is { } id ? scene.GraphPath(id) : null));
        if (width > 420)
        {
            ImGui.SameLine(Math.Max(300, width - ImGui.CalcTextSize(SceneName).X - 30));
            ImGui.TextUnformatted(SceneName + (dirty ? " *" : ""));
        }
        ImGui.End();
        PanelAt("##tools", new(viewMin.X, 127), new(width, 39), 0x24282D, false);
        ImGui.SetCursorPosY(5);
        if (graphPanel) GraphTools();
        else if (gameView && playingGraphs is { } controls)
        {
            if (ActionButton("Заново  R")) RestartPlay();
            if (controls.SecondsLeft is { } time)
            {
                ImGui.SameLine();
                ImGui.TextColored(Rgb(time < 5 ? Accent : Green), $"{time:0.0} с");
            }
            ImGui.SameLine();
            var hint = controls.HasKeyboard ? "WASD · Shift бег" : "";
            if (controls.HasTap) hint += (hint.Length == 0 ? "" : "    ·    ") + "ЛКМ / ПКМ к точке";
            if (controls.HasInteractions) hint += "    ·    E  Действие";
            ImGui.TextDisabled(hint);
        }
        else if (gameView) ImGui.TextDisabled(T("Предпросмотр игры", "Game preview"));
        else
        {
            ImGui.BeginDisabled(isPlaying);
            foreach (var value in Enum.GetValues<EditorTool>())
            {
                if (value != EditorTool.Selection) ImGui.SameLine();
                var label = ToolName(value) + "   " + "VWERT"[(int)value];
                if (Icon((Glyph)value, label, tool == value)) SetTool(value);
            }
            ImGui.EndDisabled();
            ImGui.SameLine();
            if (ActionButton(width < 510 ? "#" : T("Сетка", "Grid"), gridVisible, "G")) gridVisible = !gridVisible;
            ImGui.SameLine();
            if (ActionButton(width < 600 ? "S" : T("Привязка", "Snap"), snap, T("Привязка к сетке", "Snap to grid"))) snap = !snap;
            if (width > 605)
            {
                ImGui.SameLine(width - 133);
                ImGui.TextDisabled(scene.Orthogonal ? "2D" : "ISO");
            }
            ImGui.SameLine();
            if (ActionButton($"{camera.Zoom:P0}", false, T("Вернуть 100%", "Reset zoom"))) camera.ZoomAt(1, ViewCenter);
        }
        ImGui.End();
    }
}
