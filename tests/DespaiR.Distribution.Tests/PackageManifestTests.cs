using System.Text;
using DespaiR.Distribution;

namespace DespaiR.Distribution.Tests;

public sealed class PackageManifestTests
{
    [Fact]
    public void WritesAndReadsManifestAtomically()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var manifest = new PackageManifest
            {
                Product = "editor", Build = "123", Version = "1.2.3", Os = "linux",
                Architecture = "x64", Entrypoint = "bin/editor",
                Components = [new PackageComponent { Path = "bin/editor", Size = 3, Sha256 = new string('a', 64) }]
            };
            var path = Path.Combine(directory.FullName, "package.json");
            manifest.Write(path);
            var loaded = PackageManifest.Read(path);
            Assert.Equal(manifest.Product, loaded.Product);
            Assert.Equal(manifest.Components[0].Sha256, loaded.Components[0].Sha256);
        }
        finally { directory.Delete(true); }
    }

    [Fact]
    public void ComputesSha256AsLowercaseHex()
    {
        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "file");
            File.WriteAllBytes(path, Encoding.UTF8.GetBytes("abc"));
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", PackageManifest.ComputeSha256(path));
        }
        finally { directory.Delete(true); }
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("/absolute")]
    [InlineData("dir/../../outside")]
    [InlineData("dir//file")]
    public void RejectsUnsafePaths(string path)
    {
        var manifest = new PackageManifest { Product = "p", Build = "b", Version = "v", Os = "o", Architecture = "a", Entrypoint = path };
        Assert.Throws<InvalidDataException>(() => manifest.Validate());
    }

    [Fact]
    public void RejectsInvalidComponentHash()
    {
        var manifest = new PackageManifest { Product = "p", Build = "b", Version = "v", Os = "o", Architecture = "a", Entrypoint = "app", Components = [new() { Path = "app", Sha256 = "bad" }] };
        Assert.Throws<InvalidDataException>(() => manifest.Validate());
    }
}
