"""Read A Windows smoke and the six Dual JSON round-trips. No application is launched."""
from argparse import ArgumentParser
import json, re, hashlib
from pathlib import Path

def verify(build, legacy):
    root=build/"smoke"
    read=lambda p:(build/p).read_text(encoding="utf-8-sig",errors="replace").strip()
    rev=read("base.txt")
    def require(cond,why):
        if not cond: raise ValueError(why)
    require(re.fullmatch("[0-9a-f]{40}",rev), "missing build SHA")
    require(read("exit.txt")=="0" and read("smoke-exit.txt")=="0","build or player exit")
    txt=read("smoke.log")
    require(re.findall(r"^\[Unified\] Windows simulation (\S+)",txt,re.M)==[rev], "wrong player revision")
    require(re.findall(r"^\[Unified\] smoke scenes=(\d+) errors=(\d+)",txt,re.M)==[("34","0")],"scene count or errors")
    require(re.findall(r"^\[Dual\] checked (\d+)$",txt,re.M)==list("0123456"),"EX01..EX07")
    require(re.findall(r"^\[Unified\] confirmed (\S+) locked$",txt,re.M)==["E50","Orbit"],"chair selection or stale authority")
    expected=["GooseClassic","Breakfast","Breakfast","PhysicalGraspLab"]
    require(re.findall(r"^\[Unified\] reopened (\S+) cameras=[1-9]\d*$",txt,re.M)==expected,"reentry")
    sessions=set()
    pages={}
    for p in (root/"NeuralifeDual").glob("*/*.json"):
        x=json.loads(p.read_text(encoding="utf-8-sig"))
        k=x["page"]
        require(x["revision"]==rev and x["session"]==p.parent.name and x["session"] not in sessions, "Dual revision or repeated session")
        require("EX0"+str(k+1) not in pages and k in [0,1,2,3,5,6],"unexpected or repeated EX page")
        require(x["stopped"] is True and x["ms"]==250,"time advanced after stop")
        r,t=x["pair"]["R"],x["pair"]["T"]
        require(r["rows"] and t["rows"] and r["hash"] and r["hash"]==t["hash"],"Dual unequal inputs")
        sessions.add(x["session"])
        pages["EX0"+str(k+1)]=dict(session=x["session"],sampleRevision=x["source"],sampleHash=r["hash"],
                                    ms=x["ms"],stopped=True,export=str(p.relative_to(build)))
    require(len(pages)==6 and len(sessions)==6,"incomplete or duplicate exports")
    def png(name):
        data=(root/name).read_bytes()
        require(data.startswith(b"\x89PNG\r\n\x1a\n") and len(data)>1000,"invalid screenshot "+name)
        return hashlib.sha256(data).hexdigest()
    captures={f:png(f) for f in ["E50.png","Orbit.png","CutPotato.png","UnscrewLid.png","PourResult.png"]}
    require(captures["E50.png"]!=captures["Orbit.png"],"same chair capture")
    if not legacy:
        require(txt.count("[Dual] EX05 manual, planned sweep, seven finite axes")==1,"missing seven-axis check")
        captures["EX05.png"]=png("EX05.png")
    pages["EX05"]={"level":"scene_only" if legacy else "manual_planned_seven_axes"}
    return dict(source="Windows automated navigation",build=rev,scenes=34,errors=0,instances=len(sessions),
                entries=dict(sorted(pages.items())),captures=captures,manual=False)

if __name__=="__main__":
    cli=ArgumentParser()
    cli.add_argument("build",type=Path)
    cli.add_argument("--legacy",action="store_true",help="historical builds without EX05 arm mode evidence")
    cli.add_argument("--out",type=Path,help="new JSON report")
    args=cli.parse_args()
    report=verify(args.build,args.legacy)
    if args.out:
        with args.out.open("x",encoding="utf8",newline="\n") as f:json.dump(report,f,indent=2,ensure_ascii=False)
    print(report["build"],"34 scenes, 6 independent exports, 7 checked pages, EX05",report["entries"]["EX05"]["level"])
