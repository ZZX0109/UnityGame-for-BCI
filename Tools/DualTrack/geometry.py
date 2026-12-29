"""Synthetic articulated geometry. O04–07, O15–17. Editable dimensions in metres."""
import dataclasses as dc
import json
import math
import numpy as np
from scipy.spatial.transform import Rotation
from .common import DIGITS, CHANNELS, require, ordered, table, save, pose

SCALES={'S':.86,'M':1.,'L':1.16}
LENGTHS=np.array([[.038,.028,.021],[.045,.025,.020],[.049,.030,.021],
                  [.046,.028,.020],[.036,.021,.017]])
RANGE=np.array([[1.05,1.18,1.25,1.2]]+[[1.35,1.6,1.16,.55]]*4)


@dc.dataclass(frozen=True)
class Calibration:
    side:str
    size:str
    generation:int=1
    mount:tuple=(0.,0.,.012)
    tilt:float=0.
    shift:float=0.
    sensor:float=0.
    strap:float=.58
    thumb:float=.024

    def __post_init__(self):
        require(self.side in ('left','right') and self.size in SCALES and self.generation==1,'calibration')
        require(len(self.mount)==3 and max(map(abs,self.mount))<=.04 and
                all(map(math.isfinite,self.mount)) and .25<=self.strap<=.9 and .012<=self.thumb<=.04 and
                abs(self.tilt)<=.45 and abs(self.shift)<=.035 and abs(self.sensor)<=.05,'dimensions')

    @property
    def scale(self):
        return SCALES[self.size]

    def profile(self):
        return dict(schema='fit/1',config=dc.asdict(self),lengths_m=(LENGTHS*self.scale).tolist(),
                    palm_m=.086*self.scale,upper_m=.285*self.scale,forearm_m=.26*self.scale,
                    shoulders_m=.38*self.scale)

    @classmethod
    def load(cls,path,side):
        obj=json.loads(path.read_text(encoding='utf8'))
        m=cls(**dict(obj['config'],mount=tuple(obj['config']['mount'])))
        require(m.side==side and json.loads(json.dumps(m.profile()))==obj,'wrong_side_or_dimensions')
        return m

    def joints(self, controls):
        # XR wrist=1, palm=2, thumb 3..6, index..little 7..26 (no sentinel row).
        q=np.array(ordered(CHANNELS,controls)).reshape(5,4)*RANGE
        q[:,3]-=RANGE[:,3]/2
        points=[[0.,0.,0.],[0.,.046,0.]]
        for i,(a,b,c,yaw) in enumerate(q):
            if i==0:
                p=np.array([-self.thumb,.029,0.])
                yaw+=.83
            else:
                p=np.array([(-.031,-.01,.011,.031)[i-1],(.086,.090,.084,.074)[i-1],0.])
                points.append(p*.35)
            points.append(p)
            for length,angle in zip(LENGTHS[i],(a,a+b,a+b+c)):
                v=np.array([-math.sin(yaw)*math.cos(angle),math.cos(yaw)*math.cos(angle),-math.sin(angle)])
                p=p+length*v
                points.append(p)
        return np.array(points)*self.scale*[1 if self.side=='right' else -1,1,1]

    def estimate(self, points, valid):
        p=np.asarray(points,dtype=float)*[1 if self.side=='right' else -1,1,1]
        require(p.shape==(26,3) and len(valid)==26,'layout')
        out=[]
        for i,start in enumerate((2,7,12,17,22)):
            v=np.diff(p[start:start+4],axis=0)
            norm=np.linalg.norm(v,axis=1)
            require(all(valid[start:start+4]) and np.isfinite(v).all() and
                    np.allclose(norm,LENGTHS[i]*self.scale,rtol=.12),'occluded_or_lengths')
            v/=norm[:,None]
            a=math.asin(-np.clip(v[0,2],-1,1))
            b,c=np.arccos(np.clip(np.sum(v[1:]*v[:-1],axis=1),-1,1))
            yaw=math.atan2(-v[0,0],v[0,1])-(.83 if i==0 else 0)
            out+=list(np.array([a,b,c,yaw])/RANGE[i]+[0,0,0,.5])
        return np.clip(out,0,1)


def mirror(q):
    h=np.diag([-1.,1.,1.])
    return Rotation.from_matrix(h@Rotation.from_quat(q).as_matrix()@h).as_quat()


def channels_report():
    rows=[]
    for i,name in enumerate(CHANNELS):
        f,j=divmod(i,4)
        start=(3,8,13,18,23)[f]
        axis=['yaw','mcp','dip','yaw'][j] if f==0 else ['mcp','pip','follower','yaw' if f<3 else 'NA'][j]
        rows.append(dict(channel=name,xr_ids=list(range(start,start+4)),unit='rad',
                         positive='flex' if j!=3 else 'spread/opposition',range_rad=RANGE[f,j],
                         inferred=True,mechanism='passive' if j==3 else 'active candidate',
                         RH5=axis,ZRH300='aggregate bend only'))
    return rows


def configurations():
    for side in ('right','left'):
        for size in SCALES:
            yield Calibration(side,size)


def gestures():
    for name,c in [('open',0.),('half',.5),('fist',1.),('cylinder',.69)]:
        yield name,pose(c)
    for name,active in [('opposition',[0]),('lateral',[0,1]),('pinch',[0,1]),('index',[1])]:
        s=list(pose(0.))
        for i in active:
            s[4*i:4*i+3]=[.76,.52,.31] if i==0 else [.72,.59,.55]
        s[3]=.93 if name=='opposition' else .65 if name=='pinch' else .5
        yield name,tuple(s)
    for i,f in enumerate(DIGITS):
        s=list(pose(.8))
        s[4*i:4*i+3]=[0.,0.,0.]
        yield 'extend_'+f,tuple(s)


def segment_gap(a,b,c,d):
    # Closest points on two finite segments, including parallel and endpoint cases.
    u=b-a
    v=d-c
    w=a-c
    uu,uv,vv,uw,vw=u@u,u@v,v@v,u@w,v@w
    require(uu>1e-14 and vv>1e-14,'degenerate')
    denom=uu*vv-uv*uv
    clamp=lambda t:max(0.,min(1.,t))
    t=clamp((uu*vw-uv*uw)/denom) if denom>1e-16 else 0.
    s=clamp((uv*t-uw)/uu)
    t=clamp((vw+uv*s)/vv)
    return float(np.linalg.norm(w+s*u-t*v))


def assembly(m,controls,mechanism,returning=False):
    human=m.joints(controls)
    q=np.asarray(controls).reshape(5,4).copy()
    if mechanism=='tendon':
        q[:,2]=.72*q[:,1]
        q[:,:3]+=.025 if returning else -.025
    elif mechanism=='link':
        q[:,:3]+=.008 if returning else -.008
    elif mechanism!='capture':
        raise ValueError('mechanism')
    nominal=m.joints(np.clip(q.flatten(),0,1))
    rotation=Rotation.from_euler('x',m.tilt)
    centers=rotation.apply(nominal)+[m.shift,0.,0.]
    dorsal=centers+m.mount
    return human,centers,dorsal


def fit(m,q,mechanism,returning=False):
    h,c,d=assembly(m,q,mechanism,returning)
    segs=[(i,j) for i in (2,7,12,17,22) for j in range(i,i+3)]
    gaps=[(segment_gap(d[j],d[j+1],h[k],h[k+1])-.008,j,k)
          for _,j in segs for k in range(7,10)]
    gap,j,k=min(gaps)
    axis=np.linalg.norm(h-c,axis=1)
    tips=[5,10,15,20,25]
    return dict(axis_mm=1000*max(axis),worst_joint=int(np.argmax(axis))+1,
                index_error_mm=1000*axis[10],tip_mm=1000*max(axis[tips]),
                gap_mm=1000*gap,pair=[j+1,k+1],interference=gap<0,
                strap_m=(d[7]+m.strap*(d[8]-d[7])).tolist(),
                sensor_mm=1000*abs(m.sensor))


def drawings(out,m,mechanism,solver=assembly,suffix='',skin_radius_mm=5):
    # OpenSCAD uses mm. Differentiate axes, synthetic hand, drive and quick-release envelope.
    lines=['// Synthetic review only. mm. Wrist origin, +Y distal, +Z dorsal.',
           '$fn=24;', 'module bar(a,b,r){hull(){translate(a)sphere(r);translate(b)sphere(r);}}']
    def bar(a,b,r,color):
        pt=lambda v:str(np.round(v*1000,3).tolist())
        lines.append(f'color("{color}") bar({pt(a)},{pt(b)},{r});')
    h,c,d=solver(m,pose(.38),mechanism,False)
    for i in (2,7,12,17,22):
        bar(h[1],h[i],6,'wheat')
        bar(d[1],d[i],2,'grey')
        for j in range(i,i+3):
            bar(h[j],h[j+1],skin_radius_mm,'wheat')
            bar(d[j],d[j+1],1 if mechanism=='tendon' else 2,'teal')
            bar(c[j],d[j],1.5,'orange')
    bar(d[0],d[1],3,'grey')
    bar(d[0],d[0]+[0,0,.025],5,'red')
    (out/f'{m.side}-{m.size}-{mechanism}{suffix}.scad').write_text('\n'.join(lines),encoding='utf8')


def scan(out):
    rows=[]
    poses=[]
    table(out/'channels.csv',channels_report())
    for m in configurations():
        path=out/f'{m.side}-{m.size}.json'
        save(path,m.profile())
        assert Calibration.load(path,m.side)==m
        for mech in ('link','tendon','capture'):
            drawings(out,m,mech)
            for frame in range(41):
                q=pose(1-abs(20-frame)/20)
                rows.append(dict(side=m.side,size=m.size,mechanism=mech,frame=frame,
                                 **fit(m,q,mech,frame>20)))
        for name,q in gestures():
            h=m.joints(q)
            gap=float(np.linalg.norm(h[5]-h[10]))
            poses.append(dict(side=m.side,size=m.size,gesture=name,pinch_gap_m=gap,
                reachable=gap<=.015 if name in ('pinch','lateral','opposition') else None,
                **fit(m,q,'link')))
    table(out/'fit.csv',rows)
    table(out/'poses.csv',poses)
    worst=[]
    for m in configurations():
        for mech in ('link','tendon','capture'):
            subset=[r for r in rows if (r['side'],r['size'],r['mechanism'])==(m.side,m.size,mech)]
            worst.append(min(subset,key=lambda r:r['gap_mm']))
    table(out/'worst.csv',worst)
    return dict(frames=len(rows),interference=sum(int(r['interference']) for r in rows),
                poses=len(poses),pinch_rejected=sum(r['reachable'] is False for r in poses))
