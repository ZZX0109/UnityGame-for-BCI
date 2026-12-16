"""Check one locked Neuralife checkout without writing to its project or scanning personal traces."""
import argparse, collections, hashlib, json, re, subprocess
from pathlib import Path

def audit(root,editor):
    root = Path(root)
    def git(*args):
        return subprocess.check_output(["git", "--no-optional-locks","-c","core.quotePath=false", "-C", str(root), *args],
                                       encoding="utf8", errors="replace").strip()
    def read(f):
        return (root / f).read_text(encoding="utf-8-sig", errors="replace")
    guid = re.compile(r"^guid: ([0-9a-f]{32})", re.M)
    metas = collections.defaultdict(list)
    scripts = set()
    missing = []
    asm = collections.defaultdict(list)
    # Limit to tracked assets, excluding imports generated under Library.
    files = set(git("ls-files", "--", "Assets", "Packages", "ProjectSettings").splitlines())
    for f in sorted(files):
        if f.startswith("Assets/") and f.endswith((".cs", ".unity", ".prefab", ".asmdef")) and f+".meta" not in files:
            missing.append(f)
        if f.endswith(".meta") and (root/f).exists():
            m = guid.search(read(f))
            if m:
                metas[m[1]].append(f)
                if f.endswith((".cs.meta",".dll.meta")):
                    scripts.add(m[1])
        if f.endswith(".asmdef") and (root/f).exists():
            asm[json.loads(read(f))["name"]].append(f)
    scenes = sorted(f for f in files if f.endswith(".unity") and not f.startswith('"'))
    enabled = re.findall(r"- enabled: 1\s+path: ([^\n]+)\s+guid: (\w+)",read("ProjectSettings/EditorBuildSettings.asset"))
    refs = collections.defaultdict(set)
    for scene in scenes:
        for g in re.findall(r"m_Script: \{[^}]*guid: (\w+)",read(scene)):
            if g not in scripts: refs[g].add(scene)
    if refs:
        import itertools
        builtin=Path(editor).parent/"Data/Resources/PackageManager/BuiltInPackages"
        for meta in itertools.chain((root/"Library/PackageCache").rglob("*.meta"),builtin.rglob("*.meta")):
            if not meta.name.endswith((".cs.meta",".dll.meta")): continue
            m = guid.search(meta.read_text(encoding="utf8", errors="replace"))
            if m: refs.pop(m[1],None)
            if not refs: break
    lock = json.loads(read("Packages/packages-lock.json"))["dependencies"]
    head = git("rev-parse", "HEAD")
    return dict(project=str(root), branch=git("branch","--show-current"), head=head,
        status=git("status","--short","--branch"),unity=read("ProjectSettings/ProjectVersion.txt").splitlines()[0].split()[-1],
        packages={k:v["version"] for k,v in lock.items() if k in ("com.unity.xr.hands","com.unity.inputsystem","com.unity.xr.openxr","com.unity.xr.management")},
        lockSha256=hashlib.sha256((root/"Packages/packages-lock.json").read_bytes()).hexdigest(),
        scenes=scenes, enabled=[s for s,_ in enabled], invalidBuildRefs=[s for s,g in enabled if s+".meta" not in metas[g]],
        missingMeta=missing, duplicateGuid={g:v for g,v in metas.items() if len(v)>1},
        duplicateAsmdef={k:v for k,v in asm.items() if len(v)>1},
        unresolvedScriptGuids={k:sorted(v) for k,v in refs.items()})

if __name__=="__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("project", type=Path)
    parser.add_argument("evidence", type=Path)
    parser.add_argument("--editor",default="D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe")
    args=parser.parse_args()
    data=audit(args.project.resolve(),args.editor)
    args.evidence.write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf8')
    print(data["branch"], data["head"][:10], data["unity"], len(data["scenes"]),
          {k:len(data[k]) for k in ("missingMeta","invalidBuildRefs","duplicateGuid","duplicateAsmdef","unresolvedScriptGuids")})
