"""Require a clean, pinned A project, then archive changed Unity-generated files without undoing them."""
from pathlib import Path
import argparse,datetime,json,hashlib,re,shutil,subprocess,sys,os
from verify import digest,inspect,require,SCENE_ROOT
HOME=Path(__file__).resolve().parent
ROOT=HOME.parents[1]
QA=ROOT/"A-Sim-1229"
BRANCH="qa/neuralife-a-isolated-1229"
SCENE=SCENE_ROOT+"DailyTaskLab.unity"
TARGETS=["Assets","Packages","ProjectSettings"]
R5="Assets/VirtualHand/Experiments/R5Rehab12/Resources/Materials"
KEYS=("Assets/VirtualHand/Experiments/BareHandFreedom","Assets/VirtualHand/Scripts/Runtime/Interaction","Packages")

def git(*args):
    env=os.environ.copy()
    env["GIT_OPTIONAL_LOCKS"]="0"
    return subprocess.check_output(["git","-C",QA,"-c","core.quotepath=false",*args],env=env)
def query(*args):return git(*args).decode("utf8").strip()
def names(*args):return [name.decode("utf8") for name in git(*args).split(b"\0") if name]
def save(dest,obj):
    with dest.open("x",encoding="utf-8") as f:json.dump(obj,f,ensure_ascii=False,indent=2)
def load(file):return json.loads(file.read_text(encoding="utf-8-sig"))
def stamp():
    return datetime.datetime.now().astimezone().isoformat(timespec="seconds")
def local_state():
    return dict(branch=query("branch","--show-current"),sha=query("rev-parse","HEAD"),
                changes=names("diff","--name-only","-z","HEAD","--",*TARGETS),
                staged=names("diff","--cached","--name-only","-z","HEAD"),
                untracked={n:digest(QA/n) for n in names("ls-files","--others","--exclude-standard","-z","--",*TARGETS)})
def snapshot(dest,expected):
    require(not (QA/"Temp/UnityLockfile").exists(),"project busy")
    require(bool(re.fullmatch(r"[0-9a-f]{40}",expected)),"supply full Git SHA")
    state=local_state()
    require(state["branch"]==BRANCH and state["sha"]==expected,"source branch or SHA mismatch")
    require(not state["changes"] and not state["staged"],"tracked product, project settings or index changes: "+repr(state["changes"][:6]))
    unknown=[n for n in state["untracked"] if n!=R5+".meta" and not (n.startswith(R5+"/") and (n.endswith(".mat") or n.endswith(".mat.meta")))]
    require(not unknown,"untracked inputs require review: "+repr(unknown[:6]))
    versionfile=QA/"ProjectSettings/ProjectVersion.txt"
    require("m_EditorVersion: 2022.3.62f3c1" in versionfile.read_text(encoding="utf-8"),"Unity version changed")
    paths=names("ls-files","-z","--",*KEYS)
    require(SCENE in paths and SCENE_ROOT+"Editor/DailyTaskBuilder.cs" in paths,"missing tracked ADL scene or builder")
    scene=(QA/SCENE).read_text(encoding="utf-8")
    metrics=re.search(r"^\s*recordMetrics:\s*([01])\s*$",scene,re.M)
    state.update(snapshot_at=stamp(),project=str(QA),scene=SCENE,scene_recordMetrics=metrics.group(1) if metrics else "unknown",
                 tracked_inputs={name:digest(QA/name) for name in paths if (QA/name).is_file()})
    save(dest/"source.json",state)
    (dest/"base.txt").write_bytes((expected+"\n").encode("ascii"))
    (dest/"status.txt").write_bytes(git("status","--short","--branch"))
    (dest/"before.patch").write_bytes(git("diff","--binary","HEAD","--",*TARGETS))
    print("source",state["branch"],state["sha"],"files",len(state["tracked_inputs"]),"recordMetrics",state["scene_recordMetrics"])
def archive(dest):
    start=load(dest/"source.json")
    state=local_state()
    state.update(snapshot_at=stamp())
    (dest/"after.txt").write_bytes(git("status","--short","--branch"))
    backup=dest/"unity-output"
    backup.mkdir()
    changed=sorted(set(state["changes"])|{n for n,h in state["untracked"].items() if start["untracked"].get(n)!=h})
    state["backup"]={}
    for name in changed:
        src=(QA/name).resolve()
        require(src.is_relative_to(QA.resolve()),"unexpected source path")
        if src.suffix.lower() in {".keystore",".jks",".pem",".pfx",".key"}:raise ValueError("signing material excluded")
        if not src.is_file():continue
        path=backup/name
        path.parent.mkdir(exist_ok=True,parents=True)
        shutil.copy2(src,path)
        state["backup"][name]=digest(path)
        require(state["backup"][name]==digest(src),"source changed during archive")
    (backup/"change.patch").write_bytes(git("diff","--binary","HEAD","--",*TARGETS))
    state["input_drift"]=[n for n,h in start["tracked_inputs"].items() if not (QA/n).is_file() or digest(QA/n)!=h]
    state["input_drift"]+=[n for n,h in start["untracked"].items() if state["untracked"].get(n)!=h]
    state["review"]=[n for n in changed if not (n.startswith(("Assets/XR/","Assets/Resources/PICO","Assets/Resources/PXR","Assets/Plugins/Android/","Assets/Resources/OpenXR","Assets/StreamingAssets/UnityServices")) or n=="ProjectSettings/ProjectSettings.asset")]
    save(dest/"after.json",state)
    print("after",len(changed),"files archived, check after.json")
    require(start["sha"]==state["sha"] and start["branch"]==state["branch"] and not state["staged"],"revision changed during build")
    require(not state["input_drift"],"tracked ADL/interaction inputs changed: "+repr(state["input_drift"][:6]))
    require(not state["review"],"inspect remaining changes: "+repr(state["review"][:8]))
def finalize(dest,version,code):
    src=load(dest/"source.json")
    after=load(dest/"after.json")
    require(not after["review"] and not after["input_drift"] and src["sha"]==after["sha"],"source requires review")
    require((dest/"exit.txt").read_text(encoding="utf-8-sig").strip()=="0","Unity build exited unsuccessfully")
    apk=dest/"Neuralife-ADL5.apk"
    log=(dest/"unity.log").read_text(encoding="utf8",errors="replace").replace("\\","/")
    require(("PICO bare-hand test built at "+apk.as_posix()).lower() in log.lower(),"no matching successful build output")
    require("Neuralife.VirtualHand.Editor.DailyTaskBuilder.Build" in log,"no matching entry point")
    doc=inspect(apk,"ADL5",version,code)
    prior=load(HOME/"original-adl5.json")
    doc.update(build_branch=src["branch"],source_revision=src["sha"],scene_recordMetrics=src["scene_recordMetrics"],
               source_inventory_sha256=digest(dest/"source.json"),log_sha256=digest(dest/"unity.log"),
               original_apk_sha256=prior["sha256"],same_signer_as_original=prior["certificate_sha256"]==doc["certificate_sha256"],
               unity_backups=sorted(after["backup"]))
    save(dest/"manifest.json",doc)
    print("verified",doc["version"],doc["versionCode"],doc["sha256"],"same signer as ADL-Next",doc["same_signer_as_original"])
if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("action",choices=("snapshot","archive","finalize"))
    p.add_argument("folder",type=Path)
    p.add_argument("--sha")
    p.add_argument("--version")
    p.add_argument("--code",type=int)
    a=p.parse_args()
    dest=a.folder.resolve(strict=True)
    require(dest.parent==HOME.resolve(),"use a new run under Pack")
    if a.action=="snapshot":snapshot(dest,a.sha)
    elif a.action=="archive":archive(dest)
    else:finalize(dest,a.version,a.code)
