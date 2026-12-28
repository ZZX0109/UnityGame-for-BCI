"""O05–07 O15–17. Paired line-segment envelopes for synthetic design review."""
import dataclasses as dc
import math
import numpy as np
from scipy.spatial.transform import Rotation
from .geometry import Calibration, RANGE, LENGTHS, assembly, configurations, gestures, drawings
from .common import pose, table, require, save

ROOTS=(2,7,12,17,22)
A=np.array([r+i for r in ROOTS for i in range(3)])


def gaps(a,b,c,d):
    """All squared distances to endpoints plus the interior stationary point."""
    a,b=a[:,None,:],b[:,None,:]
    c,d=c[None,:,:],d[None,:,:]
    u,v,w=b-a,d-c,a-c
    dot=lambda x,y:np.sum(x*y,axis=-1)
    uu,uv,vv,uw,vw=dot(u,u),dot(u,v),dot(v,v),dot(u,w),dot(v,w)
    require(np.all(uu>1e-14) and np.all(vv>1e-14),'collapsed')
    det=uu*vv-uv*uv
    tr=np.maximum(1e-24,det)
    s=(uv*vw-vv*uw)/tr
    t=(uu*vw-uv*uw)/tr
    def dist(i,j):
        return np.linalg.norm(w+np.asarray(i)[...,None]*u-np.asarray(j)[...,None]*v,axis=-1)
    clamp=lambda x:np.clip(x,0,1)
    internal=np.where((det>1e-21)&(s>=0)&(s<=1)&(t>=0)&(t<=1),dist(s,t),np.inf)
    return np.minimum.reduce([dist(0,clamp(vw/vv)),dist(1,clamp((vw+uv)/vv)),
                              dist(clamp(-uw/uu),0),dist(clamp((uv-uw)/uu),1),internal])


def articulated(m,q,mech,back):
    h,c,d=assembly(m,q,mech,back)
    # Bisector of adjacent dorsal normals. Never change participant bone lengths.
    for digit,base in enumerate(ROOTS):
        yaw=(q[digit*4+3]-.5)*RANGE[digit,3]+(.83 if digit==0 else 0)
        tangent=np.array([math.cos(yaw)*(1 if m.side=='right' else -1),math.sin(yaw),0.])
        if m.side=='left':tangent=-tangent
        tangent=Rotation.from_euler('x',m.tilt).apply(tangent)
        normals=np.cross(tangent,np.diff(c[base:base+4],axis=0))
        normals/=np.linalg.norm(normals,axis=1,keepdims=True)
        for k in range(4):
            n=normals[max(k-1,0)]+normals[min(k,2)]
            d[base+k]=c[base+k]+np.array(m.mount[:2]+(0.,))+m.mount[2]*n/np.linalg.norm(n)
    return h,c,d


def inspect(m,q,mech,back,flex):
    h,c,d=(articulated if flex else assembly)(m,q,mech,back)
    radius=.001 if mech=='tendon' else .002
    distance=gaps(d[A],d[A+1],h[A],h[A+1])-(radius+.006)
    n,k=np.unravel_index(np.argmin(distance),distance.shape)
    # Cable or bar interference between different fingers, excluding common pivots.
    separate=gaps(d[A],d[A+1],d[A],d[A+1])-radius*2
    separate[np.eye(5,dtype=bool).repeat(3,0).repeat(3,1)]=np.inf
    ties=d[A]+m.strap*(d[A+1]-d[A])
    pads=c[A]+m.strap*(c[A+1]-c[A])
    wrist_clear=gaps(d[[0]],(d[[0]]+[0,0,.025]),h[A],h[A+1]).min()-.011
    clear=min(distance.min(),separate.min(),wrist_clear)
    return dict(clearance_mm=1000*clear,clash=bool(clear<0),human_mm=1000*distance[n,k],
        joints=[int(A[n])+1,int(A[k])+1],between_mm=1000*separate.min(),release_mm=1000*wrist_clear,
        strap_mm=1000*np.max(np.linalg.norm(ties-pads,axis=1)),axis_mm=1000*np.max(np.linalg.norm(h-c,axis=1)),
        index_tip_mm=1000*np.linalg.norm(h[10]-c[10]),web_mm=1000*np.linalg.norm(h[3]-h[7]),
        sensor_offset_mm=1000*abs(m.sensor),path_mm=1000*np.sum(np.linalg.norm(d[A+1]-d[A],axis=1)))


def identify(m):
    # Estimate scale on three calibration poses and keep the remaining poses hidden.
    frames=list(gestures())
    observed=[m.joints(q) for _,q in frames[:3]]
    lengths=np.vstack([np.linalg.norm(p[A+1]-p[A],axis=1) for p in observed])
    scale=float(np.median(lengths/LENGTHS.ravel()))
    selected=min((.86,1.,1.16),key=lambda s:abs(scale-s))
    profile=dc.replace(m,size={.86:'S',1.:'M',1.16:'L'}[selected])
    errs=[]
    for name,q in frames[3:]:
        p=m.joints(q)
        qhat=profile.estimate(p,[True]*26)
        err=np.linalg.norm(profile.joints(qhat)-p,axis=1)
        errs.append(dict(side=m.side,size=m.size,scale=scale,held_out=name,
                         max_mm=1000*max(err),worst=int(np.argmax(err))+1))
    return errs


def scan_all(out):
    out.mkdir()
    rows=[];fits=[];faults=[];summary=[];holdout=[]
    for m in configurations():
        fits.extend(identify(m))
        for mech in ('link','tendon','capture'):
            # A separate cable guide proposed after the first scan. Challenge it on new poses.
            test=dc.replace(m,mount=(0.,0.,.016)) if mech=='tendon' else m
            drawings(out,test,mech,articulated,'-pivot')
            for name,q in list(gestures())[3:]:
                for mounting,offset,tilt in [('nominal',0,0),('shift',.003,-.04),('inclined',-.002,.05)]:
                    sample=dc.replace(test,shift=offset,tilt=tilt)
                    holdout.append(dict(side=m.side,size=m.size,mechanism=mech,mounting=mounting,
                        pose=name,guide_mm=1000*sample.mount[2],**inspect(sample,q,mech,False,True)))
            for flex in (False,True):
                batch=[]
                for frame in range(41):
                    q=pose(1-abs(20-frame)/20)
                    batch.append(dict(side=m.side,size=m.size,mechanism=mech,articulated=flex,
                        frame=frame,**inspect(m,q,mech,frame>20,flex)))
                rows.extend(batch)
                worst=min(batch,key=lambda r:r['clearance_mm'])
                summary.append(dict(**worst,collision_frames=sum(r['clash'] for r in batch)))
        for problem,changes in [('nominal',{}),('rotation',dict(tilt=.2)),('shift',dict(shift=.02)),
                                ('sensor',dict(sensor=.012)),('known_collision',dict(mount=(0.,0.,0.)))]:
            row=inspect(dc.replace(m,**changes),pose(.5),'link',False,True)
            if problem=='known_collision':require(row['clash'],'positive_control')
            faults.append(dict(problem=problem,side=m.side,size=m.size,**row))
    for name,data in [('envelopes',rows),('worst',summary),('challenge',holdout),('calibration',fits),('perturbations',faults)]:
        table(out/(name+'.csv'),data)
    save(out/'guide-summary.json',{k:dict(total=sum(r['mounting']==k for r in holdout),
        clash=sum(r['mounting']==k and r['clash'] for r in holdout)) for k in ('nominal','shift','inclined')})
    return {str(flex):sum(r['clash'] for r in rows if r['articulated']==flex) for flex in (False,True)}
