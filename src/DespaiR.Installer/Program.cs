using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;

const string assetName = "DespaiR-Engine-win-x64.zip";
const string runtimeName = "DespaiR.Runtime.exe";
const string manifestName = "install-manifest.json";

string installDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Engine");
string? mode = null;

try
{
    bool interactive = args.Length == 0;
    if (!interactive)
    {
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--check" or "--update" or "--launch":
                    if (mode is not null) throw new ArgumentException("Choose only one of --check, --update or --launch.");
                    mode = args[i];
                    break;
                case "--install-dir":
                    if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--"))
                        throw new ArgumentException("--install-dir requires a directory path.");
                    installDir = args[i];
                    break;
                case "--help" or "-h":
                    PrintUsage();
                    return 0;
                default: throw new ArgumentException($"Unknown argument: {args[i]}");
            }
        }

        return await RunAsync(mode ?? "default", installDir);
    }

    return await InteractiveMenuAsync(installDir);
}
catch (Exception ex) when (IsHandled(ex))
{
    Console.Error.WriteLine($"Error: {ex.Message}");
    PrintNetworkHint(ex);
    if (args.Length == 0) Pause();
    return 1;
}

static async Task<int> InteractiveMenuAsync(string installDir)
{
    while (true)
    {
        Console.WriteLine();
        Console.WriteLine("DespaiR Engine installer");
        Console.WriteLine("1. Install or update");
        Console.WriteLine("2. Launch");
        Console.WriteLine("3. Check for updates");
        Console.WriteLine("4. Exit");
        Console.Write("Choose an option [1-4]: ");
        string? choice = Console.ReadLine()?.Trim();
        if (choice is null or "4" || string.Equals(choice, "q", StringComparison.OrdinalIgnoreCase)) return 0;
        if (choice is not ("1" or "2" or "3"))
        {
            Console.WriteLine("Please choose 1, 2, 3 or 4.");
            continue;
        }

        try
        {
            await RunAsync(choice switch { "1" => "--update", "2" => "--launch", _ => "--check" }, installDir);
        }
        catch (Exception ex) when (IsHandled(ex))
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            PrintNetworkHint(ex);
            Pause();
        }
    }
}

static async Task<int> RunAsync(string mode, string requestedInstallDir)
{
    string installDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(requestedInstallDir));
    string? parent = Path.GetDirectoryName(installDir);
    if (parent is null) throw new ArgumentException("The installation directory cannot be a drive root.");
    string versionFile = Path.Combine(installDir, "version.txt");
    string runtime = Path.Combine(installDir, runtimeName);
    Console.WriteLine($"DespaiR Engine installer\nInstallation: {installDir}");

    if (mode == "--launch")
    {
        Launch(runtime, installDir);
        return 0;
    }

    using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    client.DefaultRequestHeaders.UserAgent.ParseAdd("DespaiR-Installer/1.0");
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    Console.WriteLine("Checking GitHub for the latest demo release...");
    var releases = new List<Release>();
    for (int page = 1; ; page++)
    {
        using var response = await client.GetAsync($"https://api.github.com/repos/d3sp1iR/DespaiR_Engine/releases?per_page=100&page={page}");
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync());
        int count = json.RootElement.GetArrayLength();
        foreach (var item in json.RootElement.EnumerateArray())
        {
            if (item.GetProperty("draft").GetBoolean() || item.GetProperty("prerelease").GetBoolean()) continue;
            string? tag = item.GetProperty("tag_name").GetString();
            if (tag is null || !tag.EndsWith("-demo", StringComparison.OrdinalIgnoreCase)) continue;
            DateTimeOffset published = item.GetProperty("published_at").GetDateTimeOffset();
            string? url = null;
            foreach (var asset in item.GetProperty("assets").EnumerateArray())
                if (asset.GetProperty("name").GetString() == assetName)
                    url = asset.GetProperty("browser_download_url").GetString();
            releases.Add(new Release(tag, published, url));
        }
        if (count < 100) break;
    }

    Release release = releases.OrderByDescending(r => r.Published).FirstOrDefault()
        ?? throw new InvalidOperationException("No published stable release with a tag ending in -demo was found.");
    string? localVersion = File.Exists(versionFile) ? (await File.ReadAllTextAsync(versionFile)).Trim() : null;
    bool current = string.Equals(localVersion, release.Tag, StringComparison.Ordinal) && File.Exists(runtime);
    Console.WriteLine($"Installed: {localVersion ?? "(none)"}\nLatest:    {release.Tag}\nStatus:    {(current ? "up to date" : "installation or update available")}");
    if (mode == "--check") return 0;
    if (current)
    {
        if (mode == "default") Launch(runtime, installDir);
        return 0;
    }

    if (release.Url is null || !Uri.TryCreate(release.Url, UriKind.Absolute, out var downloadUri) || downloadUri.Scheme != Uri.UriSchemeHttps)
        throw new InvalidOperationException($"Release {release.Tag} does not contain a valid HTTPS asset named {assetName}.");
    EnsureSafeToReplace(installDir, manifestName);
    string? executable = Environment.ProcessPath;
    if (executable is not null && Path.GetFullPath(executable).StartsWith(installDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Run the installer from outside the installation directory before updating.");

    Directory.CreateDirectory(parent);
    string staging = Path.Combine(parent, ".despair-stage-" + Guid.NewGuid().ToString("N"));
    string backup = Path.Combine(parent, ".despair-backup-" + Guid.NewGuid().ToString("N"));
    string zip = Path.Combine(parent, ".despair-download-" + Guid.NewGuid().ToString("N") + ".zip");
    try
    {
        Console.WriteLine($"Downloading {assetName}...");
        using (var response = await client.GetAsync(downloadUri, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            await using var output = File.Create(zip);
            await response.Content.CopyToAsync(output);
        }

        Console.WriteLine("Extracting and validating ZIP...");
        var files = ValidateArchive(zip);
        Directory.CreateDirectory(staging);
        ZipFile.ExtractToDirectory(zip, staging);
        if (!File.Exists(Path.Combine(staging, runtimeName)))
            throw new InvalidDataException($"ZIP must contain {runtimeName} at its root.");
        files.Add("version.txt");
        files.Add(manifestName);
        await File.WriteAllTextAsync(Path.Combine(staging, "version.txt"), release.Tag + Environment.NewLine);
        await File.WriteAllTextAsync(Path.Combine(staging, manifestName), JsonSerializer.Serialize(new InstallManifest(files.Order(StringComparer.Ordinal)), new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine("Installing... Close the runtime if it is running.");
        bool hadPrevious = Directory.Exists(installDir);
        if (hadPrevious) Directory.Move(installDir, backup);
        try { Directory.Move(staging, installDir); }
        catch
        {
            if (hadPrevious)
            {
                try { Directory.Move(backup, installDir); }
                catch (Exception rollback) { throw new IOException($"Installation failed and rollback failed. Restore your previous installation from {backup}: {rollback.Message}", rollback); }
            }
            throw;
        }
        if (hadPrevious)
        {
            try { Directory.Delete(backup, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"Warning: could not remove old installation at {backup}: {ex.Message}"); }
        }
        Console.WriteLine("Installation complete.");
    }
    finally
    {
        TryDelete(zip, false);
        TryDelete(staging, true);
    }
    if (mode == "default") Launch(runtime, installDir);
    return 0;
}

static HashSet<string> ValidateArchive(string zip)
{
    try
    {
        using var archive = ZipFile.OpenRead(zip);
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            string full = entry.FullName.Replace('\\', '/');
            if (string.IsNullOrWhiteSpace(full) || full.StartsWith('/') || Path.IsPathRooted(full) || full.Split('/').Any(p => p == ".."))
                throw new InvalidDataException("ZIP contains an unsafe path.");
            if (full.EndsWith('/')) continue;
            if (full.Equals("version.txt", StringComparison.OrdinalIgnoreCase) || full.Equals("install-manifest.json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ZIP contains a reserved installer file.");
            if (!files.Add(full)) throw new InvalidDataException($"ZIP contains duplicate file: {full}");
            using var stream = entry.Open();
            uint crc = 0xffffffff;
            long length = 0;
            var buffer = new byte[81920];
            int count;
            while ((count = stream.Read(buffer)) != 0)
            {
                length += count;
                for (int i = 0; i < count; i++)
                {
                    crc ^= buffer[i];
                    for (int bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ (0xedb88320u & (uint)-(int)(crc & 1));
                }
            }
            if (length != entry.Length || ~crc != entry.Crc32) throw new InvalidDataException("ZIP entry is corrupted.");
        }
        if (!files.Contains(runtimeName)) throw new InvalidDataException($"ZIP must contain {runtimeName} at its root.");
        return files;
    }
    catch (InvalidDataException) { throw new InvalidDataException("The downloaded file is not a valid, safe ZIP archive."); }
}

static void EnsureSafeToReplace(string installDir, string manifestName)
{
    if (!Directory.Exists(installDir)) return;
    string manifestPath = Path.Combine(installDir, manifestName);
    if (!File.Exists(manifestPath))
    {
        if (Directory.EnumerateFileSystemEntries(installDir).Any())
            throw new InvalidOperationException("The installation directory has no installation manifest; refusing to replace it and risk deleting user data.");
        return;
    }
    InstallManifest? manifest;
    try { manifest = JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(manifestPath)); }
    catch (Exception ex) when (ex is JsonException or IOException) { throw new InvalidOperationException("The installation manifest is damaged; refusing to replace the existing installation.", ex); }
    var expected = new HashSet<string>(manifest?.Files ?? [], StringComparer.OrdinalIgnoreCase);
    if (!expected.Contains(manifestName) || !expected.Contains("version.txt"))
        throw new InvalidOperationException("The installation manifest is invalid; refusing to replace the existing installation.");
    var directories = new Stack<string>();
    directories.Push(installDir);
    while (directories.TryPop(out string? directory))
    {
        if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("The installation contains a link; refusing to replace it.");
        foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
        {
            var attributes = File.GetAttributes(entry);
            string relative = Path.GetRelativePath(installDir, entry).Replace(Path.DirectorySeparatorChar, '/');
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException($"The installation contains a link ({relative}); refusing to replace it.");
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if (!expected.Any(f => f.StartsWith(relative + "/", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"The installation contains an unlisted directory ({relative}); refusing to replace it.");
                directories.Push(entry);
            }
            else if (!expected.Contains(relative))
                throw new InvalidOperationException($"The installation contains an unlisted file ({relative}); refusing to replace it so user data is not deleted.");
        }
    }
}

static void Launch(string runtime, string installDir)
{
    if (!File.Exists(runtime)) throw new FileNotFoundException("Runtime not found. Run install or update first.", runtime);
    Console.WriteLine("Launching DespaiR Runtime...");
    Process.Start(new ProcessStartInfo(runtime) { WorkingDirectory = installDir, UseShellExecute = true });
}

static void PrintUsage() => Console.WriteLine("DespaiR.Installer.exe [--check | --update | --launch] [--install-dir PATH]\nNo arguments: interactive menu. CLI flags never prompt.\n--check: report only; --update: install/update without launching; --launch: launch installed version offline.");
static bool IsHandled(Exception ex) => ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or NotSupportedException;
static void PrintNetworkHint(Exception ex) { if (ex is HttpRequestException or TaskCanceledException) Console.Error.WriteLine("Check your connection, GitHub availability and API rate limits, then try again."); }
static void Pause() { Console.WriteLine("Press Enter to return to the menu..."); Console.ReadLine(); }
static void TryDelete(string path, bool directory) { try { if (directory && Directory.Exists(path)) Directory.Delete(path, true); else if (!directory && File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

record Release(string Tag, DateTimeOffset Published, string? Url);
record InstallManifest(IEnumerable<string> Files);
