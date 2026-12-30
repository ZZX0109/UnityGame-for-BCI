import re,math,csv,sys
from pathlib import Path
out=csv.writer(sys.stdout,lineterminator='\n')
out.writerow('run task step frame owner intent gapMm dGapMm comMoveMm wristMoveMm speedMmS angularRadS'.split())
for run in sys.argv[1:]:
 prev={}
 for line in Path(run+'.log').read_text(encoding='utf8',errors='replace').splitlines():
  m=re.match(r'^\[ADL Motion\] (\w+) (.*)',line)
  if not m:continue
  task=m[1]
  r=dict(re.findall(r'(\w+)=(\([^)]*\)|[^ ]+)',m[2]))
  def vec(key):return [float(x) for x in r[key].strip('()').split(',')]
  step=int(r['step']);gap=float(r['gapMm']);com=vec('comMm');wrist=vec('wristMm')
  last=prev.get(task)
  changes=[round(gap-last[1],4),round(math.dist(com,last[2]),4),round(math.dist(wrist,last[3]),4)] if last and last[0]+1==step else ['']*3
  out.writerow([run,task,step,r['frame'],r['owner'],r['intent'],gap,*changes,round(math.hypot(*vec('velocityMmS')),4),round(math.hypot(*vec('angularRadS')),4)])
  prev[task]=(step,gap,com,wrist)

