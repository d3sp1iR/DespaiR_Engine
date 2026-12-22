using System.Numerics;

namespace DespaiR.Core;

public record AnimationClip(int First, int Last, float Fps = 0)
{
    public int Frame(double seconds, int[] durations)
    {
        if (Fps > 0) return First + (int)(seconds * Fps % (Last - First + 1));
        double total = 0;
        for (int i = First; i <= Last; i++) total += durations[i];
        var ms = (seconds * 1000) % total;
        for (int i = First; i < Last; i++) if ((ms -= durations[i]) < 0) return i;
        return Last;
    }
}

public record SpriteAnimation(string[] Frames, int[] Durations, AnimationClip Idle, AnimationClip Walk, AnimationClip Run,
    bool FaceMovement = true, float RunThreshold = 6, Dictionary<string, AnimationClip>? Tags = null)
{
    internal void Validate()
    {
        if (Frames is not { Length: > 0 } || Durations == null || Frames.Length != Durations.Length || Durations.Any(t => t < 1) ||
            !float.IsFinite(RunThreshold) || RunThreshold <= 0) throw new ArgumentException("Проверьте кадры и длительности анимации.");
        foreach (var frame in Frames)
        {
            if (frame == null) throw new ArgumentException("Нет пути к кадру.");
            new SpriteAppearance(frame).Validate();
        }
        foreach (var clip in new[] { Idle, Walk, Run }.Concat(Tags?.Values.AsEnumerable() ?? []))
            if (clip == null || clip.First < 0 || clip.Last >= Frames.Length || clip.First > clip.Last || !float.IsFinite(clip.Fps) || clip.Fps < 0)
                throw new ArgumentException("Проверьте диапазон кадров.");
    }
}

public sealed class SpriteAnimator
{
    private readonly Dictionary<EntityId, (Vector2 Position, AnimationClip Clip, double Time, bool Flip)> states = [];
    public void Tick(Scene scene, double dt)
    {
        foreach (var id in scene.EntityIds)
        {
            if (scene.Appearance(id).Animation is not { } a) continue;
            var p = scene.GetPositionValue(id);
            if (!states.TryGetValue(id, out var last)) last = (p, a.Idle, 0, false);
            var delta = p - last.Position;
            var dx = scene.Orthogonal ? delta.X : delta.X - delta.Y;
            var speed = dt > 0 ? delta.Length() / dt : 0;
            var clip = speed < .001 ? a.Idle : speed >= a.RunThreshold ? a.Run : a.Walk;
            states[id] = (p, clip, clip == last.Clip ? last.Time + dt : 0, a.FaceMovement && (Math.Abs(dx) < .00001f ? last.Flip : dx < 0));
        }
    }

    public (string? Image, bool Flip) Frame(EntityId id, SpriteAppearance style)
    {
        if (style.Animation is not { } animation || !states.TryGetValue(id, out var state)) return (style.Image, false);
        return (animation.Frames[state.Clip.Frame(state.Time, animation.Durations)], state.Flip);
    }
}
