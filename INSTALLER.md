# DespaiR Engine installer

The installer is a Windows x64 console bootstrapper. It needs Windows x64, network access to GitHub for checks and updates, and write access to the installation directory. The published bootstrapper includes .NET; users do not need to install .NET separately.

## Build and publish

With the .NET 10 SDK, on Linux or Windows:

```sh
dotnet build src/DespaiR.Installer/DespaiR.Installer.csproj
dotnet publish src/DespaiR.Installer/DespaiR.Installer.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o ./installer-publish
```

Run `installer-publish/DespaiR.Installer.exe` on Windows. Keep the installer outside the installation directory.

## Usage

```text
DespaiR.Installer.exe [--check | --update | --launch] [--install-dir PATH]
```

* With no arguments (the double-click case), an interactive menu offers **Install or update**, **Launch**, **Check for updates**, and **Exit**. Errors pause before returning to the menu.
* CLI modes never prompt: `--check` reports installed and latest versions without modifying files or launching; `--update` installs or updates without launching; `--launch` launches the installed runtime without accessing the network.
* `--install-dir PATH` overrides `%LocalAppData%\DespaiR Engine`; its `version.txt` is used instead of the default one. If this is the only flag, the installer checks, installs or updates if needed, then launches without prompting.
* `--help` shows usage. Errors return exit code 1; success returns 0.

The installer selects the most recently published non-draft, non-prerelease GitHub release whose tag ends in `-demo`, and compares its tag exactly with `version.txt`. It requires the stable asset name `DespaiR-Engine-win-x64.zip`: a valid ZIP containing `DespaiR.Runtime.exe` at its root. If the newest matching release lacks that asset, installation fails rather than falling back to an older version. GitHub API rate limits, offline operation, an invalid or unsafe archive, or insufficient disk space can prevent an update. Downloads use HTTPS but no independent signature or checksum is verified.

Before replacing an installation, the installer validates the ZIP and records its files in `install-manifest.json`. A directory without a manifest, a damaged manifest, or any file not listed in the previous manifest is refused, so user data is not deleted. The previous installation is retained until the new staged directory is successfully moved into place; if replacement fails, rollback is attempted and the old version remains available. Close the runtime before updating. Each directory rename is atomic, but interruption or failed rollback can leave a `.despair-backup-*` directory that must be restored manually. Avoid concurrent installer instances and keep personal data outside the managed installation directory. Files listed in the manifest are treated as installer-owned and replaced, including any modifications to them. Older installations without a manifest must be backed up and migrated to a separate empty directory.
