#!/usr/bin/env python3
"""Check the browser extension's manifest and zip it for a release.

Usage: python3 scripts/package-extension.py <out.zip> [version, e.g. 1.0.1 or 1.0.1-rc.1]

Fails if the manifest asks for more than the extension is meant to need, so a pull request can't widen its
permissions by accident. With a version, the zip's manifest gets it (a pre-release suffix is dropped, since
browsers only accept numbers and dots). The zip has the same bytes for the same input.
"""
import json
import re
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent / "extension"
ALLOWED_PERMISSIONS = {"activeTab", "storage"}
ALLOWED_HOSTS = {"https://getovi.link/*"}
ALLOWED_OPTIONAL_HOSTS = {"https://*/*", "http://localhost/*", "http://127.0.0.1/*"}
FILES = ["manifest.json", "popup.html", "popup.css", "popup.js", "lib.js"]


def check(manifest: dict) -> None:
    problems = []
    if manifest.get("manifest_version") != 3:
        problems.append("manifest_version must be 3")
    if set(manifest.get("permissions", [])) - ALLOWED_PERMISSIONS:
        problems.append(f"permissions beyond {sorted(ALLOWED_PERMISSIONS)}: {manifest.get('permissions')}")
    if set(manifest.get("host_permissions", [])) - ALLOWED_HOSTS:
        problems.append(f"host_permissions beyond {sorted(ALLOWED_HOSTS)}: {manifest.get('host_permissions')}")
    if set(manifest.get("optional_host_permissions", [])) - ALLOWED_OPTIONAL_HOSTS:
        problems.append(f"optional_host_permissions beyond {sorted(ALLOWED_OPTIONAL_HOSTS)}")
    for key in ("background", "content_scripts", "web_accessible_resources", "externally_connectable", "optional_permissions"):
        if key in manifest:
            problems.append(f"'{key}' isn't needed; the popup does everything")
    csp = manifest.get("content_security_policy", {}).get("extension_pages", "")
    if "script-src 'self'" not in csp or "unsafe" in csp:
        problems.append("the extension-pages CSP must be script-src 'self' with nothing unsafe")
    for html in ROOT.glob("*.html"):
        text = html.read_text(encoding="utf-8")
        if re.search(r"<script(?![^>]*\bsrc=)", text) or re.search(r"\son\w+\s*=", text):
            problems.append(f"{html.name} has an inline script or event handler")
        if re.search(r"(?:src|href)=[\"']https?://(?!getovi\.link)", text):
            problems.append(f"{html.name} loads something from another site")
    if problems:
        raise SystemExit("error: " + "\n       ".join(problems))


def main(argv: list[str]) -> int:
    if len(argv) not in (2, 3):
        print(__doc__, file=sys.stderr)
        return 2
    manifest = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))
    check(manifest)
    if len(argv) == 3:
        match = re.fullmatch(r"(\d+\.\d+\.\d+)(?:-[0-9A-Za-z.-]+)?", argv[2])
        if not match:
            print(f"error: '{argv[2]}' is not a version like 1.0.1", file=sys.stderr)
            return 2
        manifest["version"] = match.group(1)
    icons = sorted(p.relative_to(ROOT).as_posix() for p in (ROOT / "icons").glob("*.png"))
    with zipfile.ZipFile(argv[1], "w", zipfile.ZIP_DEFLATED) as z:
        for name in FILES + icons:
            data = json.dumps(manifest, indent=2).encode() + b"\n" if name == "manifest.json" else (ROOT / name).read_bytes()
            info = zipfile.ZipInfo(name, (2026, 1, 1, 0, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            z.writestr(info, data)
    print(f"{argv[1]}: {len(FILES) + len(icons)} files, version {manifest['version']}")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
