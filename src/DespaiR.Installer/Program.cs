using DespaiR.Distribution;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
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
        bool windowsUninstall = args.Contains("--windows-uninstall", StringComparer.Ordinal);
        if (!Console.IsOutputRedirected) AttachConsole(-1);
        try { Console.OutputEncoding = System.Text.Encoding.UTF8; }
        catch (IOException) { }
        try
        {
            string? mode = null, dir = DefaultDirectory, package = null, expectedVersion = null;
            var selection = new ComponentSelection(); bool shortcut = true, online = false, onlineUi = false;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--check" or "--update" or "--launch" or "--uninstall" or "--uninstall-hub" or "--windows-uninstall":
                        if (mode is not null) throw new ArgumentException("Choose only one operation."); mode = args[i]; break;
                    case "--uninstall-version":
                        if (mode is not null) throw new ArgumentException("Choose only one operation.");
                        if (++i >= args.Length || args[i].StartsWith("--")) throw new ArgumentException("--uninstall-version requires a version.");
                        mode = "--uninstall-version:" + args[i]; break;
                    case "--install-dir": if (++i >= args.Length || args[i].StartsWith("--")) throw new ArgumentException("--install-dir requires a path."); dir = args[i]; break;
                    case "--components": if (++i >= args.Length) throw new ArgumentException("--components requires hub,editor,runtime."); selection = ParseComponents(args[i]); break;
                    case "--package": if (++i >= args.Length) throw new ArgumentException("Укажите путь к ZIP."); package = args[i]; break;
                    case "--expect-version": if (++i >= args.Length) throw new ArgumentException("Укажите версию."); expectedVersion = args[i]; break;
                    case "--online": online = true; break;
                    case "--online-ui": onlineUi = true; break;
                    case "--no-shortcut": shortcut = false; break;
                    case "--help" or "-h": PrintUsage(); return 0;
                    default: throw new ArgumentException($"Unknown argument: {args[i]}");
                }
            }
            if (online && package is not null) throw new ArgumentException("Выберите либо --online, либо --package.");
            if (onlineUi)
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                return app.Run(new MainWindow(dir, selection, onlineOnly: true));
            }
            if (mode == "--windows-uninstall")
            {
                var installation = Path.GetFullPath(dir!);
                var manifest = TryReadManifest(installation) ?? throw new InvalidDataException("Манифест установки не найден.");
                var versions = manifest.Files.Select(file => file.Split('/')).Where(parts => parts.Length > 2 && parts[0] == "Engines")
                    .Select(parts => parts[1]).Distinct(StringComparer.OrdinalIgnoreCase);
                var details = $"Удалить компоненты из {installation}?\nКомпоненты: {string.Join(", ", manifest.Components)}.\nВерсии: {string.Join(", ", versions)}.\nФайлы проектов сохранятся.";
                if (MessageBox.Show(details, "DespaiR Engine Setup", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return 0;
                RunAsync("--uninstall", installation).GetAwaiter().GetResult();
                MessageBox.Show("Компоненты удалены. Проекты сохранены.", "DespaiR Engine Setup", MessageBoxButton.OK, MessageBoxImage.Information);
                return 0;
            }
            using var cancel = new CancellationTokenSource(); Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); };
            return RunAsync(mode ?? "default", dir!, selection, shortcut, null, cancel.Token, package, expectedVersion, forceOnline: online).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (IsHandled(ex))
        {
            if (windowsUninstall) MessageBox.Show(ex.Message, "DespaiR Engine Setup", MessageBoxButton.OK, MessageBoxImage.Error);
            else Console.Error.WriteLine("Ошибка: " + ex.Message);
            return 1;
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int processId);

    public static async Task<int> RunAsync(string mode, string requestedInstallDir, Action<string>? progress = null) =>
        await RunAsync(mode, requestedInstallDir, new ComponentSelection(), true, progress, CancellationToken.None);

    public static Task<int> RunAsync(string mode, string requestedInstallDir, ComponentSelection selection, bool shortcut, Action<string>? progress, CancellationToken cancellationToken,
        string? packagePath = null, string? expectedVersion = null, OnlineRelease? release = null, bool forceOnline = false) =>
        Task.Run(() => Run(mode, requestedInstallDir, selection, shortcut, progress, cancellationToken, packagePath, expectedVersion, release, forceOnline), cancellationToken);

    private static int Run(string mode, string requestedInstallDir, ComponentSelection selection, bool shortcut, Action<string>? progress, CancellationToken token,
        string? packagePath, string? expectedVersion, OnlineRelease? release, bool forceOnline)
    {
        if (RuntimeInformation.OSArchitecture != Architecture.X64) throw new InvalidOperationException("Пакет предназначен для Windows x64.");
        string installDir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(requestedInstallDir));
        if (Path.GetDirectoryName(installDir) is null) throw new ArgumentException("Выберите отдельную папку установки.");
        void Report(string message) { if (progress is null) Console.WriteLine(message); else progress(message); }
        installDir = ResolveInstallDirectory(installDir, mode, Report);
        using var mutex = new Mutex(false, "Local\\DespaiR.Engine.Installer." + Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(installDir.ToUpperInvariant()))));
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) throw new InvalidOperationException("Для этой папки уже выполняется операция Setup.");
        try
        {
            if (mode == "--launch") { LaunchHub(installDir); return 0; }
            if (mode == "--uninstall") { Uninstall(installDir, Report); return 0; }
            if (mode == "--uninstall-hub") { UninstallHub(installDir, Report); return 0; }
            if (mode.StartsWith("--uninstall-version:", StringComparison.Ordinal)) { UninstallVersion(installDir, mode[20..], Report); return 0; }
            if (mode == "--check") { ReportInstalled(installDir, Report); return 0; }
            if (!selection.Hub && !selection.Editor && !selection.Runtime) throw new InvalidOperationException("Выберите хотя бы один компонент.");
            EnsureWritable(installDir);
            if (packagePath is null && (forceOnline || release is not null || !File.Exists(LocalPackagePath)))
            {
                using var catalog = new OnlineReleases();
                if (release is null)
                {
                    Report("Проверка подписанных выпусков GitHub…");
                    var releases = catalog.ListAsync(token).GetAwaiter().GetResult();
                    release = releases.FirstOrDefault(entry => expectedVersion is null || entry.Version == expectedVersion)
                        ?? throw new InvalidDataException("Запрошенная версия отсутствует в подписанном каталоге.");
                }
                CheckOnlineHubVersion(installDir, release, selection);
                CheckFreeSpace(Path.GetTempPath(), release.Size);
                var download = Path.Combine(Path.GetTempPath(), ".despair-download-" + Guid.NewGuid().ToString("N") + ".zip");
                try
                {
                    using (var stream = new FileStream(download, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 128 * 1024, FileOptions.Asynchronous))
                    {
                        Report($"Загрузка версии {release.Version} из GitHub…");
                        catalog.DownloadAsync(release, stream, bytes => Report($"Скачано {bytes / 1048576d:N1} из {release.Size / 1048576d:N1} МБ"), token).GetAwaiter().GetResult();
                    }
                    InstallPackage(download, installDir, selection, shortcut, release.Version, Report, token, release.Sha256);
                }
                finally { TryDelete(download, false); }
            }
            else
            {
                var zip = packagePath ?? LocalPackagePath;
                if (!File.Exists(zip)) throw new FileNotFoundException("Локальный ZIP не найден.", zip);
                InstallPackage(zip, installDir, selection, shortcut, expectedVersion, Report, token);
            }
            if (mode == "default") LaunchHub(installDir);
            return 0;
        }
        finally { mutex.ReleaseMutex(); }
    }

    internal static string? ReadHubVersion(string installDir)
    {
        var path = Path.Combine(installDir, "Hub", "hub-version.txt");
        return File.Exists(path) ? File.ReadAllText(path).Trim() : null;
    }

    private static void CheckOnlineHubVersion(string installDir, OnlineRelease release, ComponentSelection selection)
    {
        if (selection.Hub && Version.TryParse(ReadHubVersion(installDir), out var current) && Version.Parse(release.Version) < current)
            throw new InvalidDataException($"Установлен Hub {current}. Для сетевого обновления выберите ту же или более новую версию.");
    }

    internal static string LocalPackagePath => Path.Combine(AppContext.BaseDirectory, AssetName);

    internal static (string Version, long Size) InspectPackage(string zip, ComponentSelection selection)
    {
        using var archive = ZipFile.OpenRead(zip);
        var package = ReadPackage(archive);
        selection = selection with { Sample = selection.Sample && package.Components.Any(file => file.Path.StartsWith("Sample/")) };
        var size = package.Components.Where(file => TargetPath(file.Path, package.Version, selection) is not null).Sum(file => file.Size);
        return (package.Version, size);
    }

    private sealed record PackageFile(string Path, long Size, string Sha256);
    private sealed record Package(string Product, string Version, string Os, string Architecture, string Entrypoint, PackageFile[] Components);

    private static Package ReadPackage(ZipArchive archive)
    {
        using var input = (archive.GetEntry("distribution-manifest.json") ?? throw new InvalidDataException("В ZIP нет манифеста поставки.")).Open();
        var package = JsonSerializer.Deserialize<Package>(input, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (package is null || package.Product != "DespaiR Engine" || package.Os != "windows" || package.Architecture != "x64" ||
            package.Entrypoint != HubName || !IsSafeVersion(package.Version) || package.Components is null)
            throw new InvalidDataException("Манифест пакета Windows x64 некорректен.");
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in package.Components)
        {
            if (!SafeRelativePath(file.Path) || !files.Add(file.Path) || file.Size < 0 ||
                file.Sha256 is not { Length: 64 } || !file.Sha256.All(Uri.IsHexDigit) ||
                TargetPath(file.Path, package.Version, new(Sample: true, Symbols: true)) is null)
                throw new InvalidDataException("Манифест содержит недопустимую запись: " + file.Path);
        }
        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
            if (!SafeRelativePath(entry.FullName) || !entries.Add(entry.FullName))
                throw new InvalidDataException("ZIP содержит недопустимый или повторный путь: " + entry.FullName);
        if (!entries.SetEquals(files.Concat(["version.txt", "distribution-manifest.json"])) ||
            !new[] { HubName, EditorName, RuntimeName }.All(files.Contains))
            throw new InvalidDataException("Состав ZIP не совпадает с манифестом.");
        return package;
    }

    private static bool IsSafeVersion(string? value) => value is { Length: > 0 and <= 80 } &&
        char.IsAsciiLetterOrDigit(value[0]) && !value.EndsWith('.') && value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_' or '+');

    private static bool SafeRelativePath(string? path) => !string.IsNullOrWhiteSpace(path) &&
        path.Split('/').All(part => part.Length > 0 && !part.EndsWith('.') && !part.EndsWith(' ') &&
            part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !part.Contains('\\'));

    private static string? TargetPath(string path, string version, ComponentSelection selection)
    {
        if (path.StartsWith("Sample/", StringComparison.Ordinal))
            return selection.Sample ? path : null;
        if (path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) && !selection.Symbols) return null;
        string engine = $"Engines/{version}/win-x64/";
        foreach (var (component, launcher, target, enabled) in new[]
        {
            ("Hub/", HubName, "Hub/", selection.Hub),
            ("Editor/", EditorName, engine, selection.Editor),
            ("Runtime/", RuntimeName, engine, selection.Runtime)
        })
        {
            if (path == launcher) return enabled ? target + launcher : null;
            if (path.StartsWith(component, StringComparison.Ordinal)) return enabled ? target + path[component.Length..] : null;
        }
        return null;
    }

    private static void InstallPackage(string zip, string dir, ComponentSelection selection, bool shortcut, string? expectedVersion, Action<string> report, CancellationToken token, string? expectedHash = null)
    {
        report("Проверка состава и версии пакета…");
        using var source = File.OpenRead(zip);
        if (expectedHash is not null)
        {
            var hash = Convert.ToHexString(SHA256.HashDataAsync(source, token).AsTask().GetAwaiter().GetResult());
            if (!hash.Equals(expectedHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Хеш загруженного архива изменился до установки.");
            source.Position = 0;
        }
        using var archive = new ZipArchive(source, ZipArchiveMode.Read, true);
        var package = ReadPackage(archive);
        if (expectedVersion is not null && !string.Equals(expectedVersion, package.Version, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Для восстановления нужна версия {expectedVersion}. В пакете {package.Version}.");

        var existing = TryReadManifest(dir);
        var managed = new HashSet<string>(existing?.Files ?? [], StringComparer.OrdinalIgnoreCase);
        var targets = new Dictionary<string, PackageFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in package.Components)
        {
            var target = TargetPath(file.Path, package.Version, selection);
            if (target is null) continue;
            if (targets.TryGetValue(target, out var previous) && !string.Equals(previous.Sha256, file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Компоненты содержат разные версии файла {target}.");
            targets[target] = file;
        }

        var parent = Path.GetDirectoryName(dir)!;
        CheckFreeSpace(parent, targets.Values.Sum(file => file.Size) + new FileInfo(Environment.ProcessPath!).Length);
        var work = Path.Combine(parent, ".despair-stage-" + Guid.NewGuid().ToString("N"));
        var content = Path.Combine(work, "content");
        Directory.CreateDirectory(content);
        try
        {
            report("Проверка SHA-256 и распаковка компонентов…");
            foreach (var (target, file) in targets)
            {
                token.ThrowIfCancellationRequested();
                var entry = archive.GetEntry(file.Path) ?? throw new InvalidDataException("В ZIP отсутствует " + file.Path);
                if (entry.Length != file.Size) throw new InvalidDataException("Размер не совпадает: " + file.Path);
                var output = Path.Combine(content, target);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                using (var stream = entry.Open())
                using (var destination = File.Create(output))
                    stream.CopyToAsync(destination, token).GetAwaiter().GetResult();
                using var extracted = File.OpenRead(output);
                var hash = SHA256.HashDataAsync(extracted, token).AsTask().GetAwaiter().GetResult();
                if (!Convert.ToHexString(hash).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Контрольная сумма не совпадает: " + file.Path);
            }

            var files = targets.Keys.Where(path => !path.StartsWith("Sample/", StringComparison.Ordinal)).ToList();
            const string setup = "Setup/DespaiR.Installer.exe";
            if (!File.Exists(Path.Combine(dir, setup)) || !Path.GetFullPath(Environment.ProcessPath!).Equals(Path.GetFullPath(Path.Combine(dir, setup)), StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.Combine(content, "Setup"));
                File.Copy(Environment.ProcessPath!, Path.Combine(content, setup));
                files.Add(setup);
            }

            var modules = Enum.GetValues<InstallerComponent>().Where(selection.Includes)
                .Where(x => x != InstallerComponent.Sample || targets.Keys.Any(path => path.StartsWith("Sample/", StringComparison.Ordinal)))
                .Where(x => x != InstallerComponent.Symbols || targets.Keys.Any(path => path.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)))
                .Select(x => x.ToString()).ToArray();
            source.Position = 0;
            var digest = Convert.ToHexString(SHA256.HashDataAsync(source, token).AsTask().GetAwaiter().GetResult()).ToLowerInvariant();
            var currentInstallVersion = !selection.Editor && !selection.Runtime && existing is not null ? existing.Version : package.Version;
            var manifest = InstallManifest.Merge(existing, new(currentInstallVersion, "win-x64", modules, files, digest));
            var installedVersionFile = Path.Combine(dir, "version.txt");
            var installedVersion = File.Exists(installedVersionFile) ? File.ReadAllText(installedVersionFile) : null;
            File.WriteAllText(Path.Combine(content, "version.txt"),
                !selection.Editor && !selection.Runtime && installedVersion is not null ? installedVersion : package.Version + Environment.NewLine);
            File.WriteAllText(Path.Combine(content, ManifestName), JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));
            if (existing is not null) managed.UnionWith([ManifestName, "version.txt"]);
            files.AddRange(["version.txt", ManifestName]);
            foreach (var file in files)
            {
                var target = ManagedPath(dir, file);
                if (Directory.Exists(target) || (File.Exists(target) && !managed.Contains(file)))
                    throw new IOException("Путь занят пользовательским файлом или папкой: " + target);
                if (File.Exists(target))
                {
                    using var exclusive = File.Open(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                }
            }

            report("Применение изменений…");
            token.ThrowIfCancellationRequested();
            using var transaction = new FileTransaction(dir, Path.Combine(work, "backup"));
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                transaction.Apply(file, Path.Combine(content, file));
            }
            token.ThrowIfCancellationRequested();
            RegisterInstalledApplication(dir);
            transaction.Commit();
            string sampleSource = Path.Combine(content, "Sample");
            string sampleTarget = Path.Combine(dir, "Projects", "Isometric Demo");
            if (Directory.Exists(sampleSource))
            {
                try
                {
                    if (!Directory.Exists(sampleTarget))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(sampleTarget)!);
                        Directory.Move(sampleSource, sampleTarget);
                    }
                    report("Пример проекта: " + sampleTarget);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { report("Не удалось скопировать пример: " + ex.Message); }
            }
            if (shortcut && File.Exists(Path.Combine(dir, "Hub", HubName))) CreateShortcut(Path.Combine(dir, "Hub", HubName), dir, report);
            report($"Установлена версия {package.Version}. Компоненты: {string.Join(", ", modules)}.\n{dir}");
        }
        finally
        {
            if (!FileTransaction.HasBackups(Path.Combine(work, "backup"))) TryDelete(work, true);
        }
    }

    internal static string ManagedPath(string root, string relative)
    {
        if (!SafeRelativePath(relative) ||
            !(relative.StartsWith("Hub/", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("Engines/", StringComparison.OrdinalIgnoreCase) ||
              relative.StartsWith("Editor/", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("Runtime/", StringComparison.OrdinalIgnoreCase) ||
              relative == "Setup/DespaiR.Installer.exe" || relative is ManifestName or "version.txt"))
            throw new InvalidDataException("Недопустимый путь установки: " + relative);
        var path = root;
        foreach (var part in relative.Split('/').Prepend(""))
        {
            path = Path.Combine(path, part);
            if (File.Exists(path) || Directory.Exists(path))
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Setup не изменяет файлы через перенаправление: " + path);
        }
        return path;
    }

    internal static string ResolveInstallDirectory(string requested, string mode, Action<string> report)
    {
        if (mode is "--launch" or "--check" or "--uninstall" or "--uninstall-hub" || mode.StartsWith("--uninstall-version:", StringComparison.Ordinal))
            return requested;
        if (!Directory.Exists(requested)) return requested;
        string manifest = Path.Combine(requested, ManifestName);
        if (File.Exists(manifest)) return requested;
        if (Directory.EnumerateFileSystemEntries(requested).All(path => string.Equals(Path.GetFileName(path), "Projects", StringComparison.OrdinalIgnoreCase))) return requested;
        string nested = Path.Combine(requested, "DespaiR Engine");
        if (!Directory.Exists(nested))
        {
            report("Selected folder is not an existing DespaiR installation. Installing into: " + nested);
            return nested;
        }
        if (File.Exists(Path.Combine(nested, ManifestName))) return nested;
        throw new InvalidOperationException("The selected folder contains files but is not a DespaiR installation. Choose an empty folder or an existing installation directory.");
    }

    static InstallManifest? TryReadManifest(string dir)
    {
        string path = ManagedPath(dir, ManifestName);
        if (!File.Exists(path)) return null;
        var manifest = JsonSerializer.Deserialize<InstallManifest>(File.ReadAllText(path));
        if (manifest is null || manifest.Platform != "win-x64" || manifest.Files is null || manifest.Components is null)
            throw new InvalidDataException("Манифест установки повреждён.");
        foreach (var file in manifest.Files) _ = ManagedPath(dir, file);
        return manifest;
    }

    static void Uninstall(string dir, Action<string> report) => RemoveManaged(dir, null, report);
    static void UninstallHub(string dir, Action<string> report) => RemoveManaged(dir, "Hub/", report);

    static void UninstallVersion(string dir, string version, Action<string> report)
    {
        if (!IsSafeVersion(version)) throw new ArgumentException("Некорректная версия.");
        RemoveManaged(dir, $"Engines/{version}/", report);
    }

    private static void RemoveManaged(string dir, string? prefix, Action<string> report)
    {
        var manifest = TryReadManifest(dir) ?? throw new InvalidOperationException("Манифест установки не найден.");
        var removed = manifest.Files.Where(file => prefix is null || file.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (removed.Count == 0 && prefix is not null) { report("Компоненты для удаления не найдены."); return; }

        var work = Path.Combine(Path.GetDirectoryName(dir)!, ".despair-remove-" + Guid.NewGuid().ToString("N"));
        var backup = Path.Combine(work, "backup");
        Directory.CreateDirectory(work);
        try
        {
            foreach (var file in removed)
            {
                var target = ManagedPath(dir, file);
                if (File.Exists(target))
                {
                    using var exclusive = File.Open(target, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                }
            }

            using var transaction = new FileTransaction(dir, backup);
            foreach (string file in removed) transaction.Apply(file, null);
            if (prefix is null)
            {
                transaction.Apply(ManifestName, null);
                transaction.Apply("version.txt", null);
                UnregisterInstalledApplication(dir);
            }
            else
            {
                var remaining = manifest.Files.Where(file => !removed.Contains(file)).ToArray();
                var components = manifest.Components.Where(component => component switch
                {
                    "Hub" => remaining.Contains("Hub/" + HubName, StringComparer.OrdinalIgnoreCase),
                    "Editor" => remaining.Any(file => file.EndsWith("/" + EditorName, StringComparison.OrdinalIgnoreCase)),
                    "Runtime" => remaining.Any(file => file.EndsWith("/" + RuntimeName, StringComparison.OrdinalIgnoreCase)),
                    "Symbols" => remaining.Any(file => file.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)),
                    _ => false
                }).ToArray();
                var path = Path.Combine(work, ManifestName);
                File.WriteAllText(path, JsonSerializer.Serialize(manifest with { Files = remaining, Components = components }, new JsonSerializerOptions { WriteIndented = true }));
                transaction.Apply(ManifestName, path);
            }

            transaction.Commit();
            foreach (var folder in removed.SelectMany(file => ParentDirectories(dir, ManagedPath(dir, file)))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(path => path.Length))
            {
                try { if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            report($"Удалено файлов: {removed.Count}. Проекты сохранены.");
        }
        finally
        {
            if (!FileTransaction.HasBackups(backup)) TryDelete(work, true);
        }
    }

    private static IEnumerable<string> ParentDirectories(string root, string file)
    {
        for (var directory = Path.GetDirectoryName(file); directory is not null && directory != root; directory = Path.GetDirectoryName(directory))
            yield return directory;
    }

    private const string UninstallBase = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\DespaiR Engine";

    private static string InstallationId(string dir) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(dir.ToUpperInvariant())))[..16];

    private static void RemoveLegacyRegistration(string dir)
    {
        string? existing;
        using (var key = Registry.CurrentUser.OpenSubKey(UninstallBase))
            existing = key?.GetValue("InstallLocation") as string;
        if (string.Equals(existing, dir, StringComparison.OrdinalIgnoreCase))
            Registry.CurrentUser.DeleteSubKeyTree(UninstallBase, false);
    }

    static void UnregisterInstalledApplication(string dir)
    {
        if (!OperatingSystem.IsWindows()) return;
        Registry.CurrentUser.DeleteSubKeyTree(UninstallBase + "-" + InstallationId(dir), false);
        RemoveLegacyRegistration(dir);
    }

    static void RegisterInstalledApplication(string dir)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Registry.CurrentUser.CreateSubKey(UninstallBase + "-" + InstallationId(dir));
        key?.SetValue("DisplayName", "DespaiR Engine");
        key?.SetValue("DisplayVersion", File.Exists(Path.Combine(dir, "version.txt")) ? File.ReadAllText(Path.Combine(dir, "version.txt")).Trim() : "");
        key?.SetValue("InstallLocation", dir);
        string cachedSetup = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DespaiR Engine Setup", $"Maintenance-{InstallationId(dir)}.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(cachedSetup)!);
        if (!cachedSetup.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            var temporary = cachedSetup + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(Path.Combine(dir, "Setup", "DespaiR.Installer.exe"), temporary);
                File.Move(temporary, cachedSetup, true);
            }
            finally { File.Delete(temporary); }
        }
        key?.SetValue("UninstallString", $"\"{cachedSetup}\" --windows-uninstall --install-dir \"{dir}\"");
        key?.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key?.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        RemoveLegacyRegistration(dir);
    }

    static void ReportInstalled(string dir, Action<string> report) { string f = Path.Combine(dir, "version.txt"); report(File.Exists(f) ? "Installed: " + File.ReadAllText(f).Trim() : "No managed installation found."); }
    static void LaunchHub(string dir) { string hub = Path.Combine(dir, "Hub", HubName); if (!File.Exists(hub)) throw new FileNotFoundException("Hub not found. Install the package first.", hub); Process.Start(new ProcessStartInfo(hub) { WorkingDirectory = Path.GetDirectoryName(hub)!, UseShellExecute = true }); }
    static void EnsureWritable(string dir) { string parent = Directory.Exists(dir) ? dir : Path.GetDirectoryName(dir)!; Directory.CreateDirectory(parent); string test = Path.Combine(parent, ".despair-write-" + Guid.NewGuid().ToString("N")); File.WriteAllText(test, ""); File.Delete(test); }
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
    static bool IsHandled(Exception e) => e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException or ArgumentException or Win32Exception or AggregateException or OperationCanceledException or HttpRequestException or CryptographicException;
    static void PrintUsage() => Console.WriteLine("DespaiR.Installer.exe [--check|--update|--launch|--uninstall|--uninstall-hub|--uninstall-version VERSION] [--install-dir PATH] [--components hub,editor,runtime] [--online | --package FILE] [--no-shortcut]");
}
