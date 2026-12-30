"""Export raw fixed-step summary and motion near the worst pre-solve contact. No extrapolation between windows."""
from pathlib import Path
import csv,re,sys
ev=Path(__file__).resolve().parents[1]

def read(run):
    folder=ev/run
    if not (folder/'exit.txt').is_file() or not (folder/'tests.xml').is_file():
        raise FileNotFoundError(f"Run not finished: {run}")
    take=0
    with (folder/'unity.log').open(encoding='utf8',errors='replace') as stream:
        for line_no,line in enumerate(stream,1):
            m=re.match(r'^\[ADL (\w+)\] (\w+)\s*(.*)$',line)
            if not m:continue
            kind,task,args=m.groups()
            if kind=="Start":take+=1
            if kind not in {"Start","PRESET","Contact","Steps","Timing","Result","Solved","Release","Opens","Motion","Depth","Gap","Peak","Open"}:continue
            rec={"批次":run,"来源SHA":(folder/'base.txt').read_text(encoding='utf-8-sig').strip(),"序号":take,"任务":task,"记录":kind,"行号":line_no}
            rec.update(re.findall(r'(\w+)=(\([^\)]*\)|[^\s]+)',args))
            rec["原记录"]=args
            yield rec

def save(out,rows):
    with out.open("x",encoding="utf-8-sig",newline="") as stream:
        w=csv.DictWriter(stream,fieldnames=list(dict.fromkeys(k for r in rows for k in r)))
        w.writeheader()
        w.writerows(rows)

for run in sys.argv[1:]:
    events=list(read(run))
    if not events:
        raise ValueError("No ADL records")
    save(ev/run/'ADL记录.csv',events)
    for e in events:
        if e["记录"] in ("Solved","Result","Steps","Opens"):
            print(run,e["任务"],e["记录"],e["原记录"][:98])

