"""Independent, denser check on the native touch mesh. Run after sweep.py."""
from pathlib import Path
import csv,math,json
here=Path(__file__).resolve().parent
root=next((here.parent/'Wrist2124/web').glob('adl-*'))
def read(f):return [tuple(float(s)*1000 for s in x.split()[1:])for x in f.read_text().splitlines()if x.startswith('v ')]
mesh=read(next((root/'captures').glob('*touch-Left.obj')))
jug=read(next((root/'captures').glob('*touch-602.obj')))
t=json.loads((root/'approach-wrist.ndjson').read_text(encoding='utf-8-sig').splitlines()[-1])['settled']
def xyz(p):return tuple(p[k]*1000 for k in 'xyz')
pivot=xyz(t['wrist']['position']);center=xyz(t['cup']['position'])
# Independent verification by a rotation matrix with a conservative constant bound between uniform samples.
def transform(axis,r,d):
 x,y,z=axis;c=math.cos(r);s=math.sin(r);f=1-c
 a,b,e=c+f*x*x,f*x*y-z*s,f*x*z+y*s
 g,h,j=f*y*x+z*s,c+f*y*y,f*y*z-x*s
 k,l,m=f*z*x-y*s,f*z*y+x*s,c+f*z*z
 u,v,w=pivot
 def apply(point):
  X=point[0]-u;Y=point[1]-v;Z=point[2]-w
  return u+a*X+b*Y+e*Z,v-d+g*X+h*Y+j*Z,w+k*X+l*Y+m*Z
 return apply
x0,y0,z0=center
def signed(p):
 x,y,z=p
 a=math.hypot(x-x0,z-z0)-45.000002;b=abs(y-y0)-94.000001
 return min(y,math.hypot(a,b)if a>0 and b>0 else max(a,b))
rows=list(csv.DictReader((here/'sweep.csv').open(encoding='utf-8-sig')))
candidates=[x for x in rows if (x['downMm'].startswith('6.699') and x['outward']=='0.25'and x['rotationDeg']in ('0','5','-2'))or(x['downMm']=='2'and x['outward']=='0.5'and x['rotationDeg']=='2.5')]
assert len(candidates)==4
result=[]
N=160
for r in candidates:
 axis=[float(r['axis'+k])for k in 'XYZ'];d=float(r['downMm']);angle=math.radians(float(r['rotationDeg']))
 assert abs(math.hypot(*axis)-1)<1e-7
 bound=(abs(d)+abs(angle)*max(math.dist(x,pivot)for x in mesh))/(2*N)
 low=math.inf;right=-math.inf
 for n in range(N+1):
  move=transform(axis,n*angle/N,n*d/N)
  pts=[move(point)for point in mesh]
  depth,vid=min((signed(point),j)for j,point in enumerate(pts))
  if depth<low:low=depth;minAt=n
  right=max(right,max(point[0]for point in pts))
 sep=min(x[0]for x in jug)-right-bound
 result.append(dict(downMm=d,deg=r['rotationDeg'],outward=r['outward'],sampledMin=low,sampleOfMin=minAt,uncertainty=bound,
  lowerBoundMin=low-bound,endGap=depth,lastVertex=vid,jugXSeparation=sep,certified=low-bound>=float(r['floorMm'])and sep>0))
 print(d,r['rotationDeg'],round(low-bound,4),round(depth,4),vid,round(sep,2),result[-1]['certified'])
with (here/'dense.csv').open('x',encoding='utf-8-sig',newline='')as f:
 w=csv.DictWriter(f,fieldnames=result[0]);w.writeheader();w.writerows(result)
