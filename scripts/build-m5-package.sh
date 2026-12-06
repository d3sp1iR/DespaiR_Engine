#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
CONFIG="${CONFIGURATION:-Release}"
RID="${RUNTIME_IDENTIFIER:-win-x64}"
VERSION="${1:-${VERSION:-}}"
OUTPUT_DIR="${OUTPUT_DIR:-$ROOT_DIR/Builds/m5}"
WORK_DIR="$OUTPUT_DIR/.work"
PACKAGE_NAME="DespaiR-Engine-${RID}.zip"

if [[ -z "$VERSION" ]]; then
  VERSION="$(git -C "$ROOT_DIR" describe --tags --always --dirty 2>/dev/null || true)"
fi
if [[ -z "$VERSION" ]]; then VERSION="0.1.0"; fi
# The installer uses the version as a directory name. Do not emit path separators.
if [[ ! "$VERSION" =~ ^[A-Za-z0-9][A-Za-z0-9._+-]*$ ]]; then
  echo "Invalid version '$VERSION': use only letters, numbers, '.', '_', '+', and '-'." >&2
  exit 2
fi
if [[ "$RID" != "win-x64" ]]; then
  echo "This package format is Windows x64 only (RUNTIME_IDENTIFIER must be win-x64)." >&2
  exit 2
fi

command -v dotnet >/dev/null || { echo "dotnet SDK is required." >&2; exit 2; }
command -v python3 >/dev/null || { echo "python3 is required to create the manifest and ZIP." >&2; exit 2; }

rm -rf "$WORK_DIR"
mkdir -p "$WORK_DIR" "$OUTPUT_DIR"

UPDATE_KEY="${DESPAIR_RELEASE_SIGNING_KEY:-}"
UPDATE_OPTIONS=()
if [[ -n "$UPDATE_KEY" ]]; then
  command -v openssl >/dev/null || { echo "OpenSSL is required to sign network releases." >&2; exit 2; }
  if [[ ! "$VERSION" =~ ^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ ]]; then
    echo "Network releases require a version such as 0.1.7." >&2
    exit 2
  fi
  openssl rsa -in "$UPDATE_KEY" -pubout -out "$WORK_DIR/update-public.pem"
  if ! cmp -s "$WORK_DIR/update-public.pem" "$ROOT_DIR/release/DespaiR-release-public.pem"; then
    echo "The signing key does not match the repository release public key." >&2
    exit 2
  fi
  UPDATE_OPTIONS+=("-p:DespairUpdatePublicKey=$WORK_DIR/update-public.pem")
fi

publish() {
  local project="$1" name="$2"
  local out="$WORK_DIR/$name"
  echo "Publishing $name ($RID)..."
  dotnet publish "$ROOT_DIR/src/$project/$project.csproj" -m:1 \
    -c "$CONFIG" -r "$RID" --self-contained true \
    -p:PublishSingleFile=false -p:DebugType=portable -p:DebugSymbols=true \
    -o "$out"
}

# Keep Editor and Runtime unpacked: MonoGame DesktopGL ships native files which
# must remain beside the executable on Windows.
publish DespaiR.Hub Hub
publish DespaiR.Editor Editor
publish DespaiR.Runtime Runtime

echo "Publishing Installer (single-file)..."
dotnet publish "$ROOT_DIR/src/DespaiR.Installer/DespaiR.Installer.csproj" -m:1 \
  -c "$CONFIG" -r "$RID" --self-contained true \
  -p:PublishProfile=win-x64-singlefile "${UPDATE_OPTIONS[@]}" -p:DebugType=None -p:DebugSymbols=false \
  -o "$WORK_DIR/Installer"

DESPAIR_REPOSITORY="$ROOT_DIR" python3 - "$WORK_DIR" "$WORK_DIR" "$VERSION" "$RID" "$PACKAGE_NAME" <<'PY'
import hashlib
import json
import os
import shutil
import sys
import zipfile
from pathlib import Path

work, output, version, rid, package_name = map(Path, sys.argv[1:])
version = str(version)
rid = str(rid)
output = Path(output)
package_dir = work / "package"
if package_dir.exists():
    shutil.rmtree(package_dir)
package_dir.mkdir()

# The installer expects package files at the archive root. It later fans shared
# files out into Hub/ and Engines/<version>/win-x64.
for source_name, exe_name in [
    ("Hub", "DespaiR.Hub.exe"),
    ("Editor", "DespaiR.Editor.exe"),
    ("Runtime", "DespaiR.Runtime.exe"),
]:
    source = work / source_name
    executable = source / exe_name
    if not executable.exists():
        raise SystemExit(f"Publish did not produce {exe_name} in {source}")
    shutil.copy2(executable, package_dir / exe_name)
    for item in source.rglob("*"):
        if item.is_dir() or item == executable:
            continue
        relative = item.relative_to(source)
        # Keep the three launchers flat and retain every self-contained publish's
        # native/runtime payload in its own directory. Different DesktopGL
        # publishes can contain same-named but different native files.
        target = package_dir / (source_name / relative)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(item, target)

root = Path(os.environ["DESPAIR_REPOSITORY"])
shutil.copy2(root / "INSTALLER.md", package_dir / "Hub" / "INSTALLER.md")
(package_dir / "Hub" / "hub-version.txt").write_text(version + "\n", encoding="utf-8")
sample = package_dir / "Sample"
(sample / "Scenes").mkdir(parents=True)
shutil.copy2(root / "src/DespaiR.Runtime/Scenes/start.scene.json", sample / "Scenes/start.scene.json")
(sample / "project.json").write_text(json.dumps({
    "format": "despair.project", "version": 1, "name": "Isometric Demo",
    "engineVersion": version, "startScene": "Scenes/start.scene.json",
}, indent=2) + "\n", encoding="utf-8")

manifest_path = package_dir / "distribution-manifest.json"
files = []
for item in sorted(package_dir.rglob('*'), key=lambda p: p.as_posix().lower()):
    if item == manifest_path or not item.is_file():
        continue
    relative = item.relative_to(package_dir).as_posix()
    digest = hashlib.sha256(item.read_bytes()).hexdigest()
    files.append({"path": relative, "size": item.stat().st_size, "sha256": digest})

manifest = {
    "product": "DespaiR Engine",
    "build": os.environ.get("BUILD_NUMBER") or os.environ.get("GITHUB_SHA") or "local",
    "version": version,
    "os": "windows",
    "architecture": "x64",
    "entrypoint": "DespaiR.Hub.exe",
    "components": files,
}
manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
(package_dir / "version.txt").write_text(version + "\n", encoding="utf-8")

zip_path = output / package_name
if zip_path.exists():
    zip_path.unlink()
with zipfile.ZipFile(zip_path, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as archive:
    for item in sorted(package_dir.rglob('*'), key=lambda p: p.as_posix().lower()):
        if item.is_file():
            archive.write(item, item.relative_to(package_dir).as_posix())
print(f"Created {zip_path}")
PY

"$ROOT_DIR/scripts/validate-m5-package.sh" "$WORK_DIR/$PACKAGE_NAME"
if [[ -n "$UPDATE_KEY" ]]; then
  python3 - "$WORK_DIR/$PACKAGE_NAME" "$VERSION" "$WORK_DIR/despair-release-win-x64.json" "${DESPAIR_RELEASE_SUMMARY:-}" <<'PY_SIGN'
import hashlib
import json
import sys
from pathlib import Path

package, version, destination, notes = sys.argv[1:]
package = Path(package)
with package.open("rb") as stream:
    digest = hashlib.file_digest(stream, "sha256").hexdigest()
Path(destination).write_text(json.dumps({
    "schema": 1, "version": version, "platform": "win-x64",
    "package": package.name, "size": package.stat().st_size, "sha256": digest,
    "projectFormat": 1, "notes": notes[:2000],
}, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
PY_SIGN
  openssl dgst -sha256 -sign "$UPDATE_KEY" -out "$WORK_DIR/despair-release-win-x64.json.sig" "$WORK_DIR/despair-release-win-x64.json"
  openssl dgst -sha256 -verify "$WORK_DIR/update-public.pem" -signature "$WORK_DIR/despair-release-win-x64.json.sig" "$WORK_DIR/despair-release-win-x64.json"
  mv -f "$WORK_DIR"/despair-release-win-x64.json{,.sig} "$OUTPUT_DIR/"
  cp "$WORK_DIR/update-public.pem" "$OUTPUT_DIR/DespaiR-release-public.pem"
else
  rm -f "$OUTPUT_DIR"/despair-release-win-x64.json{,.sig} "$OUTPUT_DIR/DespaiR-release-public.pem"
fi
mv -f "$WORK_DIR/$PACKAGE_NAME" "$OUTPUT_DIR/$PACKAGE_NAME"
cp "$WORK_DIR/Installer/DespaiR.Installer.exe" "$OUTPUT_DIR/DespaiR-Installer-win-x64.exe"
echo "Installer: $OUTPUT_DIR/DespaiR-Installer-win-x64.exe"
echo "Package:   $OUTPUT_DIR/$PACKAGE_NAME"
