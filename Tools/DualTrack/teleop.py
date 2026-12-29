"""Right-only RH5 simulation and feedback-only wrist takeover. O04 O11 O13 O15 O19."""
import math
import json
import numpy as np
from scipy.spatial.transform import Rotation
from scipy.optimize import least_squares
from .common import ROOT, require, pose, ordered, CHANNELS, table
from .geometry import Calibration, gestures, configurations, mirror, RANGE

G2=json.loads((ROOT/'Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json').read_text())
LO,HI=map(np.array,(G2['lo'],G2['hi']))
ORIGINS=[Rotation.from_euler('xyz',n['rpy']).as_matrix() for n in G2['nodes']]


def fk(x,chain=None):
    require(np.shape(x)==(13,) and np.all((x>=LO)&(x<=HI)),'joint_limit')
    links=[]; tips={}; followers=[]
    for node,offset in zip(G2['nodes'],ORIGINS):
        v,r=links[node['parent']] if node['parent']>=0 else (np.zeros(3),np.eye(3))
        v=v+r@node['xyz']
        r=r@offset
        if node['drive']>=0:
            a=x[node['drive']]*node['ratio']+node['offset']
            if node['follower']:
                followers.append(a)
            a=np.clip(a,node['lower'],node['upper'])
            r=r@Rotation.from_rotvec(a*np.array(node['axis'])).as_matrix()
        links.append((v,r))
        if node['link'].endswith('_force_sensor'):
            # Same contact centre and local normal as Mechanism.cs / FK.Set.
            pad=v+r@np.array([0.,.001,-.005])
            tips[node['link']]=[*pad,*r[:,2]]
    if chain is not None:chain.extend(links)
    return np.array([tips['right_'+name+'_force_sensor']
                     for name in ('thumb','index','middle','ring','pinky')]),np.array(followers)


def named(names,values,side='right',explicit_mirror=False):
    require(side=='right' or (side=='left' and explicit_mirror),'right_only')
    c=ordered(names,values)
    out=[]
    for name in G2['names']:
        _,digit,joint,_=name.split('_')
        i=('thumb','index','middle','ring','pinky').index(digit)*4
        t={'yaw':(.82*c[0]+2*(c[3]-.5) if i==0 else 1-2*c[i+3]),
           'mcp':(c[i] if i else .5*(c[0]+c[1])),'pip':c[i+1],'dip':c[i+2]}[joint]
        out.append(t)
    return np.clip(HI*out,LO,HI)


def feature(x):
    p,_=fk(x)
    return np.r_[(p[:,:3]-p[0,:3]).flatten(),.015*p[:,3:].flatten()]


# Open-hand calibration. Human +X (ulnar) -> -Y, +Y (distal) -> +Z,
# +Z (dorsal) -> -X. Keep measured model pad offsets, rotate by the
# change in each distal segment rather than adding unnormalised vectors.
HUMAN_TO_G2=np.array([[0.,0.,-1.],[-1.,0.,0.],[0.,1.,0.]])


def operator_feature(m,q):
    def vectors(c):
        a=m.joints(c)@HUMAN_TO_G2.T
        tip=a[[5,10,15,20,25]]
        d=tip-a[[4,9,14,19,24]]
        return tip-tip[0],d/np.linalg.norm(d,axis=1)[:,None]
    neutral=feature(named(CHANNELS,pose(0.)))
    p0,u=vectors(pose(0.))
    p,v=vectors(q)
    cross=np.cross(u,v)
    sizes=np.linalg.norm(cross,axis=1)
    dot=np.einsum('ij,ij->i',u,v)
    require(not np.any((sizes<1e-10)&(dot<0)),'antipodal_direction')
    angle=np.arctan2(sizes,dot)
    axis=cross/np.maximum(1e-15,sizes[:,None])
    normals=Rotation.from_rotvec(axis*angle[:,None]).apply(neutral[15:].reshape(5,3))
    return np.r_[neutral[:15]+(p-p0).flatten(),normals.flatten()]


def optimize(goal,prior,initial):
    require(goal.shape==(30,) and np.isfinite(goal).all() and np.linalg.norm(goal)<1.,'singular')
    return least_squares(lambda x:np.r_[feature(x)-goal,.005*(x-prior),.004*(x-initial)],
                         initial,bounds=(LO,HI),max_nfev=16).x


class Wrist:
    def __init__(self,scale=1.,spin=1.,basis=None):
        require(0<scale<=2 and 0<spin<=2,'scale')
        self.scale,self.spin=scale,spin
        self.basis=Rotation.identity() if basis is None else Rotation.from_quat(basis)
        self.frozen=False
        self.last=None
        self.count=0

    def step(self,xyz,quat,actual,clutch=False,takeover=False):
        require(np.isfinite(xyz).all() and np.isfinite(quat).all() and abs(np.linalg.norm(quat)-1)<1e-5,'pose')
        require(np.shape(actual[0])==(3,) and np.isfinite(actual[0]).all() and
                np.shape(actual[1])==(4,) and abs(np.linalg.norm(actual[1])-1)<1e-5,'feedback')
        q=Rotation.from_quat(quat)
        if self.last is None or takeover or self.frozen and not clutch:
            self.count+=int(self.last is not None)
            self.anchor=(np.array(xyz),q,np.array(actual[0]),Rotation.from_quat(actual[1]))
            self.last=(self.anchor[2].copy(),self.anchor[3].as_quat())
        self.frozen=clutch
        if not clutch:
            start,r0,base,orient=self.anchor
            p=base+self.scale*self.basis.apply(np.asarray(xyz)-start)
            v=self.basis.apply((q*r0.inv()).as_rotvec())*self.spin
            self.last=(np.clip(p,-.45,.45),(Rotation.from_rotvec(v)*orient).as_quat())
        return tuple(a.copy() for a in self.last)


def capture(out):
    rows=[]
    for m in configurations():
        for kind in ('tracked','angle','encoder','bend'):
            for fault in ('clean','drift','saturation','hysteresis','missing','cross'):
                history=np.zeros(20)
                errors=[]
                for k in range(101):
                    q=np.array(pose(.45-.45*math.cos(k*math.pi/50)))
                    q[4:7]*=.65
                    x=m.estimate(m.joints(q),[True]*26) if kind=='tracked' else q.copy()
                    if kind=='encoder':
                        # Separate 10-bit encoder simulation, not a joint angle echo.
                        x=np.rint(x*1023)/1023
                    if kind=='bend':
                        x=x.reshape(5,4)
                        x[:,:3]=x[:,:3].mean(axis=1)[:,None]
                        x=x.flatten()
                    if fault=='drift': x+=k*.0004
                    if fault=='saturation': x=np.minimum(x,.68)
                    if fault=='cross': x=.9*x+.1*np.roll(x,4)
                    if fault=='hysteresis': x=.68*x+.32*history
                    history=x.copy()
                    if fault=='missing' and 41<=k<=60: x[4:8]=np.nan
                    if kind in ('encoder','bend'): x[3::4]=np.nan
                    errors.append((x-q).reshape(5,4)*RANGE)
                errors=np.array(errors)
                rows.append(dict(side=m.side,size=m.size,source=kind,fault=fault,
                    mae_rad=np.nanmean(abs(errors),axis=(0,2)).tolist(),
                    worst_rad=float(np.nanmax(abs(errors))),missing=float(np.isnan(errors[:,:,:3]).mean()),
                    observed_dof={'tracked':20,'angle':20,'encoder':15,'bend':5}[kind],
                    inferred='three flexions per aggregate' if kind=='bend' else 'tracking angles' if kind=='tracked' else 'none',
                    human_assist=0))
    table(out/'capture.csv',rows)
    records=[]
    m=Calibration('right','M')
    last={k:np.zeros(13) for k in ('scalar','named','optimized')}
    for name,q in gestures():
        goal=operator_feature(m,q)
        base=named(CHANNELS,q)
        x=optimize(goal,last['optimized'],base)
        for method,a in [('scalar',named(CHANNELS,pose(sum(q[::4])/5))),('named',base),('optimized',x)]:
            e=feature(a)-goal
            tip=np.linalg.norm(e[:15].reshape(5,3),axis=1)
            direct=2*np.arcsin(np.clip(np.linalg.norm(e[15:].reshape(5,3),axis=1)/.03,0,1))
            pads,followers=fk(a)
            distances=np.linalg.norm(pads[1:,:3]-pads[0,:3],axis=1)
            records.append(dict(gesture=name,method=method,tip_mm=(1000*tip).tolist(),
                thumb_distances_mm=(1000*distances).tolist(),closest_digit=1+int(np.argmin(distances)),
                direction_rad=direct.tolist(),max_mm=1000*max(tip),delta_rad=float(max(abs(a-last[method]))),
                saturated=int(np.sum((a<=LO+1e-5)|(a>=HI-1e-5))),q=a.tolist(),followers=fk(a)[1].tolist()))
            last[method]=a
    table(out/'retarget.csv',records)
    return dict(capture=len(rows),retarget=len(records))
