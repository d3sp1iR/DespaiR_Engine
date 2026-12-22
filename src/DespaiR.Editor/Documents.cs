using DespaiR.Core;
using ImGuiNET;
using Microsoft.Xna.Framework.Graphics;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private enum FileAction { Open, Save, Import, Graph }
    private FileAction fileAction;
    private EntityId? importTarget;
    private bool openPath, help, confirm, overwrite;
    private string pathError = "";
    private Action? pending;
    private readonly List<string> dropped = [], assets = [];
    private string? assetDrag;
    private sealed record SpriteTexture(IntPtr Id, V Size);
    private readonly Dictionary<string, SpriteTexture?> cache = [];

    private void ScanAssets()
    {
        foreach (var t in cache.Values) if (t != null) ui.Release(t.Id);
        cache.Clear();
        assets.Clear();
        var folder = Path.Combine(Root, "Assets");
        try
        {
            if (Directory.Exists(folder))
                assets.AddRange(Directory.EnumerateFiles(folder, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint })
                    .Where(IsPng).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order());
        }
        catch (Exception ex) { console = ex.Message; }
    }

    private static bool IsPng(string file) => file.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
    private SpriteTexture? Texture(string? relative)
    {
        if (relative == null) return null;
        if (cache.TryGetValue(relative, out var existing)) return existing;
        try
        {
            using var stream = File.OpenRead(relative.StartsWith("@factory/") ? Path.Combine(Factory, Path.GetFileName(relative)) : Path.Combine(Root, relative));
            var texture = Texture2D.FromStream(GraphicsDevice, stream);
            return cache[relative] = new(ui.Register(texture), new(texture.Width, texture.Height));
        }
        catch (Exception ex) { console = ex.Message; return cache[relative] = null; }
    }

    private void Import(string path, V location, EntityId? target)
    {
        if (!CanImport(path)) throw new InvalidDataException("Выберите PNG, .ase или .aseprite");
        if (!IsPng(path)) { ImportAnimation(path, location, target); return; }
        var dir = Path.Combine(Root, "Assets");
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, Path.GetFileName(path));
        if (!string.Equals(path, dest, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            for (int i = 2; File.Exists(dest); i++) dest = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(path)}_{i}.png");
            File.Copy(path, dest);
        }
        var relative = Path.GetRelativePath(Root, dest).Replace('\\', '/');
        if (cache.GetValueOrDefault(relative) == null) cache.Remove(relative);
        if (Texture(relative) == null) throw new InvalidDataException(console);
        if (!assets.Contains(relative)) assets.Add(relative);
        if (target is { } id) history.SetAppearance(id, scene.Appearance(id) with { Image = relative, Scale = FitScale(relative), Animation = ReadAnimation(relative) });
        else CreateAt(location, relative);
        OpenDock(Dock.Resources);
        console = relative;
    }

    private void DrawAssets()
    {
        if (ActionButton(T("+ PNG / Aseprite", "+ PNG / Aseprite"))) PathDialog(FileAction.Import);
        ImGui.SameLine();
        if (ActionButton(T("Обновить", "Refresh"))) ScanAssets();
        ImGui.SameLine();
        ImGui.TextDisabled(assets.Count == 0 ? T("Перетащите PNG в сцену", "Drop a PNG onto the scene") : $"Assets   /   {assets.Count}");
        foreach (var path in assets)
        {
            var p = ImGui.GetCursorScreenPos();
            ImGui.PushID(path);
            ImGui.InvisibleButton("##preview", new(116, 57));
            bool hot = ImGui.IsItemHovered();
            if (ImGui.IsItemClicked()) assetDrag = path;
            if (hot && ImGui.IsMouseDoubleClicked(0)) { assetDrag = null; CreateAt(ViewCenter, path); }
            if (hot) ImGui.SetTooltip(path);
            var d = ImGui.GetWindowDrawList();
            d.AddRectFilled(p, p + new V(116, 57), Ink(hot ? Edge : Field), 4);
            if (ImGui.IsItemVisible() && Texture(path) is { } t)
            {
                var h = t.Size * (18 / Math.Max(t.Size.X, t.Size.Y));
                var center = p + new V(58, 20);
                d.AddImage(t.Id, center - h, center + h);
            }
            d.PushClipRect(p, p + new V(115, 57), true);
            d.AddText(p + new V(5, 39), Ink(Light), Path.GetFileName(path));
            d.PopClipRect();
            ImGui.PopID();
            if (path != assets[^1] && viewMax.X > ImGui.GetItemRectMax().X + 138) ImGui.SameLine();
        }
        if (assetDrag != null) ImGui.SetTooltip(assetDrag);
    }

    private void CopyLooseAssets(string newFolder)
    {
        foreach (var path in scene.EntityIds.Select(id => scene.Appearance(id).Image).Concat(scene.EntityIds.SelectMany(id => scene.Appearance(id).Animation?.Frames ?? [])).Concat(scene.EntityIds.Select(scene.GraphPath)).OfType<string>().Distinct())
        {
            var src = Path.Combine(Root, path);
            if (tabs.ContainsKey(src)) continue;
            var dst = Path.Combine(newFolder, path);
            if (!File.Exists(src)) throw new FileNotFoundException(src);
            if (File.Exists(dst) && File.ReadAllBytes(src).SequenceEqual(File.ReadAllBytes(dst))) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            File.Copy(src, dst);
        }
    }

    private void NewDocument() => ReplaceScene(new Scene { Orthogonal = scene.Orthogonal }, null);
    private void Request(Action next)
    {
        if (isPlaying) StopPlay();
        if (!dirty) { next(); return; }
        pending = next;
        confirm = true;
    }

    private void Continue()
    {
        var next = pending;
        pending = null;
        next?.Invoke();
    }

    private string folder = "";
    private string[] files = [];
    private void Browse(string dir)
    {
        try
        {
            var next = Directory.EnumerateFileSystemEntries(dir).Where(f => Directory.Exists(f) || (fileAction switch
            {
                FileAction.Import => CanImport(f),
                FileAction.Graph => f.EndsWith(".drgraph", StringComparison.OrdinalIgnoreCase),
                _ => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            })).OrderByDescending(Directory.Exists).ThenBy(f => f).ToArray();
            files = next;
            folder = dir;
            saveAsName = Path.Combine(dir, fileAction == FileAction.Save ? Path.GetFileName(saveAsName) : "");
            pathError = "";
            overwrite = false;
        }
        catch (Exception ex) { pathError = ex.Message; }
    }

    private void Browser()
    {
        if (ImGui.Button("..")) Browse(Path.GetDirectoryName(folder) ?? folder);
        ImGui.SameLine();
        if (ImGui.Button(T("Проект", "Project"))) Browse(Root);
        ImGui.SameLine();
        if (ImGui.Button(T("Домой", "Home"))) Browse(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        ImGui.SameLine();
        if (ImGui.Button(T("Диски", "Drives"))) ImGui.OpenPopup("##disks");
        if (ImGui.BeginPopup("##disks"))
        {
            foreach (var drive in Directory.GetLogicalDrives())
                if (ImGui.MenuItem(drive)) Browse(drive);
            ImGui.EndPopup();
        }
        ImGui.BeginChild("##browser", new(Math.Min(580, viewportSize.X - 70), Math.Min(230, viewportSize.Y * .32f)), ImGuiChildFlags.Borders);
        foreach (var file in files)
        {
            bool directory = Directory.Exists(file);
            if (!ImGui.Selectable((directory ? "+  " : "    ") + Path.GetFileName(file), file == saveAsName)) continue;
            if (directory) Browse(file);
            else { saveAsName = file; overwrite = false; pathError = ""; }
            break;
        }
        ImGui.EndChild();
    }

    private void PathDialog(FileAction action, EntityId? target = null)
    {
        importTarget = target;
        fileAction = action;
        openPath = true;
        files = [];
        overwrite = false;
        pathError = "";
        saveAsName = action switch
        {
            FileAction.Save => scenePath ?? Path.Combine(Root, "scene.scene.json"),
            FileAction.Graph => active?.File ?? Path.Combine(Root, "editor.drgraph"),
            FileAction.Open => scenePath ?? Root + Path.DirectorySeparatorChar,
            _ => Root + Path.DirectorySeparatorChar
        };
        var original = saveAsName;
        Browse(Path.GetDirectoryName(original) ?? Root);
        saveAsName = original;
    }

    private bool SubmitPath()
    {
        try
        {
            var file = Path.GetFullPath(saveAsName.Trim().Trim('"'), Root);
            if (Directory.Exists(file)) { Browse(file); return false; }
            switch (fileAction)
            {
                case FileAction.Import: Import(file, ViewCenter, importTarget); break;
                case FileAction.Graph:
                    LoadGraph(file);
                    break;
                case FileAction.Open: ReplaceScene(SceneSerializer.Load(file), file); break;
                case FileAction.Save:
                    if (!file.EndsWith(".scene.json", StringComparison.OrdinalIgnoreCase)) file += ".scene.json";
                    if (File.Exists(file) && !overwrite) { overwrite = true; pathError = T("Файл существует. Перезаписать?", "File exists. Overwrite?"); return false; }
                    if (!SaveAs(file)) { pathError = console; return false; }
                    break;
            }
            return true;
        }
        catch (Exception ex) { pathError = console = ex.Message; return false; }
    }

    private void DrawDialogs()
    {
        if (closeRequested) { closeRequested = false; Request(ExitEditor); }
        if (saveAsPopup) { saveAsPopup = false; PathDialog(FileAction.Save); }
        if (!isPlaying && !ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopup))
            foreach (var file in dropped)
                try { Import(Path.GetFullPath(file), InScene(pointer) ? pointer : ViewCenter, null); }
                catch (Exception ex) { console = ex.Message; }
        dropped.Clear();

        const ImGuiWindowFlags flags = ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoSavedSettings;
        string changes = T("Сохранить изменения?", "Save changes?");
        if (confirm) { confirm = false; ImGui.OpenPopup(changes); }
        if (ImGui.BeginPopupModal(changes, flags))
        {
            ImGui.TextUnformatted(SceneName + (GraphDirty ? " + DespaiR Graph" : ""));
            if (ActionButton(T("Сохранить", "Save"), true))
            {
                if (Save()) { ImGui.CloseCurrentPopup(); Continue(); }
                else if (saveAsPopup) ImGui.CloseCurrentPopup();
            }
            ImGui.SameLine();
            if (ActionButton(T("Без сохранения", "Discard"))) { ImGui.CloseCurrentPopup(); Continue(); }
            ImGui.SameLine();
            if (ActionButton(T("Отмена", "Cancel"))) { pending = null; ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
        string title = fileAction switch
        {
            FileAction.Save => T("Сохранить как", "Save as"),
            FileAction.Import => T("Импорт PNG", "Import PNG"),
            FileAction.Graph => "DespaiR Graph",
            _ => T("Открыть сцену", "Open scene")
        };
        if (openPath) { ImGui.OpenPopup(title); openPath = false; }
        if (ImGui.BeginPopupModal(title, flags))
        {
            if (ImGui.IsWindowAppearing()) ImGui.SetKeyboardFocusHere();
            ImGui.SetNextItemWidth(Math.Min(580, viewportSize.X - 70));
            string before = saveAsName;
            bool enter = ImGui.InputText("##file", ref saveAsName, 2048, ImGuiInputTextFlags.EnterReturnsTrue | ImGuiInputTextFlags.AutoSelectAll);
            if (saveAsName != before) { overwrite = false; pathError = ""; }
            Browser();
            if (pathError != "") ImGui.TextUnformatted(pathError);
            if ((ActionButton(overwrite ? T("Перезаписать", "Overwrite") : title, true) || enter) && SubmitPath())
            {
                ImGui.CloseCurrentPopup();
                Continue();
            }
            ImGui.SameLine();
            if (ActionButton(T("Отмена", "Cancel")) || ImGui.IsKeyPressed(ImGuiKey.Escape)) { pending = null; ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
        var controls = T("Управление", "Controls");
        if (help) { ImGui.OpenPopup(controls); help = false; }
        if (ImGui.BeginPopupModal(controls, flags))
        {
            ImGui.TextUnformatted(T("V   Выбор     W   Сдвиг     E   Поворот     R   Масштаб     T   Плитки\nF   Показать выбранное     G   Сетка     F2   Имя\nCtrl + клик   Выделение группы     Колесо   Масштаб\nСредняя кнопка или пробел + ЛКМ   Камера\nCtrl + K   Команды     Shift + пробел   Развернуть сцену",
                "V   Select     W   Move     E   Rotate     R   Scale     T   Tiles\nF   Focus     G   Grid     F2   Rename\nCtrl + click   Multi-select     Wheel   Zoom\nMiddle mouse or Space + drag   Pan\nCtrl + K   Commands     Shift + Space   Maximize"));
            if (ActionButton("OK", true)) ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
        }
    }
}
