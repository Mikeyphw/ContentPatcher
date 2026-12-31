"""Stable upstream rehearsal and guarded PR publication. Never writes main."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile

ROOT = Path(__file__).resolve().parents[1]
FORK = "Mikeyphw/ContentPatcher"
UPSTREAM = "Pathoschild/StardewMods"
SHA = re.compile(r"[0-9a-f]{40}")
IMPORT = re.compile(r"using [A-Za-z_][A-Za-z0-9_.]*;")
VERSION = re.compile(r"<Version>([0-9]+\.[0-9]+\.[0-9]+)</Version>")

def run(cwd, *args, check=True):
    return subprocess.run(args, cwd=cwd, check=check, text=True, stdout=subprocess.PIPE, stderr=subprocess.PIPE)

def git(cwd, *args, check=True):
    return run(cwd, "git", "-c", "core.hooksPath=/dev/null", "-c", "core.autocrlf=false", *args, check=check)

def output(cwd, *args):
    return git(cwd, *args).stdout.strip()

def api(path):
    return json.loads(run(ROOT, "gh", "api", path).stdout)

def protected(path, policy):
    return (any(path.startswith(p) for p in policy["protected_prefixes"])
            or path in policy["protected_names"]
            or any(path.endswith(s) for s in policy["protected_suffixes"])
            or any(path.startswith(p) for p in policy["fork_owned_prefixes"])
            or path == "ContentPatcher/manifest.json")

def additive_imports(base, ours, theirs):
    """Only simple unconditional top-of-file using additions; never change body or delete imports."""
    def parse(value):
        lines = value.splitlines(keepends=True)
        imports = []
        for line in lines:
            if not IMPORT.fullmatch(line.rstrip("\r\n")):
                break
            imports.append(line)
        return imports, lines[len(imports):]
    b, body = parse(base)
    o, obody = parse(ours)
    t, tbody = parse(theirs)
    if not b or body != obody or body != tbody or len(set(b)) != len(b):
        return None
    if [x for x in o if x in b] != b or [x for x in t if x in b] != b:
        return None
    if len(set(o)) != len(o) or len(set(t)) != len(t):
        return None
    return "".join(o + [x for x in t if x not in o] + body)

def resolve(cwd, policy, receipt):
    raw = output(cwd, "ls-files", "--unmerged")
    paths = {}
    for row in raw.splitlines():
        meta, path = row.split("\t", 1)
        mode, blob, stage = meta.split()
        paths.setdefault(path, {})[stage] = (mode, blob)
    for path, stages in paths.items():
        if protected(path, policy) or not path.endswith(".cs") or set(stages) != {"1","2","3"}:
            continue
        if any(mode != "100644" for mode, _ in stages.values()):
            continue
        # Do not operate on quoted, unusual or traversal paths.
        if not re.fullmatch(r"[A-Za-z0-9_./-]+", path) or ".." in Path(path).parts:
            continue
        blobs = [stages[s][1] for s in ("1","2","3")]
        raw_blobs = [subprocess.check_output(["git","cat-file","blob",blob],cwd=cwd) for blob in blobs]
        if any(b"\r" in blob or b"\0" in blob for blob in raw_blobs):
            continue
        try:
            content = [blob.decode("utf-8") for blob in raw_blobs]
        except UnicodeError:
            continue
        value = additive_imports(*content)
        if value is None:
            continue
        target = cwd / path
        if target.is_symlink() or not target.is_file():
            continue
        target.write_text(value, encoding="utf-8", newline="")
        git(cwd, "--literal-pathspecs", "add", "--", path)
        result = output(cwd, "rev-parse", ":" + path)
        receipt["resolutions"].append({"path":path,"base":blobs[0],"fork":blobs[1],"upstream":blobs[2],"result":result,"strategy":"additive-simple-csharp-usings"})
    return not output(cwd, "ls-files", "--unmerged")

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--publish", action="store_true")
    parser.add_argument("--develop", action="store_true")
    parser.add_argument("--report", required=True)
    args = parser.parse_args()
    receipt = {"status":"REFUSED","resolutions":[],"remote_actions":[]}
    try:
        policy = json.loads((ROOT / "cp-fork/ownership.json").read_text())
        prior = json.loads((ROOT / "cp-fork/upstream.json").read_text())
        base = output(ROOT,"rev-parse","HEAD")
        if args.publish and (args.develop or os.environ.get("GITHUB_REPOSITORY") != FORK
                             or os.environ.get("GITHUB_REF") != "refs/heads/main"):
            raise RuntimeError("publication requires the trusted fork main workflow")
        if prior["repository"] != UPSTREAM or not SHA.fullmatch(prior["commit"]):
            raise RuntimeError("invalid provenance")
        if api("repos/" + UPSTREAM)["id"] != prior["repository_id"]:
            raise RuntimeError("upstream identity changed")
        if output(ROOT,"rev-parse",prior["commit"]+"^{tree}") != prior["tree"]:
            raise RuntimeError("recorded upstream tree changed")
        git(ROOT,"merge-base","--is-ancestor",prior["commit"],base)
        mirror = api("repos/"+FORK+"/git/ref/heads/upstream-mirror")["object"]["sha"]
        git(ROOT,"fetch","--no-tags","https://github.com/"+FORK+".git","refs/heads/upstream-mirror")
        if output(ROOT,"rev-parse","FETCH_HEAD") != mirror:
            raise RuntimeError("mirror moved during fetch")
        git(ROOT,"merge-base","--is-ancestor",prior["commit"],mirror)
        receipt["mirror"]=mirror
        branch = "develop" if args.develop else "stable"
        git(ROOT,"fetch","--no-tags","https://github.com/"+UPSTREAM+".git","refs/heads/"+branch)
        upstream = output(ROOT,"rev-parse","FETCH_HEAD")
        receipt.update(base=base,upstream=upstream,branch=branch)
        if not args.develop:
            git(ROOT,"merge-base","--is-ancestor",prior["commit"],upstream)
            git(ROOT,"merge-base","--is-ancestor",mirror,upstream)
        if upstream == prior["commit"]:
            receipt["status"]="UP_TO_DATE"
            return
        version = VERSION.search(output(ROOT,"show",upstream+":ContentPatcher/ContentPatcher.csproj"))
        if not version:
            raise RuntimeError("unexpected Content Patcher version syntax")
        version = version.group(1)
        if tuple(map(int,version.split("."))) < tuple(map(int,prior["content_patcher_version"].split("."))):
            raise RuntimeError("upstream version rollback")
        changes = git(ROOT,"diff","--name-only","-z",prior["commit"],upstream).stdout.rstrip("\0").split("\0")
        if any(not re.fullmatch(r"[A-Za-z0-9_ .@/+-]+", path) or ".." in Path(path).parts for path in changes):
            raise RuntimeError("unusual upstream path requires review")
        # Protected changes are visible in rehearsal but must not be published automatically.
        project = "ContentPatcher/ContentPatcher.csproj"
        def version_only(path):
            if path != project:
                return False
            old = output(ROOT,"show",prior["commit"]+":"+path)
            new = output(ROOT,"show",upstream+":"+path)
            return bool(VERSION.search(old) and VERSION.search(new) and VERSION.sub("<Version>VERSION</Version>", old) == VERSION.sub("<Version>VERSION</Version>", new))
        receipt["protected_changes"] = [path for path in changes if protected(path,policy) and not version_only(path)]
        # Do not invoke Git merge for new attributes, submodules, or workflow/config changes.
        if receipt["protected_changes"]:
            receipt["status"]="REVIEW_PROTECTED"
            return
        with tempfile.TemporaryDirectory() as temp:
            candidate = Path(temp)/"candidate"
            git(ROOT,"worktree","add","--detach",str(candidate),base)
            try:
                merge=git(candidate,"-c","user.name=CP Sync","-c","user.email=cp-sync@users.noreply.github.com","merge","--no-commit","--no-ff",upstream,check=False)
                if merge.returncode and not output(candidate,"ls-files","--unmerged"):
                    raise RuntimeError("merge failed without ordinary conflicts")
                if not resolve(candidate,policy,receipt):
                    receipt["conflicts"]=output(candidate,"ls-files","--unmerged")
                    receipt["status"]="REVIEW_CONFLICT"
                    return
                if args.develop:
                    receipt["status"]="DEVELOP_REHEARSED"
                    receipt["tree"]=output(candidate,"write-tree")
                    return
                provenance=dict(prior,commit=upstream,tree=output(candidate,"rev-parse",upstream+"^{tree}"),content_patcher_version=version)
                (candidate/"cp-fork/upstream.json").write_text(json.dumps(provenance,indent=2)+"\n")
                git(candidate,"add","--","cp-fork/upstream.json")
                git(candidate,"-c","user.name=CP Sync","-c","user.email=cp-sync@users.noreply.github.com","commit","-m","sync: upstream stable "+version)
                head=output(candidate,"rev-parse","HEAD")
                tree=output(candidate,"rev-parse","HEAD^{tree}")
                if output(candidate,"show","-s","--format=%P",head).split() != [base,upstream]:
                    raise RuntimeError("unexpected merge parents")
                receipt.update(head=head,tree=tree,status="REHEARSED")
                if not args.publish:
                    return
                # Refuse if main moved, GitHub settings aren't provably protected, or a PR already exists.
                remote=api("repos/"+FORK+"/git/ref/heads/main")["object"]["sha"]
                if remote != base:
                    raise RuntimeError("main moved; re-run")
                repo=api("repos/"+FORK)
                if not repo.get("allow_auto_merge") or not repo.get("allow_merge_commit"):
                    raise RuntimeError("merge configuration not enabled")
                checks=api("repos/"+FORK+"/branches/main/protection/required_status_checks")
                contexts=set(checks.get("contexts",[]))|{x["context"] for x in checks.get("checks",[])}
                if not checks.get("strict") or policy["required_check"] not in contexts:
                    raise RuntimeError("strict required CI unverified")
                if not api("repos/"+FORK+"/branches/main/protection/enforce_admins").get("enabled"):
                    raise RuntimeError("administrator enforcement unverified")
                # The independent workflow token advances the mirror without firing upstream workflows.
                mirror_token = os.environ.get("CP_MIRROR_TOKEN","")
                if not mirror_token or mirror_token == os.environ.get("GH_TOKEN"):
                    raise RuntimeError("separate mirror and PR tokens required")
                if api("repos/"+FORK+"/git/ref/heads/upstream-mirror")["object"]["sha"] != mirror:
                    raise RuntimeError("mirror moved; re-run")
                if upstream != mirror:
                    env = dict(os.environ, GH_TOKEN=mirror_token)
                    subprocess.run(["git","-c","credential.helper=!gh auth git-credential","push","https://github.com/"+FORK+".git",upstream+":refs/heads/upstream-mirror"],cwd=ROOT,env=env,check=True,capture_output=True,text=True)
                    if api("repos/"+FORK+"/git/ref/heads/upstream-mirror")["object"]["sha"] != upstream:
                        raise RuntimeError("mirror publication not verified")
                    receipt["remote_actions"].append("upstream-mirror advanced")
                name="sync/stable-"+upstream[:12]+"-"+base[:12]
                existing=json.loads(run(ROOT,"gh","pr","list","--repo",FORK,"--head",name,"--state","all","--json","number,state,headRefOid").stdout)
                if existing:
                    receipt.update(status="PR_ALREADY_EXISTS",existing=existing)
                    return
                # The workflow checkout deliberately has no credentials: use gh's scoped credential helper.
                git(candidate,"-c","credential.helper=!gh auth git-credential","push","https://github.com/"+FORK+".git",head+":refs/heads/"+name)
                receipt["remote_actions"].append("candidate branch pushed")
                url=run(ROOT,"gh","pr","create","--repo",FORK,"--base","main","--head",name,"--title","Sync Content Patcher "+version,"--body","Verified upstream "+upstream+"; candidate "+head+"; tree "+tree).stdout.strip()
                receipt["remote_actions"].append(url)
                run(ROOT,"gh","pr","merge",url,"--auto","--merge","--match-head-commit",head)
                receipt.update(status="AUTO_MERGE_REQUESTED",pr=url)
            finally:
                git(ROOT,"worktree","remove","--force",str(candidate),check=False)
    except (OSError,RuntimeError,ValueError,KeyError,subprocess.SubprocessError) as exc:
        receipt["error"]=str(exc)
        raise
    finally:
        Path(args.report).write_text(json.dumps(receipt,indent=2)+"\n")

if __name__ == "__main__":
    main()
