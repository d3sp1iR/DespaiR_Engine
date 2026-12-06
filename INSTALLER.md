# DespaiR Engine installer

DespaiR Engine Setup installs Hub, Editor and Runtime on Windows x64 from a local ZIP. Put the ZIP beside Setup or select it in the wizard. The EXE includes its own .NET runtime, and the ZIP carries the runtimes for installed components. The wizard also offers an isometric sample, debug symbols and an optional Hub shortcut.

With Internet access, a Setup built for signed releases reads the public GitHub Releases catalog and offers the local ZIP beside Setup if GitHub is unavailable. Select a release and Setup will download and verify the ZIP automatically. Hub opens the same wizard from **Версии движка → Установить из GitHub** or **Настройки → Обновить Hub из GitHub**. Updating Hub will close it so Setup can replace its files. The successful installation screen can reopen Hub.

## Build and publish

With the .NET 10 SDK, on Linux or Windows, build the complete M5 package from the repository root:

```sh
./scripts/build-m5-package.sh 0.1.0
```

The command publishes all four Windows x64 applications and writes:

```text
Builds/m5/DespaiR-Engine-win-x64.zip
Builds/m5/DespaiR-Installer-win-x64.exe
```

The version argument is optional. If omitted, the script uses `git describe` and falls back to `0.1.0`. Override the output/configuration when needed:

```sh
VERSION=0.1.0 CONFIGURATION=Release OUTPUT_DIR="$PWD/Builds/m5" ./scripts/build-m5-package.sh
```

The ZIP has flat launcher names (`DespaiR.Hub.exe`, `DespaiR.Editor.exe`, `DespaiR.Runtime.exe`) plus component payload directories, `distribution-manifest.json`, and `version.txt`. Hub, Editor, and Runtime are self-contained but not single-file publishes: Editor and Runtime retain the MonoGame DesktopGL native files in their component payload and the installer places them beside the executable, which is required on Windows. The installer is a self-contained single-file `win-x64` executable.

Validate an existing package without rebuilding:

```sh
./scripts/validate-m5-package.sh Builds/m5/DespaiR-Engine-win-x64.zip
```

On Windows, run these commands from Git Bash (or use the equivalent `bash scripts\\build-m5-package.sh 0.1.0` from a shell that provides Bash and Python 3). The package is intended to be consumed by placing both generated files in the same directory and launching `DespaiR-Installer-win-x64.exe` on Windows. Keep the installer outside the installation directory.

For a manual installer-only publish:

```sh
dotnet build src/DespaiR.Installer/DespaiR.Installer.csproj
dotnet publish src/DespaiR.Installer/DespaiR.Installer.csproj -c Release -p:PublishProfile=win-x64-singlefile -o ./installer-publish
```

For startup diagnostics from a terminal, publish the console-subsystem variant:

```sh
dotnet publish src/DespaiR.Installer/DespaiR.Installer.csproj -c Release -p:PublishProfile=win-x64-diagnostic -o ./installer-diagnostic
```

The GUI and diagnostic profiles are otherwise the same application. Both are self-contained `win-x64` single-file publishes. `IncludeNativeLibrariesForSelfExtract=true` is required for a genuinely single executable: without it, native runtime/WPF components remain beside the app or the bundled app can fail before managed startup. Compression is enabled to reduce the bundle; trimming is deliberately disabled because WPF/XAML and COM activation are reflection-sensitive. `RuntimeIdentifier=win-x64` and `SelfContained=true` make the target explicit and prevent a framework-dependent artifact from being distributed accidentally.

## Use and recovery

1. Keep the installer and matching ZIP together. Run Setup, choose a writable destination and confirm the components.
2. Launch Hub and create a project. With default settings its files and starting scene live in `<installation>/Projects/<project name>/`. Existing projects can be opened from any folder.
3. For an additional editor version use **Версии движка → Установить из ZIP…**. To repair a version use its **Восстановить из ZIP…** action and select the package with the same version. Close that version of Editor and Runtime first. To repair Hub itself, close Hub and run Setup again.
4. To remove an engine version, use its **Удалить** action. Hub shows the projects linked to the selected version. Windows Settings can remove the base installation. Setup only removes files listed in its installation manifest. Projects and copied sample files stay on disk.
If a project created by the original Hub only contains a `project.json` pinned to `0.1` and is missing its starter scene, open its library entry from the updated Hub. Choose an installed editor in the recovery dialog. Hub creates a working copy with an empty scene under `Projects` and preserves the original files.


CLI entry points include `--update --package FILE --install-dir DIR`, `--launch`, `--check`, `--uninstall`, `--uninstall-hub`, and `--uninstall-version VERSION`. Install commands accept `--components hub,editor,runtime` and `--no-shortcut`. In Hub, a project with an explicitly pinned missing version requires that version or an explicit version choice. Without an explicit ZIP, Setup uses the ZIP beside it if present and otherwise checks GitHub Releases. Pass `--update --online` to select the network source even if a local ZIP is present.

The installer stages package files and checks them against the sizes and SHA-256 values in `distribution-manifest.json`. This checks integrity against the local manifest. The package is unsigned. The file transaction keeps backups in a sibling `.despair-stage-*` directory during installation. If rollback cannot restore a file, keep that directory and the installation log for recovery.

## Prepare a signed GitHub release

Use one protected RSA signing key across releases. Generate it once in a private location outside the repository. When signing in GitHub Actions, set its PEM contents as the repository secret DESPAIR_RELEASE_SIGNING_KEY. The corresponding public PEM is tracked under release/. The build rejects a signing key that does not match it. Key rotation requires a new Setup bootstrap. Keep the private key out of Git and out of release assets.

```sh
umask 077
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out /secure/path/despair-release.pem
DESPAIR_RELEASE_SIGNING_KEY=/secure/path/despair-release.pem \
DESPAIR_RELEASE_SUMMARY="Автономные и сетевые обновления Windows x64" \
./scripts/build-m5-package.sh 0.1.7
```

The build embeds the public key in Setup and signs a release descriptor containing the ZIP hash, exact size, Windows platform and project format. Upload the Setup, ZIP, despair-release-win-x64.json and despair-release-win-x64.json.sig to the same published, non-prerelease GitHub release tagged v0.1.7. The public PEM produced by the script allows independent verification with OpenSSL. Follow RELEASE_NOTES.md for the release description, or run the Windows release workflow to prepare a draft with all four attachments and the formatted description.

The GitHub catalog is optional for local work. Drafts, prereleases and older releases without the signed Windows package are excluded. Setup verifies signatures before downloading, then checks the exact length and SHA-256 before any installation changes. If a download is cancelled or fails, Setup clears the temporary ZIP. To verify the end-to-end Windows scenario, check the live catalog, interrupt a download, retry, install an Editor alongside a previous version, and update Hub separately. Both projects and the older Editor should stay available.

## Windows x64 acceptance

- Test on a clean Windows x64 account without Internet or a preinstalled .NET SDK. Use an install path with spaces and Cyrillic. Check the wizard and Hub at 100%, 125% and 150% scaling.
- Create both templates from Hub. Confirm that each `project.json` and its starter scene are under `Projects`. Close Editor, reopen the last project from the banner and verify that a missing scene produces an error without changing the last successful launch.
- Move a project folder. Use **Указать новый путь** to reconnect it. Verify the cover and previous launch date. Select the same folder again and verify there is one library entry.
- Build a second ZIP with a different version and install it from Hub. Open projects pinned to each version, repair one, then remove it. Verify the other version and both projects still exist.
- Rerun Setup with and without the sample and symbols. Cancel during installation, then retry. Check that failed or cancelled installs preserve the original files. Verify a standalone Runtime launch from the installed engine directory.
- Remove the installation in Windows Settings. Verify that project directories and an edited sample remain, and reinstall to the same folder.
