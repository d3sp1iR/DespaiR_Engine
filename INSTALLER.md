# DespaiR Engine installer

The installer is a Windows x64 WPF GUI bootstrapper. It needs Windows x64, network access to GitHub for checks and updates, and write access to the installation directory. The published installer includes .NET; users do not need to install .NET separately. It creates a `DespaiR Engine.lnk` shortcut on the user's desktop after a successful installation/update; an existing shortcut is preserved.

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

## Usage

```text
DespaiR.Installer.exe [--check | --update | --launch] [--install-dir PATH]
```

* With no arguments, the graphical window lets you select an installation folder, install/update and launch the Hub. Put `DespaiR-Engine-win-x64.zip` beside the installer for the primary offline/local installation mode. The chosen folder is remembered after a successful install.
* CLI modes never prompt: `--check` reports the installed version; `--update` installs without launching; `--launch` launches the installed Hub without accessing the network; `--uninstall` removes manifest-managed files, while `--uninstall-hub` removes only Hub files and `--uninstall-version VERSION` removes only one side-by-side engine version. `--components hub,editor,runtime` selects package components and `--no-shortcut` disables the optional desktop shortcut.
* `--install-dir PATH` overrides `%LocalAppData%\DespaiR Engine`; its `version.txt` is used instead of the default one. If this is the only flag, the installer checks, installs or updates if needed, then launches without prompting.
* `--help` shows usage. Errors return exit code 1; success returns 0.

The installer prefers the stable local asset `DespaiR-Engine-win-x64.zip` beside Setup. If it is absent, it attempts the latest GitHub release asset; private/unavailable GitHub therefore does not prevent local installation. The package must contain Hub, Editor and Runtime executables. A SHA-256 digest is recorded in `install-manifest.json`; this is an integrity record, not a cryptographic signature or authenticity proof.

The installed layout is `Hub/` and `Engines/<version>/win-x64/`; versions are installed side-by-side. A per-installation mutex prevents concurrent operations, cancellation is honored during package I/O, and writable-directory/free-space checks run before installation. The manifest records selected components and managed files. A directory without a manifest, a damaged manifest, or an unlisted file is refused, so user data is not deleted. Uninstall deletes only manifest-listed files and empty managed directories, preserving project files. The Hub is launched rather than the Runtime.
