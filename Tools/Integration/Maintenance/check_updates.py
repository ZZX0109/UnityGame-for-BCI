"""Print candidate diffs only. No checkouts, branch resets or automatic promotions."""
from pathlib import Path
import argparse, subprocess, json

def git(path,*args):
    return subprocess.check_output(["git","--no-optional-locks","-C",str(path),*args],text=True,encoding="utf-8",errors="replace").strip()

def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("--root",type=Path,default=Path(__file__).resolve().parent.parent)
    parser.add_argument("--fetch",action="store_true")
    args=parser.parse_args()
    seen=set()
    manifest=json.loads((args.root/"versions.json").read_text(encoding="utf8"))
    for m in manifest["modules"]:
        root=Path(m["project"])
        if not root.is_absolute():root=Path.home()/".codex/worktrees"/root
        if not root.is_dir():
            print(m['name'],"checkout missing");continue
        print(m["name"],git(root,"status","-sb").splitlines()[0])
        if git(root,"rev-parse","HEAD")!=m["head"]:print("  INTEGRATION HEAD CHANGED")
        if git(root,"status","--porcelain","--untracked-files=no"):print("  TRACKED CHANGES")
        for item in m["inputs"]:
            path=Path(item.get("checkout") or root)
            common=git(path,"rev-parse","--path-format=absolute","--git-common-dir")
            branch=item["branch"]
            key=(common,branch)
            if args.fetch and key not in seen:
                url=git(path,"remote","get-url","origin")
                if not url.lower().removesuffix(".git").endswith(("github.com:zzx0109/unitygame-for-bci","github.com/zzx0109/unitygame-for-bci")):
                    raise ValueError("Check origin before fetch")
                git(path,"fetch","--no-tags","origin","refs/heads/"+branch+":refs/remotes/origin/"+branch)
                seen.add(key)
            branch=item["branch"]
            for kind,prefix in [("local","refs/heads/"),("origin","refs/remotes/origin/")]:
                ref=prefix+branch
                if not git(path,"for-each-ref","--format=%(objectname)",ref):
                    if item.get(kind): print("  MISSING",ref)
                    continue
                candidate=git(path,"rev-parse",ref)
                if candidate==item.get(kind):continue
                selected=item["selected"]
                counts=git(path,"rev-list","--left-right","--count",selected+"..."+candidate)
                print("  REVIEW",ref,selected,candidate,counts)
                print(git(path,"diff","--name-status",selected,candidate))
            for row in git(path,"worktree","list","--porcelain").split("\n\n"):
                if ("branch refs/heads/"+branch) not in row.splitlines():continue
                folder=row.splitlines()[0].removeprefix("worktree ")
                if Path(folder).is_dir():
                    changed=git(folder,"status","--porcelain","--","Assets","Packages","ProjectSettings","Design","Tools")
                    if changed: print("  UNCOMMITTED",folder,"\n",changed)
if __name__=="__main__":
    main()
