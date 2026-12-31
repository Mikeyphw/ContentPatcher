"""Build/verify a CP-only prerelease receipt. No game or SMAPI refs may ship."""
import argparse
import hashlib
import json
import re
import stat
import zipfile
from pathlib import Path, PurePosixPath

VERSION = re.compile(r"[0-9]+\.[0-9]+\.[0-9]+-cp\.7\.[0-9]+\.g[0-9a-f]{12}\Z")
SHA = re.compile(r"[0-9a-f]{40}\Z")
ALLOWED = {".json", ".png", ".jpg", ".jpeg", ".gif", ".txt", ".md", ".pdb", ".dll", ".xml", ".tmx", ".tbin", ".xnb", ".csv", ".yml", ".yaml", ".html", ".css", ".svg"}
MAX_BYTES = 64 * 1024 * 1024

def require(ok, reason):
    if not ok:
        raise ValueError(reason)

def verify_archive(archive, version):
    require(VERSION.fullmatch(version), "invalid fork prerelease version")
    require(archive.stat().st_size <= MAX_BYTES, "oversized archive")
    with zipfile.ZipFile(archive) as z:
        entries = z.infolist()
        require(0 < len(entries) <= 4096 and sum(e.file_size for e in entries) <= MAX_BYTES, "archive limits")
        seen = set()
        files = {}
        for e in entries:
            n = e.filename.rstrip("/")
            p = PurePosixPath(n)
            require(n and "\\" not in n and not p.is_absolute() and ":" not in n and all(part not in ("", ".", "..") for part in n.split("/")), "unsafe path")
            key = n.casefold()
            require(key not in seen, "duplicate/case-colliding archive path")
            seen.add(key)
            require(not stat.S_ISLNK(e.external_attr >> 16) and not (e.flag_bits & 1), "symlink/encrypted member")
            if not e.is_dir():
                files[n] = e
        manifests = [n for n in files if PurePosixPath(n).name == "manifest.json"]
        require(len(manifests) == 1, "expected one mod manifest")
        manifest_name = manifests[0]
        prefix = manifest_name[:-len("manifest.json")]
        require(prefix.count("/") <= 1 and all(n.startswith(prefix) for n in files), "not a single mod root")
        dll = prefix + "ContentPatcher.dll"
        require(dll in files and [n for n in files if n.lower().endswith(".dll")] == [dll], "unexpected bundled assembly")
        for n, e in files.items():
            suffix = PurePosixPath(n).suffix.lower()
            require(suffix in ALLOWED or PurePosixPath(n).name.lower() in ("license", "readme"), "unexpected archive member: " + n)
            if n != dll:
                with z.open(e) as f:
                    require(f.read(2) != b"MZ", "unexpected executable payload")
        manifest = json.loads(z.read(manifest_name).decode("utf-8-sig"))
        require(manifest.get("UniqueID") == "Pathoschild.ContentPatcher" and manifest.get("EntryDll") == "ContentPatcher.dll" and manifest.get("Version") == version, "wrong mod identity/version")
        require(manifest.get("UpdateKeys") == ["GitHub:Mikeyphw/ContentPatcher"], "wrong update channel")
        require(z.read(dll)[:2] == b"MZ" and z.testzip() is None, "invalid binary/archive")
    return hashlib.sha256(archive.read_bytes()).hexdigest()

def make_receipt(directory, version, commit, public_run, trusted_run):
    require(SHA.fullmatch(commit) and version.endswith(".g" + commit[:12]), "commit/version mismatch")
    require(public_run > 0 and trusted_run > 0, "missing qualification runs")
    archives = list(directory.glob("*.zip"))
    require(len(archives) == 1, "expected exactly one Content Patcher archive")
    archive = archives[0]
    digest = verify_archive(archive, version)
    final = directory / ("ContentPatcher-" + version + ".zip")
    if archive != final:
        archive.rename(final)
    receipt = {"schema": 2, "repository": "Mikeyphw/ContentPatcher", "commit": commit, "version": version,
               "file": final.name, "sha256": digest, "qualifications": {"public": public_run, "trusted": trusted_run},
               "native_hook_protocol": 1, "device_qualified": False}
    (directory / "cp-receipt.json").write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")
    return receipt

if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("directory", type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--public-run", type=int, required=True)
    parser.add_argument("--trusted-run", type=int, required=True)
    a = parser.parse_args()
    try:
        print(json.dumps(make_receipt(a.directory, a.version, a.commit, a.public_run, a.trusted_run)))
    except (ValueError, OSError, zipfile.BadZipFile) as ex:
        raise SystemExit(str(ex)) from ex
