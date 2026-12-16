"""Refresh the local selection from reviewed module receipts. Does not move Git references."""
from pathlib import Path
import argparse, json, hashlib, re, subprocess, datetime
from audit import audit

names = dict(desktop="虚拟手桌面", tracking="裸手追踪与双臂", glove="康复手套 G1.4",
             rh5="灵巧手 RH5DG2", wheelchair="虚拟轮椅", game01="Game01 推箱子",
             game02="Game02 抓娃娃机", game03="Game03 过街与上肢")
origins = dict(desktop=["codex/neuralife-eye-lab-20261214","feat/eeg-hand-replay"],
               rh5=["codex/hoi-bench-20261215"], wheelchair=["codex/hoi-driving-20261215"],
               game01=["codex/optimize-game01"])
def read(p):
    return json.loads(p.read_text(encoding='utf-8-sig'))
def save(p,data):
    temp=p.with_suffix(p.suffix+'.partial')
    temp.write_text(data,encoding='utf-8')
    temp.replace(p)
def digest(p):
    with p.open("rb") as stream: return hashlib.file_digest(stream,"sha256").hexdigest()
def refs_for(root, branch):
    def rev(ref):
        v=subprocess.run(["git","--no-optional-locks","-C",str(root),"rev-parse","--verify",ref],capture_output=True)
        return v.stdout.decode().strip() if v.returncode==0 else None
    return dict(local=rev("refs/heads/"+branch),origin=rev("refs/remotes/origin/"+branch))
def lock(folder,trees,editor):
    evidence = folder/"Evidence"
    records = []
    for key,name in names.items():
        note = evidence/key/"module.json"
        info = read(note)
        root = trees/("nl-"+key)/"UnityGame-for-BCI"
        assert info["id"]==key
        checks = audit(root,editor)
        if checks["branch"]!="integration/neuralife-"+key:
            raise ValueError(f"Wrong branch in {key}")
        if len(checks["status"].splitlines()) > 1:
            raise ValueError(f"{key} has local changes. Review them before promotion.")
        if not checks["enabled"] or checks["enabled"][0]!=info["scene"]:
            raise ValueError(f"Inspect the default scene of {key}")
        for entry in info["evidence"]:
            if not (note.parent/entry).exists():
                raise FileNotFoundError(note.parent/entry)
        if checks["head"] != info["head"]:
            raise ValueError(f"{key} HEAD changed since verification. Review the diff and re-test before updating the receipt.")
        if checks["missingMeta"] or checks["duplicateGuid"] or checks["duplicateAsmdef"] or checks["invalidBuildRefs"]:
            raise ValueError(f"Unresolved references in {key}")
        save(evidence/"inventory"/(key+'.json'),json.dumps(checks,ensure_ascii=False,indent=2))
        scenes=info.get("scenes") or [info["scene"]]
        public=info.get("publicScenes",scenes)
        if not all(s in checks["scenes"] for s in public) or info["scene"] not in public:
            raise ValueError(f"Missing scene: {key}")
        if any(set(v).intersection(public) for v in checks['unresolvedScriptGuids'].values()):
            raise ValueError(f"Missing script: {key}")
        with (evidence/"inventory"/"before-selection.json").open(encoding='utf-8-sig') as file:
            inventory=json.load(file)["branches"]
        clones=read(evidence/"inventory"/"local.json")["common"].values()
        def identity(branch,sha):
            if not re.fullmatch("[a-f0-9]{40}",sha): raise ValueError(branch)
            checkout=next((c["repo"] for c in clones if any((branch+" ") in s and "remotes/" not in s for s in c["branches"].splitlines())),str(root))
            refs=refs_for(checkout,branch)
            code=subprocess.check_output(["git","-C",checkout,"log","-1","--format=%H",sha,"--",
                  "Assets","Packages","ProjectSettings","Tools","Design"],text=True).strip()
            return dict(branch=branch, selected=sha,source=code,checkout=checkout,**refs)
        source=info["source"].removeprefix("origin/")
        inputs=[identity(source,info["base"])]
        for branch in origins.get(key,[]):
            inputs.append(identity(branch,info.get("ports",{}).get(branch,inventory[branch]["origin"])))
        buildsha=info.get("buildHead") or info.get("buildSHA") or info["head"]
        if not re.fullmatch("[a-f0-9]{40}",buildsha):raise ValueError(key)
        for revision in {buildsha,info.get("apkHead",buildsha),info["base"]}:
            if not re.fullmatch("[a-f0-9]{40}",revision):
                raise ValueError(f"Invalid SHA in {key}")
            subprocess.run(["git","-C",str(root),"merge-base","--is-ancestor",revision,info["head"]],check=True)
        artifacts=[]
        for f in sorted((folder/"Builds"/key).rglob("*")):
            if not f.is_file() or f.suffix.lower() not in (".exe",".apk") or f.name.startswith("UnityCrashHandler"):continue
            if f.suffix.lower()=='.exe' and f.name!=Path(info.get("exe","")).name:continue
            kind=f.suffix.lower()[1:]
            revision=info.get("apkHead",buildsha) if kind=="apk" else buildsha
            hashvalue=digest(f)
            if info.get(kind+"Sha256",hashvalue).lower()!=hashvalue:
                raise ValueError(f"Checksum mismatch: {key} {kind}")
            artifacts.append(dict(path=f.relative_to(folder).as_posix(),sha256=hashvalue,
                                  bytes=f.stat().st_size,buildCommit=revision))
        expected={info[k] for k in ("exe","apk") if info.get(k)}
        if {row["path"] for row in artifacts}!=expected:
            raise ValueError(f"Receipt and deployed packages differ for {key}")
        if info.get('exe') and not any(row["path"]==info['exe'] for row in artifacts): raise FileNotFoundError(info['exe'])
        package=folder/"Builds"/key
        lines=[]
        for f in sorted(package.rglob("*")):
            if f.is_file():
                lines.append(digest(f)+"  "+f.relative_to(package).as_posix()+"\n")
        listing=evidence/key/"SHA256SUMS.txt"
        save(listing,"".join(lines))
        status=info.get("status") or ("已验证桌面入口" if info.get("exe") else "待验证")
        if info.get("limits") is None:raise ValueError(key)
        record={**info, "name":name,"project":str(root),"editor":str(editor),"unity":checks['unity'],
                "scene":info["scene"],"scenes":public,"allScenes":checks['scenes'],
                "playerSelector":key in ("desktop","game03"),"inputs":inputs,
                "branch":checks["branch"],"integration":info["head"],"buildCommit":buildsha,
                "evidenceCommit":info.get("evidenceHead",buildsha),"rollback":info["base"],
                "artifacts":artifacts,"treeSha256":digest(listing),"packageVersions":checks["packages"],
                "lockSha256":checks["lockSha256"],"status":status,
                "receipt":note.relative_to(folder).as_posix(),"checksums":listing.relative_to(folder).as_posix()}
        records.append(record)
        print(key,info["head"][:10],len(lines),status,flush=True)
    save(folder/'versions.json',json.dumps(dict(schema=1,
        repository="ZZX0109/UnityGame-for-BCI",asOf=datetime.datetime.now().astimezone().isoformat(),
        modules=records),indent=2,ensure_ascii=False)+'\n')
    doc=["# Neuralife 本地工作台","", "打开 [启动菜单](Open-Neuralife.cmd)，输入编号，再选需要的场景。默认运行 Windows 程序。也可以在此目录用 PowerShell 运行下方命令，末尾加 "+chr(96)+"-Editor"+chr(96)+" 打开工程。","",
         "每项只有一个推荐工程。通过是指下述范围内的本地验证，设备采集、佩戴舒适度与临床有效性均未据此确认。","",
         "| 编号 | 工程 | 默认场景 | 本地状态 |","|---|---|---|---|"]
    for i,m in enumerate(records,1):
        doc.append(f"| {i} | [{m['name']}](#{m['id']}) | {Path(m['scene']).stem} | {m['status']} |")
    for m in records:
        k=m['id']
        doc.extend(["",'<a id="'+k+'"></a>',"## "+m['name'],"",
            "    .\\Open-Neuralife.ps1 -Module "+k,"",
            "工程 "+chr(96)+m["project"]+chr(96)+"  ",
            "默认场景 "+chr(96)+m["scene"]+chr(96)+"  ",
            "版本 "+chr(96)+m['branch']+" @ "+m["head"][:10]+chr(96)+" · [验证记录](Evidence/"+k+"/module.json)",""])
        if m.get("apk"):
            doc.extend([f'另有 [Android ARM64 安装包](<{m["apk"]}>) · {Path(m.get("apkScene",m["scene"])).stem}，未做头显实测。',""])
        for s in m["scenes"]:
            if s==m["scene"]:continue
            mode="程序" if m["playerSelector"] else "编辑器"
            doc.append("- "+mode+" "+chr(96)+"-Scene "+Path(s).stem+chr(96)+" · "+s)
        doc.extend(["",m['how'],"","**已测**　"+m['tests'],"","**限制**　"+m['limits']])
    doc.extend(["","[版本和校验值](versions.json) · [冲突与回归](integration-report.md) · [下一轮增量步骤](Maintenance/README.md)",""])
    save(folder/'START_HERE.md','\n'.join(doc))
if __name__ == "__main__":
    p=argparse.ArgumentParser()
    p.add_argument("--root",type=Path,default=Path(__file__).resolve().parent.parent)
    p.add_argument("--trees",type=Path,default=Path.home()/".codex/worktrees")
    p.add_argument("--editor",type=Path,default=Path("D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe"))
    args=p.parse_args()
    if not args.editor.is_file(): raise FileNotFoundError(args.editor)
    lock(args.root.resolve(),args.trees.resolve(),args.editor.resolve())
