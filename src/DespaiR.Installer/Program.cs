using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Runtime.InteropServices;
using System.Windows;

namespace DespaiR.Installer;

static class Program
{
    const string assetName = "DespaiR-Engine-win-x64.zip";
    const string runtimeName = "DespaiR.Runtime.exe";
    const string manifestName = "install-manifest.json";
    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Engine");

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                app.DispatcherUnhandledException += (_, e) =>
                {
                    ReportStartupError(e.Exception);
                    e.Handled = true;
                    app.Shutdown(1);
                };
                return app.Run(new MainWindow());
            }
            catch (Exception ex)
            {
                ReportStartupError(ex);
                return 1;
            }
        }
        AttachConsole(-1);
        try
        {
            string? mode = null;
            string installDir = DefaultDirectory;
            for (int i = 0; i < args.Length; i++)
                switch (args[i])
                {
                    case "--check" or "--update" or "--launch":
                        if (mode is not null) throw new ArgumentException("Choose only one of --check, --update or --launch.");
                        mode = args[i]; break;
                    case "--install-dir":
                        if (++i == args.Length || string.IsNullOrWhiteSpace(args[i]) || args[i].StartsWith("--")) throw new ArgumentException("--install-dir requires a directory path.");
                        installDir = args[i]; break;
                    case "--help" or "-h": PrintUsage(); return 0;
                    default: throw new ArgumentException($"Unknown argument: {args[i]}");
                }
            return RunAsync(mode ?? "default", installDir).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsHandled(ex)) { Console.Error.WriteLine($"Error: {ex.Message}"); PrintNetworkHint(ex); return 1; }
    }

    static void ReportStartupError(Exception exception)
    {
        string message = $"DespaiR Engine Installer не смог запуститься.\n\n{exception}";
        try
        {
            string log = Path.Combine(Path.GetTempPath(), "DespaiR.Installer-startup.log");
            File.WriteAllText(log, message);
        }
        catch { }
        try { MessageBox.Show(message, "DespaiR Engine Installer", MessageBoxButton.OK, MessageBoxImage.Error); }
        catch { }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool AttachConsole(int processId);

    static void CreateShortcut(string runtime, string installDir, Action<string>? progress)
    {
        string? warning = null;
        var thread = new Thread(() =>
        {
            string? temp = null;
            object? shell = null, link = null;
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (string.IsNullOrWhiteSpace(desktop)) throw new IOException("Desktop directory is unavailable.");
                string destination = Path.Combine(desktop, "DespaiR Engine.lnk");
                if (File.Exists(destination)) { warning = "Desktop shortcut already exists; it was not overwritten."; return; }
                temp = Path.Combine(desktop, ".despair-" + Guid.NewGuid().ToString("N") + ".lnk");
                var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
                shell = Activator.CreateInstance(type) ?? throw new InvalidOperationException("Cannot create Windows shell.");
                link = ((dynamic)shell).CreateShortcut(temp);
                ((dynamic)link).TargetPath = runtime;
                ((dynamic)link).WorkingDirectory = installDir;
                ((dynamic)link).IconLocation = runtime + ",0";
                ((dynamic)link).Description = "DespaiR Engine";
                ((dynamic)link).Save();
                File.Move(temp, destination, false);
            }
            catch (Exception ex) { warning = "Installation succeeded, but the desktop shortcut could not be created: " + ex.Message; }
            finally
            {
                if (link is not null && Marshal.IsComObject(link)) Marshal.FinalReleaseComObject(link);
                if (shell is not null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
                if (temp is not null) TryDelete(temp, false);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (warning is not null) { if (progress is null) Console.Error.WriteLine("Warning: " + warning); else progress(warning); }
    }

public static async Task<int> RunAsync(string mode, string requestedInstallDir, Action<string>? progress = null)
{
    void Report(string message) { progress?.Invoke(message); if (progress is null) Console.WriteLine(message); }
    string installDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(requestedInstallDir));
    string? parent = Path.GetDirectoryName(installDir);
    if (parent is null) throw new ArgumentException("The installation directory cannot be a drive root.");
    string versionFile = Path.Combine(installDir, "version.txt");
    string runtime = Path.Combine(installDir, runtimeName);
    Report($"DespaiR Engine installer\nInstallation: {installDir}");

    if (mode == "--launch")
    {
        Launch(runtime, installDir);
        return 0;
    }

    string localZip = Path.Combine(AppContext.BaseDirectory, assetName);
    bool useLocal = mode == "--update" && File.Exists(localZip);
    Release? release = null;
    Uri? downloadUri = null;
    using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
    client.DefaultRequestHeaders.UserAgent.ParseAdd("DespaiR-Installer/1.0");
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    if (!useLocal)
    {
    Report("Checking GitHub for the latest demo release...");
    var releases = new List<Release>();
    for (int page = 1; ; page++)
    {
        using var response = await client.GetAsync($"https://api.github.com/repos/d3sp1iR/DespaiR_Engine/releases?per_page=100&page={page}");
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            throw new HttpRequestException($"GitHub returned 404 for releases. The repository may be private or unavailable; place {assetName} next to the installer for an offline update.", null, response.StatusCode);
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

    release = releases.OrderByDescending(r => r.Published).FirstOrDefault()
        ?? throw new InvalidOperationException("No published stable release with a tag ending in -demo was found.");
    string? localVersion = File.Exists(versionFile) ? (await File.ReadAllTextAsync(versionFile)).Trim() : null;
    bool current = string.Equals(localVersion, release.Tag, StringComparison.Ordinal) && File.Exists(runtime);
    Report($"Installed: {localVersion ?? "(none)"}\nLatest:    {release.Tag}\nStatus:    {(current ? "up to date" : "installation or update available")}");
    if (mode == "--check") return 0;
    if (current)
    {
        if (mode == "--update") CreateShortcut(runtime, installDir, progress);
        if (mode == "default") Launch(runtime, installDir);
        return 0;
    }

    if (release.Url is null || !Uri.TryCreate(release.Url, UriKind.Absolute, out downloadUri) || downloadUri.Scheme != Uri.UriSchemeHttps)
        throw new InvalidOperationException($"Release {release.Tag} does not contain a valid HTTPS asset named {assetName}.");
    }
    else Report($"Using local package: {localZip}");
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
        if (useLocal)
        {
            Report("Copying local package...");
            File.Copy(localZip, zip);
        }
        else
        {
            Report($"Downloading {assetName}...");
            using var response = await client.GetAsync(downloadUri!, HttpCompletionOption.ResponseHeadersRead);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new HttpRequestException($"GitHub returned 404 for the release asset. The repository or asset may be private or unavailable; place {assetName} next to the installer for an offline update.", null, response.StatusCode);
            response.EnsureSuccessStatusCode();
            await using var output = File.Create(zip);
            await response.Content.CopyToAsync(output);
        }

        string version;
        if (useLocal)
        {
            await using var input = File.OpenRead(zip);
            version = "local-sha256:" + Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(input)).ToLowerInvariant();
        }
        else version = release!.Tag;
        Report("Extracting and validating ZIP...");
        var files = ValidateArchive(zip);
        Directory.CreateDirectory(staging);
        ZipFile.ExtractToDirectory(zip, staging);
        if (!File.Exists(Path.Combine(staging, runtimeName)))
            throw new InvalidDataException($"ZIP must contain {runtimeName} at its root.");
        files.Add("version.txt");
        files.Add(manifestName);
        await File.WriteAllTextAsync(Path.Combine(staging, "version.txt"), version + Environment.NewLine);
        await File.WriteAllTextAsync(Path.Combine(staging, manifestName), JsonSerializer.Serialize(new InstallManifest(files.Order(StringComparer.Ordinal)), new JsonSerializerOptions { WriteIndented = true }));

        Report("Installing... Close the runtime if it is running.");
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
        Report("Installation complete.");
    }
    finally
    {
        TryDelete(zip, false);
        TryDelete(staging, true);
    }
    CreateShortcut(runtime, installDir, progress);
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
    catch (InvalidDataException) { throw new InvalidDataException("The package is not a valid, safe ZIP archive."); }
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

static void PrintUsage() => Console.WriteLine("DespaiR.Installer.exe [--check | --update | --launch] [--install-dir PATH]\nNo arguments: graphical interface. CLI flags never prompt.\n--check: report only; --update: install/update without launching; --launch: launch installed version offline.");
static bool IsHandled(Exception ex) => ex is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or NotSupportedException;
static void PrintNetworkHint(Exception ex) { if (ex is HttpRequestException or TaskCanceledException) Console.Error.WriteLine("Check your connection, GitHub availability and API rate limits, then try again."); }
static void Pause() { Console.WriteLine("Press Enter to return to the menu..."); Console.ReadLine(); }
static void TryDelete(string path, bool directory) { try { if (directory && Directory.Exists(path)) Directory.Delete(path, true); else if (!directory && File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

}

record Release(string Tag, DateTimeOffset Published, string? Url);
record InstallManifest(IEnumerable<string> Files);
