using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Win32;
using System.Windows;

namespace DespaiR.Installer;

static class Program
{
    const string AssetName = "DespaiR-Engine-win-x64.zip";
    const string HubName = "DespaiR.Hub.exe";
    const string EditorName = "DespaiR.Editor.exe";
    const string RuntimeName = "DespaiR.Runtime.exe";
    const string ManifestName = "install-manifest.json";
    public static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Engine");

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 0)
        {
            try { var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose }; return app.Run(new MainWindow()); }
            catch (Exception ex) { MessageBox.Show(ex.ToString(), "DespaiR Engine Installer", MessageBoxButton.OK, MessageBoxImage.Error); return 1; }
        }
        AttachConsole(-1);
        try
        {
            string? mode = null, dir = DefaultDirectory;
            var selection = new ComponentSelection(); bool shortcut = true;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--check" or "--update" or "--launch" or "--uninstall" or "--uninstall-hub":
                        if (mode is not null) throw new ArgumentException("Choose only one operation."); mode = args[i]; break;
                    case "--uninstall-version":
                        if (mode is not null) throw new ArgumentException("Choose only one operation.");
                        if (++i >= args.Length || args[i].StartsWith("--")) throw new ArgumentException("--uninstall-version requires a version.");
                        mode = "--uninstall-version:" + args[i]; break;
                    case "--install-dir": if (++i >= args.Length || args[i].StartsWith("--")) throw new ArgumentException("--install-dir requires a path."); dir = args[i]; break;
                    case "--components": if (++i >= args.Length) throw new ArgumentException("--components requires hub,editor,runtime."); selection = ParseComponents(args[i]); break;
                    case "--no-shortcut": shortcut = false; break;
                    case "--help" or "-h": PrintUsage(); return 0;
                    default: throw new ArgumentException($"Unknown argument: {args[i]}");
                }
            }
            using var cancel = new CancellationTokenSource(); Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
            return RunAsync(mode ?? "default", dir!, selection, shortcut, null, cancel.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsHandled(ex)) { Console.Error.WriteLine("Error: " + ex.Message); return 1; }
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int processId);

    public static async Task<int> RunAsync(string mode, string requestedInstallDir, Action<string>? progress = null) =>
        await RunAsync(mode, requestedInstallDir, new ComponentSelection(), true, progress, CancellationToken.None);

    public static async Task<int> RunAsync(string mode, string requestedInstallDir, ComponentSelection selection, bool shortcut, Action<string>? progress, CancellationToken cancellationToken)
    {
        string installDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(requestedInstallDir));
        if (Path.GetDirectoryName(installDir) is null) throw new ArgumentException("The installation directory cannot be a drive root.");
        void Report(string s) { progress?.Invoke(s); if (progress is null) Console.WriteLine(s); }
        installDir = ResolveInstallDirectory(installDir, mode, Report);
        Report($"DespaiR Engine installer\nInstallation: {installDir}");
        using var mutex = new Mutex(false, "Local\\DespaiR.Engine.Installer." + Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(installDir))));
        if (!mutex.WaitOne(TimeSpan.Zero)) throw new InvalidOperationException("Another installer operation is already running for this installation.");
        try
        {
            if (mode == "--launch") { LaunchHub(installDir); return 0; }
            if (mode == "--uninstall") { Uninstall(installDir, Report); return 0; }
            if (mode == "--uninstall-hub") { UninstallHub(installDir, Report); return 0; }
            if (mode?.StartsWith("--uninstall-version:", StringComparison.Ordinal) == true) { UninstallVersion(installDir, mode[20..], Report); return 0; }
            if (mode == "--check") { ReportInstalled(installDir, Report); return 0; }
            EnsureWritable(installDir);
            string zip = await AcquirePackageAsync(Report, cancellationToken);
            try { await InstallPackageAsync(zip, installDir, selection, shortcut, Report, cancellationToken); }
            finally { TryDelete(zip, false); }
            if (mode == "default") LaunchHub(installDir);
            return 0;
        }
        finally { mutex.ReleaseMutex(); }
    }

    static async Task<string> AcquirePackageAsync(Action<string> report, CancellationToken token)
    {
        string local = Path.Combine(AppContext.BaseDirectory, AssetName);
        string temp = Path.Combine(Path.GetTempPath(), "despair-" + Guid.NewGuid().ToString("N") + ".zip");
        if (File.Exists(local)) { report("Using local package: " + local); File.Copy(local, temp); return temp; }
        report("Checking GitHub for a release package...");
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DespaiR-Installer/2.0"); client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await client.GetAsync("https://api.github.com/repos/d3sp1iR/DespaiR_Engine/releases/latest", token);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("GitHub is unavailable or private; place " + AssetName + " next to Setup for local installation.", null, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(token));
        string? url = json.RootElement.GetProperty("assets").EnumerateArray().Where(a => a.GetProperty("name").GetString() == AssetName).Select(a => a.GetProperty("browser_download_url").GetString()).FirstOrDefault();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) throw new InvalidDataException("The release does not contain a valid HTTPS package asset.");
        report("Downloading package..."); using var package = await client.GetStreamAsync(uri, token); await using var output = File.Create(temp); await package.CopyToAsync(output, token); return temp;
    }

    static async Task InstallPackageAsync(string zip, string installDir, ComponentSelection selection, bool shortcut, Action<string> report, CancellationToken token)
    {
        report("Validating package and SHA-256...");
        string packageHash; await using (var stream = File.OpenRead(zip)) packageHash = Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).ToLowerInvariant();
        using var archive = ZipFile.OpenRead(zip); var entries = ValidateArchive(archive);
        token.ThrowIfCancellationRequested();
        string version = ReadPackageVersion(archive) ?? "package-" + packageHash[..12];
        if (!IsSafeVersion(version)) throw new InvalidDataException("Package version contains unsupported path characters.");
        string parent = Path.GetDirectoryName(installDir)!; Directory.CreateDirectory(parent); CheckFreeSpace(parent, archive.Entries.Sum(e => Math.Max(0, e.Length)) * 2);
        string staging = Path.Combine(parent, ".despair-stage-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(staging);
        try
        {
            ZipFile.ExtractToDirectory(zip, staging); token.ThrowIfCancellationRequested();
            string hub = Path.Combine(staging, "Hub"), engine = Path.Combine(staging, "Engines", version, "win-x64"); Directory.CreateDirectory(hub); Directory.CreateDirectory(engine);
            MoveComponentFiles(staging, hub, engine, selection);
            if (selection.Hub && !File.Exists(Path.Combine(hub, HubName)))
                throw new InvalidDataException($"The selected package does not contain {HubName} after extraction. Ensure the matching M5 ZIP is beside Setup and that Hub is selected.");
            if (selection.Editor && !File.Exists(Path.Combine(engine, EditorName))) throw new InvalidDataException("The selected package does not contain DespaiR.Editor.exe.");
            if (selection.Runtime && !File.Exists(Path.Combine(engine, RuntimeName))) throw new InvalidDataException("The selected package does not contain DespaiR.Runtime.exe.");
            var files = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(staging, f).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal).ToArray();
            await File.WriteAllTextAsync(Path.Combine(staging, "version.txt"), version + Environment.NewLine, token);
            var currentManifest = new InstallManifest(version, "win-x64", Enum.GetValues<InstallerComponent>().Where(selection.Includes).Select(x => x.ToString()).ToArray(), files, packageHash);
            var existingManifest = TryReadManifest(installDir);
            var manifest = InstallManifest.Merge(existingManifest, currentManifest);
            await File.WriteAllTextAsync(Path.Combine(staging, ManifestName), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), token);
            EnsureSafeToReplace(installDir);
            if (Directory.Exists(installDir))
            {
                // Merge into the managed root rather than replacing it. Existing
                // Engines/<version>/win-x64 directories remain available side by side.
                CopyDirectory(staging, installDir);
                TryDelete(staging, true);
            }
            else Directory.Move(staging, installDir);
            RegisterInstalledApplication(installDir);
            report($"Installed {version} (package SHA-256 {packageHash}).");
            if (shortcut) CreateShortcut(Path.Combine(installDir, "Hub", HubName), installDir, report);
        }
        finally { TryDelete(staging, true); }
    }

    static void MoveComponentFiles(string staging, string hub, string engine, ComponentSelection selected)
    {
        string[] all = Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Where(f => !f.StartsWith(hub, StringComparison.OrdinalIgnoreCase) && !f.StartsWith(Path.Combine(staging, "Engines"), StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (string file in all)
        {
            string name = Path.GetFileName(file); InstallerComponent? component = name.Equals(HubName, StringComparison.OrdinalIgnoreCase) ? InstallerComponent.Hub : name.Equals(EditorName, StringComparison.OrdinalIgnoreCase) ? InstallerComponent.Editor : name.Equals(RuntimeName, StringComparison.OrdinalIgnoreCase) ? InstallerComponent.Runtime : null;
            string targetRoot = component == InstallerComponent.Hub ? hub : engine;
            string relative = Path.GetRelativePath(staging, file);
            if (component is not null)
            {
                if (selected.Includes(component.Value)) { string target = Path.Combine(targetRoot, relative); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Move(file, target, true); }
                else File.Delete(file);
            }
            else
            {
                // Component payloads are kept under Hub/, Editor/, or Runtime/ in
                // the flat package. Strip that staging prefix so native DesktopGL
                // files end up beside their executable on Windows. Files at the
                // package root are shared and copied to both launch roots.
                string[] parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string? componentDirectory = parts.Length > 1 ? parts[0] switch
                {
                    "Hub" or "Editor" or "Runtime" => parts[0],
                    _ => null
                } : null;
                string componentRelative = componentDirectory is null ? relative : Path.Combine(parts.Skip(1).ToArray());
                    string[] roots = componentDirectory switch
                {
                    "Hub" => selected.Hub ? [hub] : [],
                    "Editor" => selected.Editor ? [engine] : [],
                    "Runtime" => selected.Runtime ? [engine] : [],
                    _ => [hub, engine]
                };
                foreach (string root in roots)
                {
                    string target = Path.Combine(root, componentRelative); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target, true);
                }
                File.Delete(file);
            }
        }
    }

    static string? ReadPackageVersion(ZipArchive archive)
    {
        var entry = archive.GetEntry("version.txt");
        if (entry is not null)
        {
            using var reader = new StreamReader(entry.Open());
            string version = reader.ReadToEnd().Trim();
            if (IsSafeVersion(version)) return version;
        }

        entry = archive.GetEntry("distribution-manifest.json") ?? archive.GetEntry("package-manifest.json");
        if (entry is null) return null;
        using var manifestReader = new StreamReader(entry.Open());
        using var doc = JsonDocument.Parse(manifestReader.ReadToEnd());
        if (!doc.RootElement.TryGetProperty("version", out var value)) return null;
        string? manifestVersion = value.GetString();
        return manifestVersion is not null && IsSafeVersion(manifestVersion) ? manifestVersion : null;
    }

    static bool IsSafeVersion(string value) => !string.IsNullOrWhiteSpace(value)
        && value.Length <= 80
        && value.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' or '+');

    static HashSet<string> ValidateArchive(ZipArchive archive)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in archive.Entries) { string p = e.FullName.Replace('\\', '/'); if (string.IsNullOrWhiteSpace(p) || p.StartsWith('/') || Path.IsPathRooted(p) || p.Split('/').Any(x => x == "..")) throw new InvalidDataException("Package contains an unsafe path."); if (p.EndsWith('/')) continue; if (!files.Add(p)) throw new InvalidDataException("Package contains duplicate files."); using var s = e.Open(); if (e.Length > 0) { using var sha = SHA256.Create(); _ = sha.ComputeHash(s); } }
        return files;
    }

    static string ResolveInstallDirectory(string requested, string mode, Action<string> report)
    {
        if (mode is "--launch" or "--check" or "--uninstall" or "--uninstall-hub" || mode.StartsWith("--uninstall-version:", StringComparison.Ordinal))
            return requested;
        if (!Directory.Exists(requested)) return requested;
        string manifest = Path.Combine(requested, ManifestName);
        if (File.Exists(manifest)) return requested;
        if (!Directory.EnumerateFileSystemEntries(requested).Any()) return requested;
        string nested = Path.Combine(requested, "DespaiR Engine");
        if (!Directory.Exists(nested))
        {
            report("Selected folder is not an existing DespaiR installation. Installing into: " + nested);
            return nested;
        }
        if (File.Exists(Path.Combine(nested, ManifestName))) return nested;
        throw new InvalidOperationException("The selected folder contains files but is not a DespaiR installation. Choose an empty folder or an existing installation directory.");
    }

    static void EnsureSafeToReplace(string dir)
    {
        if (!Directory.Exists(dir)) return;
        string path = Path.Combine(dir, ManifestName);
        if (!File.Exists(path))
        {
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) return;
            throw new InvalidOperationException("Refusing to replace a directory without an installer manifest; user files are protected.");
        }
        InstallManifest? m; try { m = JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(path)); } catch (Exception ex) { throw new InvalidOperationException("Installation manifest is damaged; refusing to replace it.", ex); }
        if (m is null || m.Files.Count == 0) throw new InvalidOperationException("Installation manifest is invalid.");
        var expected = new HashSet<string>(m.Files, StringComparer.OrdinalIgnoreCase); expected.Add(ManifestName); expected.Add("version.txt");
        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) if (!expected.Contains(Path.GetRelativePath(dir, file).Replace(Path.DirectorySeparatorChar, '/'))) throw new InvalidOperationException("Installation contains an unlisted file; refusing to delete user data.");
    }

    static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (string directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories)) Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)) { string target = Path.Combine(destination, Path.GetRelativePath(source, file)); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target, true); }
    }

    static InstallManifest? TryReadManifest(string dir)
    {
        string path = Path.Combine(dir, ManifestName);
        if (!File.Exists(path)) return null;
        try { return JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(path)); }
        catch (JsonException ex) { throw new InvalidOperationException("Installation manifest is damaged; refusing to modify it.", ex); }
    }

    static void Uninstall(string dir, Action<string> report)
    {
        if (!Directory.Exists(dir)) { UnregisterInstalledApplication(); report("Nothing to uninstall."); return; }
        var manifest = TryReadManifest(dir) ?? throw new InvalidOperationException("Refusing to uninstall a directory without an installer manifest.");
        DeleteManagedFiles(dir, manifest.Files.Concat([ManifestName, "version.txt"]), report);
        UnregisterInstalledApplication();
        report("Uninstalled managed files; user project files were not removed.");
    }

    static void UninstallHub(string dir, Action<string> report)
    {
        var manifest = TryReadManifest(dir) ?? throw new InvalidOperationException("Refusing to uninstall a directory without an installer manifest.");
        var removed = manifest.Files.Where(x => x.StartsWith("Hub/", StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        DeleteManagedFiles(dir, removed, report);
        Directory.CreateDirectory(dir);
        WriteRemainingManifest(dir, manifest, removed);
        report("Uninstalled Hub files; installed engine versions were preserved.");
    }

    static void UninstallVersion(string dir, string version, Action<string> report)
    {
        if (string.IsNullOrWhiteSpace(version) || version.Contains('/') || version.Contains('\\') || version.Contains("..", StringComparison.Ordinal)) throw new ArgumentException("Invalid version.");
        var manifest = TryReadManifest(dir) ?? throw new InvalidOperationException("Refusing to uninstall a directory without an installer manifest.");
        string prefix = "Engines/" + version + "/";
        var removed = manifest.Files.Where(x => x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        DeleteManagedFiles(dir, removed, report);
        Directory.CreateDirectory(dir);
        WriteRemainingManifest(dir, manifest, removed);
        report("Uninstalled engine version " + version + "; other versions and Hub were preserved.");
    }

    static void WriteRemainingManifest(string dir, InstallManifest manifest, HashSet<string> removed)
    {
        var remaining = manifest.Files.Where(file => !removed.Contains(file)).ToArray();
        var components = manifest.Components.Where(component =>
            !removed.Any(file => file.StartsWith(component.Equals("Hub", StringComparison.OrdinalIgnoreCase) ? "Hub/" : "Engines/", StringComparison.OrdinalIgnoreCase))).ToArray();
        var updated = manifest with { Files = remaining, Components = components };
        File.WriteAllText(Path.Combine(dir, ManifestName), JsonSerializer.Serialize(updated, new JsonSerializerOptions { WriteIndented = true }));
    }

    static void DeleteManagedFiles(string dir, IEnumerable<string> relativeFiles, Action<string> report)
    {
        foreach (string relative in relativeFiles.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string file = Path.Combine(dir, relative.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(file)) File.Delete(file);
        }
        foreach (string directory in Directory.EnumerateDirectories(dir, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length).ToArray())
            if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
        if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
    }
    static void UnregisterInstalledApplication()
    {
        if (!OperatingSystem.IsWindows()) return;
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\DespaiR Engine", false);
    }

    static void RegisterInstalledApplication(string dir)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\DespaiR Engine");
        key?.SetValue("DisplayName", "DespaiR Engine");
        key?.SetValue("DisplayVersion", File.Exists(Path.Combine(dir, "version.txt")) ? File.ReadAllText(Path.Combine(dir, "version.txt")).Trim() : "");
        key?.SetValue("InstallLocation", dir);
        key?.SetValue("UninstallString", $"\"{Environment.ProcessPath}\" --uninstall --install-dir \"{dir}\"");
        key?.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key?.SetValue("NoRepair", 1, RegistryValueKind.DWord);
    }

    static void ReportInstalled(string dir, Action<string> report) { string f = Path.Combine(dir, "version.txt"); report(File.Exists(f) ? "Installed: " + File.ReadAllText(f).Trim() : "No managed installation found."); }
    static void LaunchHub(string dir) { string hub = Path.Combine(dir, "Hub", HubName); if (!File.Exists(hub)) throw new FileNotFoundException("Hub not found. Install the package first.", hub); Process.Start(new ProcessStartInfo(hub) { WorkingDirectory = Path.GetDirectoryName(hub)!, UseShellExecute = true }); }
    static void EnsureWritable(string dir) { string parent = Path.GetDirectoryName(dir)!; Directory.CreateDirectory(parent); string test = Path.Combine(parent, ".despair-write-" + Guid.NewGuid().ToString("N")); File.WriteAllText(test, ""); File.Delete(test); }
    static void CheckFreeSpace(string path, long required)
    {
        var root = Path.GetPathRoot(path);
        if (root is not null)
        {
            long available = new DriveInfo(root).AvailableFreeSpace;
            if (available < required) throw new IOException($"Not enough free disk space for the installation. Missing {required - available:N0} bytes.");
        }
    }
    static ComponentSelection ParseComponents(string value) { var s = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase); if (s.Any(x => x is not ("hub" or "editor" or "runtime"))) throw new ArgumentException("Components must be hub,editor,runtime."); return new(s.Contains("hub"), s.Contains("editor"), s.Contains("runtime")); }
    static void CreateShortcut(string target, string dir, Action<string> report) { try { string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); if (string.IsNullOrWhiteSpace(desktop)) return; string link = Path.Combine(desktop, "DespaiR Engine.lnk"); if (File.Exists(link)) return; var t = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException(); dynamic shell = Activator.CreateInstance(t)!; dynamic shortcut = shell.CreateShortcut(link); shortcut.TargetPath = target; shortcut.WorkingDirectory = dir; shortcut.IconLocation = target + ",0"; shortcut.Save(); Marshal.FinalReleaseComObject(shortcut); Marshal.FinalReleaseComObject(shell); } catch (Exception ex) { report("Warning: shortcut was not created: " + ex.Message); } }
    static void TryDelete(string p, bool d) { try { if (d && Directory.Exists(p)) Directory.Delete(p, true); else if (!d && File.Exists(p)) File.Delete(p); } catch { } }
    static bool IsHandled(Exception e) => e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException or Win32Exception;
    static void PrintUsage() => Console.WriteLine("DespaiR.Installer.exe [--check|--update|--launch|--uninstall|--uninstall-hub|--uninstall-version VERSION] [--install-dir PATH] [--components hub,editor,runtime] [--no-shortcut]");
}
