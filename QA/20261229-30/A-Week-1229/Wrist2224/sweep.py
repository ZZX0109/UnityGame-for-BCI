"""Kinematic feasibility checks only. Enumerate blocked hand translation and small wrist rotations using the same unloaded hand mesh.
No contact is emitted, no commands or simulation are sent to Unity.
"""
from pathlib import Path
import csv,json,math,hashlib
here=Path(__file__).resolve().parent; src=here.parent/'Wrist2124/web'
b=next(src.glob('adl-*'))
wrists=list(map(json.loads,(b/'approach-wrist.ndjson').read_text(encoding='utf-8-sig').splitlines()))
source=next((b/'captures').glob('*empty-Left.obj'));touch=next((b/'captures').glob('*touch-Left.obj'))
initial=wrists[0]['before']['wrist']
goal=wrists[-1]['settled']['wrist']
cup=wrists[-1]['settled']['cup']
with (b/'events.ndjson').open(encoding='utf-8-sig')as f:body=json.loads(next(f))
def xyz(v):return tuple(v[k]*1000 for k in 'xyz')
def sub(a,b):return tuple(x-y for x,y in zip(a,b))
def add(a,b):return tuple(x+y for x,y in zip(a,b))
def scale(a,r):return tuple(x*r for x in a)
def cross(a,b):
 x,y,z=a;u,v,w=b
 return y*w-z*v,z*u-x*w,x*v-y*u
def dot(a,b):return sum(x*y for x,y in zip(a,b))
def norm(a):return scale(a,1/math.hypot(*a))
def rot(v,t,inverse=False):
 q=t['rotation'];p=tuple(q[k]*(-1 if inverse else 1)for k in 'xyz')
 return add(v,scale(cross(p,add(cross(p,v),scale(v,q['w']))),2))
def read(f):return [tuple(float(s)*1000 for s in x.split()[1:])for x in f.read_text().splitlines()if x.startswith('v ')]
center=xyz(cup['position']);pivot=xyz(goal['position'])
R,H=body['dimensions']['x']*500,body['dimensions']['y']*500
assert abs(R-45)<.01 and body['id']==601 and abs(H-94)<.01
assert max(abs(cup['rotation'][i]) for i in 'xyz')<1e-7
def signed(p):
 x,y,z=p[0]-center[0],p[1]-center[1],p[2]-center[2]
 a=math.hypot(x,z)-R;b=abs(y)-H
 return min(p[1],math.hypot(a,b)if a>0 and b>0 else max(a,b))
meshes={'unloaded':[add(pivot,rot(rot(sub(x,xyz(initial['position'])),initial,True),goal))for x in read(source)],'touch':read(touch)}
for name,mesh in meshes.items():print(name,len(mesh),min((signed(x),i)for i,x in enumerate(mesh)),mesh[10090])

# A conservative solid cylinder contains the actual open cup material.
# Only the original touch mesh has measured world-space coordinates at a blocked approach.
mesh=meshes['touch']
refusals=list(map(json.loads,(b/'finger-refusal.ndjson').read_text(encoding='utf-8-sig').splitlines()))
web=next(x for x in refusals if x['step']==731 and x['digit']==1 and x['fraction']==1)
rim=web['vertex'];assert rim==10090 and web['objectId']==601
assert web['hand']=='Left' and not wrists[-1]['settled']['bound']
want=-wrists[-1]['nudgeM']['y']*1000
floor=1000*(web['floorM']+web['reserveM'])
assert 0<floor<signed(mesh[rim])<.5
ray=norm((mesh[rim][0]-center[0],0,mesh[rim][2]-center[2]))
def solve(axis,d,alpha):
 t=math.radians(alpha)
 c=math.cos(t);s=math.sin(t)
 def sample(v):
  off=sub(v,pivot)
  return add(add(v,(0,-d,0)),add(scale(cross(axis,off),s),scale(sub(scale(axis,dot(axis,off)),off),1-c)))
 return sample
stencil=[]
for i,v in enumerate(mesh):
 r=math.dist(v,pivot)
 if signed(v)<=floor+want+math.radians(5)*r+.1:stencil.append((i,v,r))
rows=[]
for weight in (0,.25,.5,1,2,-.5):
 axis=norm(cross(sub(mesh[rim],pivot),add((0,1,0),scale(ray,weight))))
 # Include moving down without rotation, rotating in the wrong direction, full command and a partial step.
 for down in (.50,1,2,3,4,5,6,want):
  for deg in (-2,0,.5,1,1.5,2,2.5,3,3.5,4,4.5,5):
   rotEnd=solve(axis,down,deg)
   best=math.inf;idx=None
   for i,v,r in stencil:
    gap=signed(rotEnd(v))
    if gap<best:best,idx=gap,i
   largest=math.radians(abs(deg))
   # Distance to a closed solid is 1-Lipschitz. Certify each vertex along the entire motion
   # using a midpoint bound; inability to certify stays a rejection.
   def check(i,v,r,a,z,level):
    coord=.5*(a+z)
    g=signed(solve(axis,down*coord,deg*coord)(v))
    if g<floor:return False
    if g-(down+largest*r)*(z-a)*.5>=floor:return True
    if level>=13:return False
    return check(i,v,r,a,coord,level+1) and check(i,v,r,coord,z,level+1)
   good=best>=floor and all(check(i,v,r,0,1,0) for i,v,r in stencil)
   def predicted(e):return signed(rotEnd(add(center,xyz(e['localM']))))
   rows.append(dict(outward=weight,axisX=axis[0],axisY=axis[1],axisZ=axis[2],downMm=down,rotationDeg=deg,screened=len(stencil),vertices=len(mesh),
    endpointMinMm=best,obstacleVertex=idx,floorMm=floor,swept=good,predictedWeb731Mm=predicted(web),predictedThumb718Mm=predicted(refusals[0]),
    predictedThumb725Mm=predicted(next(x for x in refusals if x['step']==725))))
def save(name,data):
 with (here/name).open('x',encoding='utf-8-sig',newline='')as o:
  w=csv.DictWriter(o,fieldnames=data[0]);w.writeheader();w.writerows(data)
save('sweep.csv',rows)
print('max down',max([x['downMm'] for x in rows if x['swept']]+[0]),'max down no rotation',max([x['downMm']for x in rows if x['swept']and not x['rotationDeg']]+[0]))
winners=[]
for down in sorted(set(x['downMm']for x in rows)):
 possible=[x for x in rows if x['swept'] and x['downMm']==down and x['predictedWeb731Mm']>=floor]
 if possible:
  chosen=max(possible,key=lambda x:(min(x['endpointMinMm'],x['predictedWeb731Mm'],x['predictedThumb718Mm'],x['predictedThumb725Mm']),-abs(x['rotationDeg'])))
  print([round(chosen[k],4)for k in ('downMm','rotationDeg','outward','endpointMinMm','predictedWeb731Mm','predictedThumb718Mm','predictedThumb725Mm')])
  winners.append(chosen)
if winners:save('feasible.csv',winners)
