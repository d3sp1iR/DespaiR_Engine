using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DespaiR.Distribution;

public sealed class PackageManifest
{
    public string Product { get; set; } = string.Empty;
    public string Build { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Os { get; set; } = string.Empty;
    public string Architecture { get; set; } = string.Empty;
    public string Entrypoint { get; set; } = string.Empty;
    public List<PackageComponent> Components { get; set; } = [];

    public void Validate()
    {
        Require(Product, nameof(Product));
        Require(Build, nameof(Build));
        Require(Version, nameof(Version));
        Require(Os, nameof(Os));
        Require(Architecture, nameof(Architecture));
        ValidateRelativePath(Entrypoint, nameof(Entrypoint));

        if (Components is null)
            throw new InvalidDataException("Components cannot be null.");

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var component in Components)
        {
            if (component is null)
                throw new InvalidDataException("Components cannot contain null entries.");
            ValidateRelativePath(component.Path, "component path");
            if (!paths.Add(component.Path.Replace('\\', '/')))
                throw new InvalidDataException($"Duplicate component path: {component.Path}");
            if (component.Size < 0)
                throw new InvalidDataException($"Component size cannot be negative: {component.Path}");
            if (!IsSha256(component.Sha256))
                throw new InvalidDataException($"Invalid SHA-256 hash: {component.Path}");
        }
    }

    public static PackageManifest Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var manifest = JsonSerializer.Deserialize<PackageManifest>(File.ReadAllText(path), JsonOptions)
            ?? throw new InvalidDataException("Manifest JSON is empty.");
        manifest.Validate();
        return manifest;
    }

    public void Write(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Validate();
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        Directory.CreateDirectory(directory!);
        var temporary = Path.Combine(directory!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public static string ComputeSha256(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    private static void Require(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new InvalidDataException($"{name} is required.");
    }

    public static void ValidateRelativePath(string value, string name = "path")
    {
        if (string.IsNullOrWhiteSpace(value) || Path.IsPathRooted(value) || value.Contains('\0'))
            throw new InvalidDataException($"{name} must be a relative path: {value}");
        var normalized = value.Replace('\\', '/');
        if (normalized.StartsWith('/') || normalized.Split('/').Any(part => part is ".." or ""))
            throw new InvalidDataException($"{name} escapes its package directory: {value}");
        if (Path.GetInvalidPathChars().Any(value.Contains))
            throw new InvalidDataException($"{name} contains invalid characters: {value}");
    }

    private static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };
}

public sealed class PackageComponent
{
    public string Path { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}
