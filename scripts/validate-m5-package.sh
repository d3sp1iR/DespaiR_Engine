#!/usr/bin/env bash
set -euo pipefail
PACKAGE="${1:?Usage: scripts/validate-m5-package.sh path/to/DespaiR-Engine-win-x64.zip}"
command -v python3 >/dev/null || { echo "python3 is required." >&2; exit 2; }
python3 - "$PACKAGE" <<'PY'
import hashlib, json, sys, zipfile
from pathlib import PurePosixPath

path = sys.argv[1]
required = {"DespaiR.Hub.exe", "DespaiR.Editor.exe", "DespaiR.Runtime.exe", "distribution-manifest.json", "version.txt"}
with zipfile.ZipFile(path) as archive:
    names = archive.namelist()
    normalized = [n.replace('\\', '/') for n in names]
    if len(normalized) != len(set(n.casefold() for n in normalized)):
        raise SystemExit("Package contains duplicate entries.")
    for name in normalized:
        p = PurePosixPath(name)
        if p.is_absolute() or any(not part or part.endswith(('.', ' ')) or ':' in part for part in name.split('/')):
            raise SystemExit(f"Unsafe package path: {name}")
    missing = required - set(normalized)
    if missing:
        raise SystemExit("Package is missing: " + ', '.join(sorted(missing)))
    try:
        manifest = json.loads(archive.read('distribution-manifest.json'))
    except Exception as exc:
        raise SystemExit(f"Invalid distribution-manifest.json: {exc}")
    if not manifest.get('version') or manifest.get('entrypoint') != 'DespaiR.Hub.exe':
        raise SystemExit("Manifest must contain a version and Hub entrypoint.")
    listed = {c.get('path'): c for c in manifest.get('components', [])}
    if set(normalized) != set(listed) | {'distribution-manifest.json', 'version.txt'}:
        raise SystemExit("Package contents do not match the manifest.")
    if archive.read('version.txt').decode().strip() != manifest['version']:
        raise SystemExit("Package version mismatch.")
    for name, item in listed.items():
        with archive.open(name) as stream:
            digest = hashlib.file_digest(stream, "sha256").hexdigest()
        if archive.getinfo(name).file_size != item.get("size") or digest != item.get("sha256"):
            raise SystemExit(f"Package checksum or size mismatch: {name}")
    if 'Sample/project.json' in listed:
        project = json.loads(archive.read('Sample/project.json'))
        if project['engineVersion'] != manifest['version'] or f"Sample/{project['startScene']}" not in listed:
            raise SystemExit("Sample project does not match the packaged engine version and scene.")

print(f"Validated {path}")
PY
