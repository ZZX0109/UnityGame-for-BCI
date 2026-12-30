"""Report each historical occurrence, including skipped cases and repetitions in different suites."""
from pathlib import Path
import csv,sys,xml.etree.ElementTree as ET,collections
root=Path(__file__).parent
base=Path("D:/NeuralifeQA/NextEvidence")
def cases(path):
 t=ET.parse(path)
 data={c.attrib["fullname"]:c.attrib for c in t.iter("test-case")}
 assert len(data)==len(t.findall(".//test-case")),path
 return data
for run in sys.argv[1:]:
 counts=collections.Counter()
 rows=[]
 for suite in ("coreNext","armproxy","extraNext"):
  a=cases(base/(suite+".xml"))
  b=cases(root/(run+"-"+suite+".xml"))
  for case in sorted(a.keys() | b.keys()):
   u=a.get(case,{})
   v=b.get(case,{})
   old,new=u.get("result","Added"),v.get("result","Missing")
   matched=bool(u.get("seed") and u["seed"]==v.get("seed"))
   counts[old,new]+=1
   rows.append([suite,case,old,new,u.get("seed"),v.get("seed"),matched,u.get("duration"),v.get("duration")])
 with (root/(run+"-occurrences.csv")).open("x",newline="",encoding="utf-8-sig")as f:
  writer=csv.writer(f)
  writer.writerow("suite name original current previousSeed currentSeed sameSeed previousSeconds currentSeconds".split())
  writer.writerows(rows)
 print(run,dict(counts),"matched seeds",sum(r[6] for r in rows))

