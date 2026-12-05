namespace DespaiR.Core;

public readonly record struct RenderItem<T>(T Value, float FootWorldY, long StableId);

public static class DepthSorter
{
    public static IEnumerable<RenderItem<T>> Sort<T>(IEnumerable<RenderItem<T>> items) =>
        items.OrderBy(item => item.FootWorldY).ThenBy(item => item.StableId);
}
