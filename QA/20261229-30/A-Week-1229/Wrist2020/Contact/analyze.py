"""Offline only, Python 3.10+. Reads two immutable HOI captures and the matching Elena assets.
Output stays beside this script. No Unity invocation, no physics advancement.
"""
import csv
import json
import math
import pathlib
import struct
import xml.etree.ElementTree as ET

out = pathlib.Path(__file__).resolve().parent
root = out.parent / 'rebase'
ws = out.parents[2]
meta = ws / 'PICO-Grip-1229/wrist20Rebase'
assert (meta / 'base.txt').read_text(encoding='utf-8-sig').strip() == '0c19070e48b56e66eb494b617317a63810004c63'
tests = {x.attrib['name']:x.attrib['result'] for x in ET.parse(meta/'tests.xml').iter('test-case')}
model = ws / 'A-Sim-1229/Assets/VirtualHand/Models/ElenaFF'
raw = (model/'Generated/BareForearms/ElenaPalms.asset').read_text(encoding='utf-8-sig')
assert "m_VertexCount: 16495" in raw and "m_DataSize: 1385600" in raw
data = bytes.fromhex(raw.split("_typelessdata: ")[1].splitlines()[0])
assert len(data) == 1385600
glb = (model/'ElenaHand_R.glb').read_bytes()
doc = json.loads(glb[20:20+struct.unpack_from('<I', glb, 12)[0]])
bones = [doc['nodes'][j]['name'] for j in doc['skins'][0]['joints']]

def influences(i):
 # Unity stream 2 has four float weights and four integer joint IDs, 32 bytes per vertex.
 # Only the skeleton names come from the GLB. Vertex IDs refer to the sliced palm asset.
 values = struct.unpack_from('<4f4I',data,len(data)-32*(16495-i))
 return [(j,k) for j,k in zip(values[4:],values[:4]) if k>.00001]

def read(folder, name):
 with (folder/(name+'.ndjson')).open(encoding='utf-8-sig') as stream:
  for line in stream:
   if line.strip():
    yield json.loads(line)

def write(name, rows):
 with (out/name).open('w', newline='', encoding='utf-8-sig') as f:
  writer = csv.DictWriter(f,fieldnames=rows[0].keys())
  writer.writeheader()
  writer.writerows(rows)

def mm(x):
 return round(1000*x,6)

def xyz(v):return tuple(v[k] for k in 'xyz')
def quat(v):return tuple(v[k] for k in 'xyzw')
def rot(q,x):
 u,v,w,t=q;a,b,c=x
 i,j,k=2*(v*c-w*b),2*(w*a-u*c),2*(u*b-v*a)
 return (a+t*i+v*k-w*j,b+t*j+w*i-u*k,c+t*k+u*j-v*i)
def inv(q):return (-q[0],-q[1],-q[2],q[3])
def sub(a,b):return (a[0]-b[0],a[1]-b[1],a[2]-b[2])
def add(a,b):return (a[0]+b[0],a[1]+b[1],a[2]+b[2])
def revert(pose,p):return rot(inv(quat(pose['rotation'])),sub(p,xyz(pose['position'])))
def forward(pose,p):return add(xyz(pose['position']),rot(quat(pose['rotation']),p))
def sdf(p,r=.045,h=.094,wall=.003):
 x,y,z=p
 d=math.hypot(x,z);i=r-wall
 if d>=r:return math.hypot(d-r,max(0,abs(y)-h)),'outer' if abs(y)<=h else 'rim'
 opts=[(math.hypot(d-r,max(0,abs(y)-h)),'outer'),
       (math.hypot(d-i,max(0,y-h,-h+wall-y)),'inner'),
       (math.hypot(max(0,i-d),h-y),'lip'),
       (math.hypot(max(0,d-i),y+h-wall),'floor'),
       (abs(y+h),'base')]
 gap,face=min(opts,key=lambda t:t[0])
 return (-gap if abs(y)<h and (d>i or y<-h+wall) else gap),face
def dot(a,b):return sum(x*y for x,y in zip(a,b))
def unit(a):
 m=math.sqrt(dot(a,a));return tuple(x/m for x in a)
def cross(a,b):
 x,y,z=a;u,v,w=b;return(y*w-z*v,z*u-x*w,x*v-y*u)
def axes(a,b,c):
 x=unit(sub(b,a));z=unit(cross(x,sub(c,a)))
 return x,cross(z,x),z
def rigid(src,dst):
 (x,y,z)=axes(src[0],src[1],src[4])
 (u,v,w)=axes(dst[0],dst[1],dst[4])
 A=tuple(tuple(u[i]*x[j]+v[i]*y[j]+w[i]*z[j] for j in range(3)) for i in range(3))
 def move(p):
  a,b,c=sub(p,src[0])
  return tuple(dst[0][i]+a*m[0]+b*m[1]+c*m[2] for i,m in enumerate(A))
 return move
def orig(folder):
 return [tuple(map(float,l.split()[1:4])) for l in next((folder/'captures').glob('*empty-Left.obj')).read_text().splitlines() if l.startswith('v ')]
def transform(v,skin,st):
 src=[v[skin[st,i]['vertex']] for i in range(5)]
 dst=[xyz(skin[st,i]['finger']) for i in range(5)]
 m=rigid(src,dst)
 return m,max(math.dist(m(x),y) for x,y in zip(src,dst))

def summarize(name,directory,test):
 d = root/directory
 rows = list(read(d,'approach-wrist'))
 sk, geom, inputs = {}, {}, {}
 peer = []
 for e in read(d,'events'):
  if e.get('kind')=='initial' and e['id']==601:
   spec=e
  elif e.get('kind')=='skin' and e['hand']==0:
   if e['id']==601:
    sk[e['step'],e['digit']]=e
   elif e['id']==602:
    peer.append(e['minimumFullSkinM'])
  elif e.get('RecordKind')=='geometry' and e['Hand']==0 and e['ObjectId']==601 and e['Finger']==0:
   geom[e['Revision']]=e
  elif e.get('kind')=='input':
   inputs[e['step']]=tuple(e['input']['leftHandControls20'])
 assert all(influences(e['vertex'])[0][0]==(12,24,35,46,57)[i] for (s,i),e in sk.items())
 steps=sorted(s for s,i in sk if i==0)
 assert len(sk)==5*len(steps) and steps==list(range(steps[0],steps[-1]+1))
 assert steps==sorted(geom)
 r,h,wall=spec['dimensions']['x']/2,spec['dimensions']['y']/2,spec['wall']
 print(name,'steps',len(steps),'dimensions',mm(2*r),mm(2*h))
 def first(f):
  return next((s for s in steps if f(s)),None)
 def digit_min(s):
  return min(sk[s,i]['gap'] for i in range(5))
 def min_dist(s):
  return sk[s,0]['minimumFullSkinM']
 def ordinal(s):
  return next((r['ordinal'] for r in rows if r['before']['step']<s<=r['settled']['step']),None)
 initial=rows[0]['before']['step']
 final=rows[-1]['settled']['step']
 for s in steps:
  item=sk[s,0]
  g=geom[s]
  assert abs(min_dist(s)-g['MinimumSkinDistanceM'])<1e-6
  records.append(dict(case=name,step=s,request=ordinal(s),state=item['state'],held=item['held'],
     mask=item['mask'],minimumFullSkinMm=mm(min_dist(s)),minimumOtherSkinMm=mm(g['MinimumOtherSkinDistanceM']),
     **{f'{digit}Mm': mm(sk[s,i]['gap']) for i,digit in enumerate(('thumb','index','middle','ring','little'))},
     geometryValid=g['GeometryValidity'],submissionAccepted=g['SubmissionAccepted'],refusal=item['refusal'],
     leftHandControls20=' '.join(f'{n:.5g}' for n in inputs[s])))
 summary.append(dict(case=name,source=sk[initial,0]['source'],test=test,result=tests[test],
     diameterMm=mm(2*r),heightMm=mm(2*h),requests=len(rows),accepted=sum(x['accepted'] for x in rows),
     frames=len(steps),firstFullWithin1Mm=first(lambda s:min_dist(s)<=spec['enter']),
     firstFullNegative=first(lambda s:min_dist(s)<0),firstDigitWithin1Mm=first(lambda s:digit_min(s)<=spec['enter']),
     firstMask=first(lambda s:sk[s,0]['mask']),firstHeld=first(lambda s:sk[s,0]['held']),
     heldFrames=sum(sk[s,0]['held'] for s in steps),firstReleased=first(lambda s:sk[s,0]['state']=='Released'),
     firstPlaced=first(lambda s:sk[s,0]['state']=='Placed'),firstClosing=first(lambda s:s>initial and inputs[s]!=inputs[initial]),
     minDigitMm=mm(min(map(digit_min,steps))),minLeftTo602Mm=mm(min(peer)) if peer else None,
     invalidGeometry=sum(not x['GeometryValidity'] for x in geom.values()),
     refusedGeometry=sum(not x['SubmissionAccepted'] for x in geom.values())))
 v=orig(d)
 assert len(v)==16495
 w=rows[0]['before']['wrist']
 m,err=transform(v,sk,initial)
 local=[revert(w,m(pt)) for pt in v]
 cup=rows[0]['before']['cup']
 assert all(math.dist(xyz(row['settled']['cup']['position']),xyz(cup['position']))<1e-6 for row in rows)
 # The transform is only used before finger closure. Fit vertices 0,1,4 and check all five.
 probes={initial,final}|{row['settled']['step'] for row in rows}
 if name=='ADL':
  probes.update(range(302,311))
 for s in sorted(probes):
  assert inputs[s]==inputs[initial]
  move,err=transform(v,sk,s)
  (gap,face),i=min((sdf(revert(cup,move(p)),r,h,wall),i) for i,p in enumerate(v))
  assert mm(err)<.002 and mm(abs(gap-min_dist(s)))<.002, (s,err,gap,min_dist(s))
  wt=influences(i)
  point=move(v[i])
  closest.append(dict(case=name,step=s,request=ordinal(s),face=face,vertex0=i,
     recordedMinMm=mm(min_dist(s)),reconstructedMinMm=mm(gap),absDifferenceMm=mm(abs(gap-min_dist(s))),
     maxFivePointResidualMm=mm(err),worldXmm=mm(point[0]),worldYmm=mm(point[1]),worldZmm=mm(point[2]),
     minDigitMm=mm(digit_min(s)),dominantBone=bones[wt[0][0]],
     weights=' | '.join(f'{bones[j]}={weight:.5f}' for j,weight in wt)))
 # Counterfactuals ONLY. No input, mesh, trajectory or runtime threshold is changed.
 if name=='ADL':
  for row in (rows[15], rows[16], rows[17], rows[18], rows[-1]):
   snapshot=row['settled']
   wrist=snapshot['wrist']
   for label,offset in [('settled',revert(wrist,xyz(cup['position']))),('exact_goal',xyz(row['localOffsetM']))]:
    points=[rot(inv(quat(cup['rotation'])),rot(quat(wrist['rotation']),sub(p,offset))) for p in local]
    for rad,height in ((r,h),(.0375,h),(r,.05),(.0375,.05)):
     gaps=[sdf(p,rad,height,wall)[0] for p in points]
     if label=='settled' and rad==r and height==h:
      assert mm(abs(min(gaps)-min_dist(snapshot['step'])))<.002
     # Conservative vertical displacement sufficient to clear a solid enclosing cylinder.
     # This is a static upper bound for open skin, not an IK command or a recommended constant.
     margin=.0004
     dy=max((height-y+math.sqrt(max(0,margin**2-max(0,math.hypot(x,z)-rad)**2))
          for x,y,z in points if math.hypot(x,z)<rad+margin),default=0)
     variants.append(dict(step=snapshot['step'],request=row['ordinal'],centerInWrist=label,
         diameterMm=mm(2*rad),heightMm=mm(2*height),minSkinMm=mm(min(gaps)),vertex0=gaps.index(min(gaps)),
         verticesBelowMinus035Mm=sum(t<-.00035 for t in gaps),upperBoundLiftToClearSolidBy04Mm=mm(max(0,dy))))

records,summary,closest,variants=[],[],[],[]
summarize('ADL','adl-124446','CupInputOnlyAdl')
summarize('Free','free-124504','CupInputOnlyFree')
for filename,rows in [('summary.csv',summary),('frames.csv',records),('closest.csv',closest),('sensitivity.csv',variants)]:
 write(filename,rows)
 print(filename,len(rows))
print('max residual and minimum mismatch, mm:',max(x['maxFivePointResidualMm'] for x in closest),
      max(x['absDifferenceMm'] for x in closest))

