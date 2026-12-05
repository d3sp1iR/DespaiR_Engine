#!/usr/bin/env bash
set -euo pipefail
PACKAGE="${1:?Usage: scripts/validate-m5-package.sh path/to/DespaiR-Engine-win-x64.zip}"
command -v python3 >/dev/null || { echo "python3 is required." >&2; exit 2; }
python3 - "$PACKAGE" <<'PY'
import json, sys, zipfile
from pathlib import PurePosixPath

path = sys.argv[1]
required = {"DespaiR.Hub.exe", "DespaiR.Editor.exe", "DespaiR.Runtime.exe", "distribution-manifest.json", "version.txt"}
with zipfile.ZipFile(path) as archive:
    names = archive.namelist()
    normalized = [n.replace('\\', '/') for n in names]
    if len(normalized) != len(set(normalized)):
        raise SystemExit("Package contains duplicate entries.")
    for name in normalized:
        p = PurePosixPath(name)
        if p.is_absolute() or '..' in p.parts or name.startswith('/'):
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
    for exe in required - {'distribution-manifest.json', 'version.txt'}:
        if exe not in listed:
            raise SystemExit(f"Manifest does not list {exe}.")
print(f"Validated {path}")
PY
