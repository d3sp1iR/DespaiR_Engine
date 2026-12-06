namespace DespaiR.Installer;

public enum InstallerComponent
{
    Hub,
    Editor,
    Runtime,
    Sample,
    Symbols
}

public sealed record ComponentSelection(bool Hub = true, bool Editor = true, bool Runtime = true, bool Sample = false, bool Symbols = false)
{
    public bool Includes(InstallerComponent component) => component switch
    {
        InstallerComponent.Hub => Hub,
        InstallerComponent.Editor => Editor,
        InstallerComponent.Runtime => Runtime,
        InstallerComponent.Sample => Sample,
        InstallerComponent.Symbols => Symbols,
        _ => false
    };
}

public sealed record InstallManifest(
    string Version,
    string Platform,
    IReadOnlyList<string> Components,
    IReadOnlyList<string> Files,
    string? PackageSha256 = null)
{
    public static InstallManifest Merge(InstallManifest? existing, InstallManifest current)
    {
        if (existing is null) return current;
        var files = existing.Files.Concat(current.Files).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
        var components = existing.Components.Concat(current.Components).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToArray();
        return current with { Components = components, Files = files };
    }
}
