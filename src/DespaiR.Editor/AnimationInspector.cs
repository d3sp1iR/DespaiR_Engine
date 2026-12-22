using DespaiR.Core;
using ImGuiNET;
using V = System.Numerics.Vector2;

namespace DespaiR.Editor;

internal sealed partial class EditorGame
{
    private EntityId? animationOwner;
    private SpriteAnimation? draft;
    private int previewState;
    private bool showColliders;

    private void DrawCollider(ImDrawListPtr draw, V position, Collider2D c)
    {
        var center = position + c.Offset;
        var color = Ink(c.Trigger ? 0xF5C071 : 0x86FCD5);
        if (c.Shape == ColliderShape.Box)
        {
            var x = new V(c.Width / 2, 0);
            var y = new V(0, c.Height / 2);
            draw.AddQuad(Screen(center - x - y), Screen(center + x - y), Screen(center + x + y), Screen(center - x + y), color, 2);
        }
        else
        {
            V Point(int i) => Screen(center + c.Radius * new V(MathF.Cos(i * MathF.PI / 16), MathF.Sin(i * MathF.PI / 16)));
            for (int i = 0; i < 32; i++) draw.AddLine(Point(i), Point(i + 1), color, 2);
        }
    }

    private void ColliderInspector(EntityId id, SpriteAppearance sprite, Collider2D collider)
    {
        void Edit(Collider2D value) => history.SetAppearance(id, sprite with { Collider = value });
        bool enabled = collider.Enabled, trigger = collider.Trigger;
        if (ImGui.Checkbox("Включён", ref enabled)) Edit(collider with { Enabled = enabled });
        ImGui.SameLine();
        if (ImGui.Checkbox("Триггер", ref trigger)) Edit(collider with { Trigger = trigger });
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Пропускает объекты и вызывает событие «Вход в триггер».");
        int shape = (int)collider.Shape;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.Combo("##shape", ref shape, ["Прямоугольник", "Круг"], 2)) Edit(collider with { Shape = (ColliderShape)shape });
        if (collider.Shape == ColliderShape.Circle) Numeric("Радиус", collider.Radius, .01f, v => Edit(collider with { Radius = Math.Max(.01f, v) }));
        else
        {
            Numeric("Ширина", collider.Width, .02f, v => Edit(collider with { Width = Math.Max(.02f, v) }));
            Numeric("Высота", collider.Height, .02f, v => Edit(collider with { Height = Math.Max(.02f, v) }));
        }
        Numeric("Сдвиг X", collider.OffsetX, .01f, v => Edit(collider with { OffsetX = v }));
        Numeric("Сдвиг Y", collider.OffsetY, .01f, v => Edit(collider with { OffsetY = v }));
        int layer = collider.Layer;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.SliderInt("##layer", ref layer, 0, 7, "Слой коллизий  %d")) Edit(collider with { Layer = Math.Clamp(layer, 0, 7) });
        ImGui.TextDisabled("Контакт со слоями");
        for (int i = 0; i < 8; i++)
        {
            if (i != 0) ImGui.SameLine(0, 3);
            if (ActionButton(i + "##mask", (collider.Mask & (1 << i)) != 0, null, 23)) Edit(collider with { Mask = collider.Mask ^ (1 << i) });
        }
        ImGui.Checkbox("Все контуры", ref showColliders);
        if (ActionButton("Сброс##collider")) Edit(new());
        ImGui.SameLine();
        if (ActionButton("Убрать##collider")) history.SetAppearance(id, sprite with { Collider = null });
    }

    private void StartAnimationEditor(EntityId id)
    {
        var sprite = scene.Appearance(id);
        if (sprite.Image == null) return;
        animationOwner = id;
        previewState = 0;
        draft = sprite.Animation ?? new([sprite.Image], [120], new(0, 0), new(0, 0), new(0, 0));
    }

    private void AnimationWindow()
    {
        if (animationOwner is not { } id || !scene.Exists(id) || isPlaying || draft == null) { animationOwner = null; return; }
        var a = draft;
        bool visible = true;
        ImGui.SetNextWindowPos(new(45, 100), ImGuiCond.FirstUseEver);
        ImGui.SetNextWindowSize(new(535, 550), ImGuiCond.FirstUseEver);
        if (ImGui.Begin("Анимации  /  " + scene.GetName(id) + "###animations", ref visible, ImGuiWindowFlags.NoCollapse))
        {
            var clip = previewState == 0 ? a.Idle : previewState == 1 ? a.Walk : a.Run;
            var frameIndex = clip.Frame(ImGui.GetTime(), a.Durations);
            if (Texture(a.Frames[frameIndex]) is { } t)
            {
                var size = t.Size * (92 / Math.Max(t.Size.X, t.Size.Y));
                ImGui.Image(t.Id, size);
                ImGui.SameLine();
            }
            ImGui.BeginGroup();
            ImGui.TextUnformatted($"Кадр {frameIndex + 1} из {a.Frames.Length}");
            ImGui.TextDisabled("Частота 0 сохраняет время кадров");
            bool flip = a.FaceMovement;
            if (ImGui.Checkbox("Разворот по движению", ref flip)) a = a with { FaceMovement = flip };
            float threshold = a.RunThreshold;
            ImGui.SetNextItemWidth(140);
            if (ImGui.DragFloat("Порог бега", ref threshold, .1f, .1f, 100, "%.1f")) a = a with { RunThreshold = Math.Clamp(threshold, .1f, 100) };
            ImGui.EndGroup();
            ImGui.SeparatorText("Клипы   /   начало, конец, кадров в секунду");
            AnimationClip Row(int index, string name, AnimationClip range)
            {
                ImGui.PushID(index);
                if (ActionButton(name, previewState == index, "Просмотреть", 98)) previewState = index;
                int first = range.First + 1, last = range.Last + 1;
                float fps = range.Fps;
                ImGui.SameLine(); ImGui.SetNextItemWidth(75);
                ImGui.DragInt("##start", ref first, .12f, 1, a.Frames.Length);
                first = Math.Clamp(first, 1, a.Frames.Length);
                ImGui.SameLine(); ImGui.SetNextItemWidth(75);
                ImGui.DragInt("##end", ref last, .12f, 1, a.Frames.Length);
                last = Math.Clamp(last, first, a.Frames.Length);
                ImGui.SameLine(); ImGui.SetNextItemWidth(76);
                ImGui.DragFloat("##fps", ref fps, .1f, 0, 120, "%.1f");
                range = new(first - 1, last - 1, Math.Clamp(fps, 0, 120));
                if (a.Tags is { Count: > 0 })
                {
                    ImGui.SameLine(); ImGui.SetNextItemWidth(-1);
                    if (ImGui.BeginCombo("##tag", "Тег"))
                    {
                        foreach (var tag in a.Tags) if (ImGui.Selectable(tag.Key)) range = tag.Value;
                        ImGui.EndCombo();
                    }
                }
                ImGui.PopID();
                return range;
            }
            a = a with { Idle = Row(0, "Покой", a.Idle), Walk = Row(1, "Ходьба", a.Walk), Run = Row(2, "Бег", a.Run) };
            ImGui.SeparatorText("Кадры");
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##append", "+ Добавить кадр из ресурсов"))
            {
                foreach (var path in assets)
                    if (ImGui.Selectable(path)) a = a with { Frames = [.. a.Frames, path], Durations = [.. a.Durations, 120] };
                ImGui.EndCombo();
            }
            ImGui.BeginChild("##frames", new(0, Math.Max(60, ImGui.GetContentRegionAvail().Y - 48)));
            for (int i = 0; i < a.Frames.Length; i++)
            {
                ImGui.PushID(i);
                int ms = a.Durations[i];
                ImGui.SetNextItemWidth(105);
                if (ImGui.DragInt("##ms", ref ms, 1, 1, 60000, "%d мс"))
                {
                    var times = a.Durations.ToArray(); times[i] = Math.Clamp(ms, 1, 60000);
                    a = a with { Durations = times };
                }
                ImGui.SameLine();
                ImGui.TextColored(Rgb(i == frameIndex ? Green : Light), $"{i + 1}    {Path.GetFileName(a.Frames[i])}");
                ImGui.PopID();
            }
            ImGui.EndChild();
            draft = a;
            if (ActionButton("Применить", true))
            {
                history.SetAppearance(id, scene.Appearance(id) with { Animation = a, Image = a.Frames[a.Idle.First] });
                visible = false;
            }
            ImGui.SameLine();
            if (ActionButton("Отмена")) visible = false;
        }
        ImGui.End();
        if (!visible) animationOwner = null;
    }
}
