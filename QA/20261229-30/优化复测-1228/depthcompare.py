from pathlib import Path
import sys,csv,re
w=csv.writer(sys.stdout,lineterminator="\n")
fields="id hand frame owner mask depthMm vertex localMm normal sampleMm negative".split()
w.writerow(["run","task",*fields,"agreesAtPrintedPrecision"])
for run in sys.argv[1:]:
 for line in Path(run+".log").read_text(encoding="utf8",errors="replace").splitlines():
  m=re.match(r"^\[ADL Depth\] (\w+) (.*)",line)
  if not m: continue
  row=dict(re.findall(r"(\w+)=(\([^)]*\)|[^ ]+)",m.group(2)))
  w.writerow([run,m.group(1),*[row[k] for k in fields],float(row["sampleMm"])==-float(row["depthMm"])])
