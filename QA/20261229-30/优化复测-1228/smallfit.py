from pathlib import Path
import sys,csv
o=csv.writer(sys.stdout,lineterminator='\n')
o.writerow("run frame n exactZero min max sum absSum candidates".split())
for run in sys.argv[1:]:
 data=Path(run+'.log').read_text(encoding='utf-8-sig',errors='replace').splitlines()
 start=next(int(l.split()[1]) for l in data if l.startswith("ROLLFIT "))
 small={int(l.split()[1]):float(l.split()[2])for l in data if l.startswith("SMALLFIT ")}
 for t,n in [(0,206),(316,150),(576,150),(836,150),(1096,150)]:
  x=[v for k,v in small.items() if t <= k-start < t+n]
  o.writerow([run,t,len(x),x.count(0.),round(min(x,default=0),6),round(max(x,default=0),6),round(sum(x),5),round(sum(map(abs,x)),5),sum(abs(v)>.0006 for v in x)])
