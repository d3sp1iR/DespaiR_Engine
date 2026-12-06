using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DespaiR.Distribution;

public sealed record OnlineRelease(string Version, long Size, string Sha256, int ProjectFormat, string Notes, Uri Download)
{
    public override string ToString() => $"DespaiR Engine {Version} · {Size / 1048576d:N1} МБ";
}

public sealed class OnlineReleases : IDisposable
{
    public const string Repository = "d3sp1iR/DespaiR_Engine";
    public const string PackageName = "DespaiR-Engine-win-x64.zip";
    public const string ManifestName = "despair-release-win-x64.json";
    public const string SignatureName = ManifestName + ".sig";
    private const long MaximumPackageSize = 2L * 1024 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient client;
    private readonly RSA trust = RSA.Create();

    public OnlineReleases(HttpMessageHandler? handler = null, string? publicKey = null)
    {
        if (publicKey is null)
        {
            using var stream = typeof(OnlineReleases).Assembly.GetManifestResourceStream("DespaiR.UpdatePublicKey");
            if (stream is null) throw new InvalidOperationException("В эту сборку Setup не встроен ключ проверки сетевых выпусков. Выберите локальный ZIP.");
            using var reader = new StreamReader(stream);
            publicKey = reader.ReadToEnd();
        }

        trust.ImportFromPem(publicKey);
        client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.Timeout = TimeSpan.FromMinutes(2);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DespaiR-Setup/2.1");
    }

    public async Task<IReadOnlyList<OnlineRelease>> ListAsync(CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repository}/releases?per_page=30");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var body = await ReadLimitedAsync(response, 4 * 1024 * 1024, token).ConfigureAwait(false);
        var releases = JsonSerializer.Deserialize<GitHubRelease[]>(body, Json) ?? [];
        var results = new List<OnlineRelease>();
        foreach (var release in releases.Where(r => !r.Draft && !r.Prerelease && r.Tag is not null))
        {
            if (release.Assets is null || !TryAsset(release, ManifestName, out var manifest) ||
                !TryAsset(release, SignatureName, out var signature) || !TryAsset(release, PackageName, out var package)) continue;
            var bytes = await FetchAsync(manifest, 32 * 1024, token).ConfigureAwait(false);
            byte[] signed = await FetchAsync(signature, 4096, token).ConfigureAwait(false);
            if (!trust.VerifyData(bytes, signed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                throw new InvalidDataException($"Подпись каталога выпуска {release.Tag} не прошла проверку.");

            var descriptor = JsonSerializer.Deserialize<ReleaseManifest>(bytes, Json);
            if (descriptor is null || !ValidVersion(descriptor.Version) || release.Tag != "v" + descriptor.Version ||
                descriptor.Schema != 1 || descriptor.Package != PackageName || descriptor.Platform != "win-x64" ||
                descriptor.Size <= 0 || descriptor.Size > MaximumPackageSize ||
                descriptor.Sha256 is not { Length: 64 } || !descriptor.Sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException($"Некорректный манифест выпуска {release.Tag}.");
            if (descriptor.ProjectFormat != 1) continue;
            results.Add(new(descriptor.Version, descriptor.Size, descriptor.Sha256, descriptor.ProjectFormat, descriptor.Notes ?? "", package));
        }
        if (results.Count == 0)
            throw new InvalidDataException("В GitHub Releases пока нет подписанного пакета DespaiR для Windows x64. Можно выбрать локальный ZIP.");
        return results.OrderByDescending(r => Version.Parse(r.Version)).ToArray();
    }

    public async Task DownloadAsync(OnlineRelease release, Stream output, Action<long>? progress, CancellationToken token)
    {
        using var response = await client.GetAsync(release.Download, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != release.Size)
            throw new InvalidDataException("Размер загружаемого ZIP не совпадает с подписанным манифестом.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        var readToken = timeout.Token;
        await using var input = await response.Content.ReadAsStreamAsync(readToken).ConfigureAwait(false);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await CopyLimitedAsync(input, output, release.Size, sha, progress, readToken).ConfigureAwait(false);
        if (!Convert.ToHexString(sha.GetHashAndReset()).Equals(release.Sha256, StringComparison.OrdinalIgnoreCase) || output.Length != release.Size)
            throw new InvalidDataException("Скачанный ZIP не совпадает с подписанным манифестом. Попробуйте загрузить его снова.");
    }

    private static bool ValidVersion(string? version) => version is not null && Version.TryParse(version, out var parsed) &&
        parsed.Build >= 0 && parsed.Revision < 0 && parsed.ToString() == version;

    private static bool TryAsset(GitHubRelease release, string name, out Uri url)
    {
        var path = $"/{Repository}/releases/download/{Uri.EscapeDataString(release.Tag!)}/{name}";
        url = new Uri("https://github.com" + path);
        var asset = release.Assets!.SingleOrDefault(a => a.Name == name);
        return asset?.Url == url.AbsoluteUri;
    }

    private async Task<byte[]> FetchAsync(Uri uri, int max, CancellationToken token)
    {
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await ReadLimitedAsync(response, max, token).ConfigureAwait(false);
    }

    private static async Task<byte[]> ReadLimitedAsync(HttpResponseMessage response, int max, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var output = new MemoryStream();
        await CopyLimitedAsync(input, output, max, null, null, timeout.Token).ConfigureAwait(false);
        return output.ToArray();
    }

    private static async Task CopyLimitedAsync(Stream input, Stream output, long max, IncrementalHash? sha, Action<long>? progress, CancellationToken token)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        long total = 0, lastReported = 0;
        try
        {
            while (true)
            {
                int count;
                using (var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    readTimeout.CancelAfter(TimeSpan.FromSeconds(30));
                    count = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), readTimeout.Token).ConfigureAwait(false);
                }
                if (count == 0) break;
                total += count;
                if (total > max) throw new InvalidDataException("Сетевой файл превышает допустимый размер.");
                sha?.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                if (total - lastReported >= 1024 * 1024) { progress?.Invoke(total); lastReported = total; }
            }
            progress?.Invoke(total);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    public void Dispose()
    {
        client.Dispose();
        trust.Dispose();
    }

    private sealed record GitHubRelease([property: JsonPropertyName("tag_name")] string? Tag, bool Draft, bool Prerelease, GitHubAsset[]? Assets);
    private sealed record GitHubAsset(string Name, [property: JsonPropertyName("browser_download_url")] string Url);
    private sealed record ReleaseManifest(int Schema, string Version, string Platform, string Package, long Size, string Sha256, int ProjectFormat, string? Notes);
}
