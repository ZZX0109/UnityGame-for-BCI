from pathlib import Path
import subprocess,csv,sys,hashlib,xml.etree.ElementTree as ET,re
base=Path(__file__).resolve().parent
opt=base.parent/"Opt"
def git(*args):
 return subprocess.check_output(["git","-C",str(opt),*args],encoding="utf-8").strip()
def digest(f):
 return hashlib.sha256(f.read_bytes()).hexdigest() if f.is_file() else ""
def write(name,header,rows):
 with (base/(name+"-"+sys.argv[1]+".csv")).open("x",encoding="utf-8-sig",newline="") as f:
  out=csv.writer(f);out.writerow(header.split());out.writerows(rows)
 print(name,len(rows))
head=git("rev-parse","HEAD")
assert git("branch","--show-current")=="optimization/hands-unified-1228"
assert git("merge-base","c2e3df27",head)==git("rev-parse","c2e3df27")
history=[];changes=[]
for l in git("log","--reverse","--format=%H%x09%P%x09%aI%x09%s","c2e3df27.."+head).splitlines():
 h,parent,date,msg=l.split("\t",3)
 history.append([h,parent,date,msg])
 for change in git("-c","core.quotepath=false","diff","--name-status","--no-renames",parent,h).splitlines():
  state,name=change.split("\t",1)
  category="tests" if "/tests/" in name.lower() else "code" if name.endswith((".cs",".py")) else "asset/other"
  changes.append([h,parent,category,state,name])
  assert not re.search(r"(^|/)Game0[1-3]([/\-]|$)",name,re.I),name
write("local-commits","commit parent authorTime subject",history)
write("local-files","commit parent category status path",changes)
runs=[]
for p in sorted(base.glob("*.xml"),key=lambda x:x.stat().st_mtime_ns):
 try: t=ET.parse(p).getroot()
 except ET.ParseError:
  print("Unreadable",p.name);continue
 if t.tag!="test-run" or not t.get("result"):continue
 b=p.with_suffix(".base");patch=p.with_suffix(".patch");log=p.with_suffix(".log")
 sha=b.read_text(encoding="utf-8-sig").strip() if b.is_file() else ""
 if sha.startswith("\ufffd"):raise ValueError(b)
 rows=list(t.iter("test-case"))
 failed=[r.get("fullname","") for r in rows if r.get("result")=="Failed"]
 runs.append([p.stem,sha,patch.stat().st_size if patch.is_file()else "",digest(patch),
  *[t.get(k,"")for k in ("start-time","end-time","duration","result","total","passed","failed","skipped")],
  " | ".join(failed),p.name,digest(p),log.name if log.is_file()else ""])
write("run-index","id base trackedPatchBytes patchSHA256 startUTC endUTC seconds XMLresult total passed failed skipped failures report reportSHA256 log",runs)
print("With base",sum(bool(r[1])for r in runs),"with tracked diff",sum(bool(r[2])for r in runs))

