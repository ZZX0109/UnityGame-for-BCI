from pathlib import Path
import csv,json,re,sys
o=csv.writer(sys.stdout,lineterminator='\n')
o.writerow('id cycle thumb middle switches thumbMaxRun indexChange middleChange angle'.split())
for name in sys.argv[1:]:
 p=max(Path(name+'-operator').glob('input-Die-*/events.ndjson'),key=lambda p:p.stat().st_size)
 moves={};angles={};requests={}
 for line in p.open(encoding='utf-8-sig'):
  if '"kind":"input"' in line:
   d=json.loads(line);moves[d['step']]=d['input']['rightHandControls20']
  if '"kind":"training"' in line:
   d=json.loads(line);angles[d['step']]=d['angle'];requests[d['step']]=d['requests']
 tests=re.findall(r'^PAD 11 frame (\d+) angle ([\d.-]+).*?targets (\d+)',Path(name+'.log').read_text(encoding='utf8',errors='replace'),re.M)
 a=next(i for i in angles if all(abs(angles.get(i+1+int(t),-99)-float(x))<=.051 and requests[i+1+int(t)]==int(r) for t,x,r in tests))
 for n in range(4):
  t=a+206+260*n
  if t+110>max(moves):break
  def who(v):return int(v[0]>.97 and v[2]<.03)
  x=[who(moves[j]) for j in range(t+55,t+110)]
  o.writerow([name,n+1,sum(x),55-sum(x),sum(a!=b for a,b in zip(x,x[1:])),max(map(len,''.join(map(str,x)).split('0'))),round(moves[t+110][4]-moves[t][4],4),round(moves[t+110][8]-moves[t][8],4),round(angles[t],3)])
