"""Validate the CP-only release candidate; never upload game references."""
import hashlib, json, os, sys, zipfile
from pathlib import Path
directory=Path(sys.argv[1])
archives=list(directory.glob("*.zip"))
if len(archives)!=1:
    raise SystemExit("expected exactly one Content Patcher archive")
archive=archives[0]
with zipfile.ZipFile(archive) as z:
    names=z.namelist()
    manifest_names=[n for n in names if n.endswith("/manifest.json") or n=="manifest.json"]
    if len(manifest_names)!=1:
        raise SystemExit("expected one manifest")
    manifest=json.loads(z.read(manifest_names[0]).decode("utf-8-sig"))
    if manifest["UniqueID"]!="Pathoschild.ContentPatcher" or manifest["EntryDll"]!="ContentPatcher.dll" or not manifest["Version"].endswith("-cp.1"):
        raise SystemExit("wrong candidate identity")
    dlls=[Path(n).name for n in names if n.lower().endswith(".dll")]
    if dlls != ["ContentPatcher.dll"]:
        raise SystemExit("unexpected bundled assembly")
    if z.testzip() is not None:
        raise SystemExit("bad archive")
(directory/"cp-receipt.json").write_text(json.dumps({"commit":os.environ.get("GITHUB_SHA"),"file":archive.name,"sha256":hashlib.sha256(archive.read_bytes()).hexdigest(),"device_qualified":False},indent=2)+"\n")
