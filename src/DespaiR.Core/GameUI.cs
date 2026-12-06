using System.Numerics;

namespace DespaiR.Core;

/// <summary>A small graphics-independent retained-mode UI model.</summary>
public abstract class UiElement
{
    private readonly List<UiElement> children = [];

    protected UiElement(string name = "") => Name = name;
    public string Name { get; set; }
    public Vector2 Position { get; set; }
    public Vector2 Size { get; set; }
    public Vector2 Anchor { get; set; }
    public bool Visible { get; set; } = true;
    public bool Enabled { get; set; } = true;
    public UiElement? Parent { get; private set; }
    public IReadOnlyList<UiElement> Children => children;
    public Vector4 LayoutRect { get; protected internal set; }

    public void Add(UiElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (child.Parent is not null) child.Parent.Remove(child);
        child.Parent = this;
        children.Add(child);
    }

    public bool Remove(UiElement child)
    {
        if (!children.Remove(child)) return false;
        child.Parent = null;
        return true;
    }

    internal void Arrange(Vector2 parentPosition, Vector2 parentSize)
    {
        var location = parentPosition + Position + (parentSize - Size) * Anchor;
        LayoutRect = new Vector4(location.X, location.Y, Size.X, Size.Y);
        foreach (var child in children) child.Arrange(location, Size);
    }

    internal UiElement? HitTest(Vector2 point)
    {
        if (!Visible || !Enabled || !Contains(point)) return null;
        for (var i = children.Count - 1; i >= 0; i--)
        {
            var hit = children[i].HitTest(point);
            if (hit is not null) return hit;
        }
        return this;
    }

    private bool Contains(Vector2 point) => point.X >= LayoutRect.X && point.Y >= LayoutRect.Y && point.X <= LayoutRect.X + LayoutRect.Z && point.Y <= LayoutRect.Y + LayoutRect.W;
}

public sealed class Canvas : UiElement
{
    public Canvas(string name = "Canvas") : base(name) { }
    public Vector2 ViewportSize { get; private set; }
    public void Layout(Vector2 viewportSize)
    {
        if (viewportSize.X < 0 || viewportSize.Y < 0) throw new ArgumentOutOfRangeException(nameof(viewportSize));
        ViewportSize = viewportSize;
        Size = viewportSize;
        Position = Vector2.Zero;
        Anchor = Vector2.Zero;
        LayoutRect = new Vector4(0, 0, viewportSize.X, viewportSize.Y);
        foreach (var child in Children) child.Arrange(Vector2.Zero, viewportSize);
    }
    public new UiElement? HitTest(Vector2 point) => base.HitTest(point);
    public Button? HitTestButton(Vector2 point) => HitTest(point) as Button;
}

public sealed class Panel : UiElement
{
    public Panel(string name = "Panel") : base(name) { }
}

public sealed class Text : UiElement
{
    public Text(string value = "", string name = "Text") : base(name) => Value = value;
    public string Value { get; set; }
}

public sealed class Button : UiElement
{
    public Button(string label = "", string name = "Button") : base(name) => Label = label;
    public string Label { get; set; }
    public string? Action { get; set; }
    public bool IsHovered { get; private set; }
    public bool IsPressed { get; private set; }

    public void UpdatePointer(Vector2 point, bool pressed)
    {
        IsHovered = Visible && Enabled && LayoutRect.X <= point.X && point.X <= LayoutRect.X + LayoutRect.Z && LayoutRect.Y <= point.Y && point.Y <= LayoutRect.Y + LayoutRect.W;
        IsPressed = IsHovered && pressed;
    }
}

public sealed class GameUI
{
    private readonly Dictionary<string, Action> actions = new(StringComparer.Ordinal);
    public Canvas Canvas { get; } = new();

    public void RegisterAction(string name, Action action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(action);
        actions[name] = action;
    }

    public bool Invoke(Button button)
    {
        ArgumentNullException.ThrowIfNull(button);
        if (!button.Visible || !button.Enabled || button.Action is null || !actions.TryGetValue(button.Action, out var action)) return false;
        action();
        return true;
    }

    /// <summary>Updates pointer state and invokes at most one topmost button on a click.</summary>
    public bool HandlePointer(Vector2 point, bool pressed, bool clicked)
    {
        var button = Canvas.HitTestButton(point);
        foreach (var element in Buttons(Canvas)) element.UpdatePointer(point, pressed);
        return clicked && button is not null && Invoke(button);
    }

    private static IEnumerable<Button> Buttons(UiElement root)
    {
        if (root is Button button) yield return button;
        foreach (var child in root.Children) foreach (var nested in Buttons(child)) yield return nested;
    }
}
