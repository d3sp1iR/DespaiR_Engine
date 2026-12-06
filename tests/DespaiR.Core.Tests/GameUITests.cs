using System.Numerics;
using DespaiR.Core;

namespace DespaiR.Core.Tests;

public sealed class GameUITests
{
    [Fact]
    public void LayoutHonorsAnchorAndNestedCoordinates()
    {
        var ui = new GameUI();
        var panel = new Panel { Position = new(10, 20), Size = new(100, 50), Anchor = new(1, 0) };
        var text = new Text { Position = new(5, 6), Size = new(20, 10) };
        ui.Canvas.Add(panel); panel.Add(text);
        ui.Canvas.Layout(new(640, 480));
        Assert.Equal(new Vector4(550, 20, 100, 50), panel.LayoutRect);
        Assert.Equal(new Vector4(555, 26, 20, 10), text.LayoutRect);
    }

    [Fact]
    public void ClickUsesTopmostEnabledVisibleButtonAndInvokesOnce()
    {
        var ui = new GameUI(); var panel = new Panel { Size = new(100, 100) }; ui.Canvas.Add(panel);
        var bottom = new Button("bottom") { Size = new(80, 80), Action = "bottom" };
        var top = new Button("top") { Size = new(40, 40), Action = "top" }; panel.Add(bottom); panel.Add(top);
        var invoked = ""; ui.RegisterAction("bottom", () => invoked += "b"); ui.RegisterAction("top", () => invoked += "t");
        ui.Canvas.Layout(new(100, 100));
        Assert.True(ui.HandlePointer(new(10, 10), false, true));
        Assert.Equal("t", invoked);
        top.Enabled = false;
        Assert.True(ui.HandlePointer(new(10, 10), false, true));
        Assert.Equal("tb", invoked);
    }

    [Fact]
    public void SerializationPreservesTreeAndButtonAction()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ui-{Guid.NewGuid():N}.json");
        try
        {
            var ui = new GameUI(); var button = new Button("Go") { Action = "go", Position = new(2, 3), Size = new(20, 10) }; ui.Canvas.Add(button);
            GameUISerializer.Save(ui, path); var loaded = GameUISerializer.Load(path);
            var loadedButton = Assert.IsType<Button>(loaded.Canvas.Children.Single());
            Assert.Equal("Go", loadedButton.Label); Assert.Equal("go", loadedButton.Action); Assert.Equal(new(2, 3), loadedButton.Position);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
