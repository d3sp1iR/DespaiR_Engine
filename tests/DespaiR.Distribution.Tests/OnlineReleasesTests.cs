using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using DespaiR.Distribution;
using Xunit;

namespace DespaiR.Distribution.Tests;

public sealed class OnlineReleasesTests
{
    [Fact]
    public async Task SignedReleaseIsListedAndDownloadsMatchingZip()
    {
        using var fixture = new TestRelease();
        using var client = fixture.Client();
        var release = Assert.Single(await client.ListAsync(CancellationToken.None));
        Assert.Equal("0.1.7", release.Version);
        using var output = new MemoryStream();
        await client.DownloadAsync(release, output, null, CancellationToken.None);
        Assert.Equal(fixture.Package, output.ToArray());
    }

    [Fact]
    public async Task ChangedManifestIsRejectedBeforePackageDownload()
    {
        using var fixture = new TestRelease();
        fixture.Manifest[fixture.Manifest.Length - 1] ^= 1;
        using var client = fixture.Client();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.ListAsync(CancellationToken.None));
        Assert.Equal(0, fixture.Downloads);
    }

    [Fact]
    public async Task ReleaseWithoutSignatureIsSkipped()
    {
        using var fixture = new TestRelease { OmitSignature = true };
        using var client = fixture.Client();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.ListAsync(CancellationToken.None));
        Assert.Equal(0, fixture.Downloads);
    }

    [Fact]
    public async Task CorruptDownloadIsRejectedAndCanBeRetried()
    {
        using var fixture = new TestRelease { CorruptPackage = true };
        using var client = fixture.Client();
        var release = Assert.Single(await client.ListAsync(CancellationToken.None));
        using var badOutput = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadAsync(release, badOutput, null, CancellationToken.None));
        fixture.CorruptPackage = false;
        using var goodOutput = new MemoryStream();
        await client.DownloadAsync(release, goodOutput, null, CancellationToken.None);
        Assert.Equal(fixture.Package, goodOutput.ToArray());
    }

    [Fact]
    public async Task DownloadCanBeCancelledAndRetried()
    {
        using var fixture = new TestRelease { PauseDownload = true };
        using var client = fixture.Client();
        var release = Assert.Single(await client.ListAsync(CancellationToken.None));
        using var cancelled = new CancellationTokenSource();
        using var output = new MemoryStream();
        var pending = client.DownloadAsync(release, output, null, cancelled.Token);
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(0, output.Length);
        fixture.PauseDownload = false;
        await client.DownloadAsync(release, output, null, CancellationToken.None);
        Assert.Equal(fixture.Package, output.ToArray());
    }

    private sealed class TestRelease : HttpMessageHandler
    {
        private readonly RSA signer = RSA.Create(2048);
        private const string Root = "https://github.com/" + OnlineReleases.Repository + "/releases/download/v0.1.7/";
        private readonly byte[] signature;
        public byte[] Package { get; } = [1, 2, 3];
        public byte[] Manifest { get; }
        public bool OmitSignature { get; init; }
        public bool CorruptPackage { get; set; }
        public bool PauseDownload { get; set; }
        public int Downloads { get; private set; }

        public TestRelease()
        {
            Manifest = JsonSerializer.SerializeToUtf8Bytes(new
            {
                schema = 1, version = "0.1.7", platform = "win-x64", package = OnlineReleases.PackageName,
                size = Package.Length, sha256 = Convert.ToHexString(SHA256.HashData(Package)), projectFormat = 1, notes = "Test"
            });
            signature = signer.SignData(Manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }

        public OnlineReleases Client() => new(this, signer.ExportSubjectPublicKeyInfoPem());

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "api.github.com")
            {
                var files = new[] { OnlineReleases.ManifestName, OnlineReleases.PackageName, OnlineReleases.SignatureName }
                    .Where(name => !OmitSignature || name != OnlineReleases.SignatureName);
                var catalog = new[]
                {
                    new { tag_name = "v0.2.0-m1-demo", assets = Array.Empty<object>() },
                    new { tag_name = "v0.1.7", assets = files.Select(name => (object)new { name, browser_download_url = Root + name }).ToArray() }
                };
                return Content(JsonSerializer.SerializeToUtf8Bytes(catalog));
            }
            if (uri.AbsoluteUri == Root + OnlineReleases.ManifestName) return Content(Manifest);
            if (uri.AbsoluteUri == Root + OnlineReleases.SignatureName) return Content(signature);
            if (uri.AbsoluteUri == Root + OnlineReleases.PackageName)
            {
                Downloads++;
                if (PauseDownload) await Task.Delay(Timeout.Infinite, token);
                return Content(CorruptPackage ? [3, 2, 1] : Package);
            }
            throw new InvalidOperationException("Unexpected request: " + uri);
        }

        private static HttpResponseMessage Content(byte[] bytes) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };

        protected override void Dispose(bool disposing)
        {
            if (disposing) signer.Dispose();
            base.Dispose(disposing);
        }
    }
}
