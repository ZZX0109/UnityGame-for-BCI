"""B7 independent MuJoCo audit of numerical models in the actual Windows R6 assembly.
O01/02/05/20. No device access. Equivalence of coefficients is not patient identification.
"""
import csv
from itertools import groupby, product
import json
import math
from pathlib import Path
import sys
import numpy as np
from .common import ROOT, save, table, require
from .experiment import Prop

HOME=math.pi/9
DT=.01


def arm_xml(two,upper=.295,fore=.265,inertia=1.,friction=1.,mass=1.):
    # Factor M(q)=[[.26+.07 cos(q2), .06+.035 cos(q2)], [..., .06]].
    # Equivalent gravity gives the interaction .29 sin(q1+q2) for this length.
    a=.295
    m,n=1.5,.5
    r2=.035/(n*a)
    g=.29/(n*r2)
    r1=(.9/g-n*a)/m
    j1=.26-.06-n*a*a-m*r1*r1
    j2=.06-n*r2*r2
    if not two:
        g=0.;r2=0.;j2=.095
    def body(name,l,r,weight,j,damping,k,rest,child):
        j*=inertia
        return f'''<body name="{name}" pos="0 {-l} 0">
        <joint name="{name}" type="hinge" axis="0 0 1" damping="{friction*damping}"
               stiffness="{k}" springref="{rest}"/>
        <inertial pos="0 {-r} 0" mass="{weight*mass}" diaginertia="{j} {j} {j}"/>
        {child}</body>'''
    child=body('elbow',upper if two else 0,r2,n,j2,1.1,3,HOME,
               f'<site name="end" pos="0 {-fore} 0"/>')
    if two:child=body('shoulder',0,r1,m,j1,2.3,5,0,child)
    return f'''<mujoco><compiler angle="radian"/><option timestep=".01" gravity="0 {-g} 0"
            integrator="Euler"><flag eulerdamp="disable"/></option><worldbody>{child}</worldbody></mujoco>'''


def forces(k,h):
    t=min(1.,k/100)
    t=t*t*(3-2*t)
    a=math.radians([26,45,62][h])*t
    b=HOME+(math.radians([65,85,97][h])-HOME)*t
    g=.29*math.sin(a+b)
    return np.array([.88*(5*a+.9*math.sin(a)+g),.88*(3*(b-HOME)+g)])


def endpoint(q):
    a=q[0] if len(q)==2 else 0.
    return np.array([.295*math.sin(a)+.265*math.sin(sum(q)),
                     -.295*math.cos(a)-.265*math.cos(sum(q)),0.]) if len(q)==2 else np.array(
                     [.265*math.sin(q[0]),-.265*math.cos(q[0]),0.])


def integrate(mj,xml,series,two):
    m=mj.MjModel.from_xml_string(xml)
    d=mj.MjData(m)
    d.qpos[:]=[0,HOME] if two else [.52]
    plus=np.zeros(m.nq);minus=plus.copy()
    for row in series:
        k=int(row['step'])
        if two:
            aid=np.array([float(row['aid1']),float(row['aid2'])])
            request=forces(k,int(row['height']))
            reference=[float(row['shoulder']),float(row['elbow'])]
        else:
            aid=np.array([float(row['aid'])])
            request=np.array([float(row['input'])])
            reference=[float(row['q'])]
        start=d.qpos.copy()
        d.qfrc_applied[:]=aid+request
        mj.mj_step(m,d)
        mj.mj_forward(m,d)
        plus+=np.maximum(0,aid*(d.qpos-start))
        minus+=np.minimum(0,aid*(d.qpos-start))
        yield dict(step=k,ms=(k+1)*10,mode=row['mode'],height=row.get('height'),reference=reference,
            input_nm=request.tolist(),aid_nm=aid.tolist(),q_rad=d.qpos.tolist(),
            angle_error_rad=float(np.max(abs(d.qpos-reference))),
            end_error_mm=float(1000*np.linalg.norm(d.site('end').xpos-endpoint(reference))),
            positive_j=plus.tolist(),negative_j=minus.tolist(),
            work_error_j=float(max(abs(sum(plus)-float(row['positive'])),abs(sum(minus)-float(row['negative'])))))


def cup(mj,source,out):
    # Identical recorded model motion. The same pad mask is replayed as input;
    # the compliant off-table response and unilateral support are integrated independently.
    xml='''<mujoco><option timestep=".01" gravity="0 0 -9.81" integrator="Euler"/>
    <worldbody><geom type="plane" size="1 1 .01" friction=".64 .005 .0001"/>
    <body pos="0 0 .06875">
    <joint type="slide" axis="1 0 0"/><joint type="slide" axis="0 0 1"/>
    <joint type="slide" axis="0 1 0"/>
    <geom type="cylinder" size=".04 .06875" mass=".075" friction=".64 .005 .0001"/>
    </body></worldbody></mujoco>'''
    (out/'contact.xml').write_text(xml,encoding='utf8')
    m=mj.MjModel.from_xml_string(xml)
    data=mj.MjData(m)
    steps=json.loads(source.read_text(encoding='utf8'))['frames']
    offset=None
    rows=[]
    for i,row in enumerate(steps):
        hand=np.array(row['model'][:3])
        data.qfrc_applied[:]=0.
        if offset is not None and row['pads']:
            data.qfrc_applied[:]=.075*(1900*(hand+offset-data.qpos)-76*data.qvel+[0,9.81,0])
        mj.mj_step(m,data)
        mj.mj_forward(m,data)
        if row['owner'] and offset is None:offset=data.qpos.copy()-hand
        if not row['owner']:offset=None
        support=bool(data.ncon and abs(data.qvel[1])<.005)
        rows.append(dict(step=i,ms=row['ms'],reference=row['position'],mj_m=data.qpos.tolist(),
            delta_mm=float(np.linalg.norm(data.qpos-row['position'])*1000),pads=row['pads'],
            support=support,reference_support=row['table'],event_diff=support!=row['table']))
    table(out/'contact.csv',rows)
    return dict(steps=len(rows),first_difference_ms=next((r['ms'] for r in rows if r['event_diff']),None),
        peak_mm=max(r['delta_mm'] for r in rows),support_differences=sum(r['event_diff'] for r in rows),
        independent_hold=False)


def study(folder,source,out):
    import mujoco as mj
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    stats=[];sensitivity=[]
    for name in ('elbow','arm'):
        two=name=='arm'
        xml=arm_xml(two)
        (out/(name+'.xml')).write_text(xml,encoding='utf8')
        with (folder/(name+'.csv')).open(encoding='utf-8-sig') as f:records=list(csv.DictReader(f))
        trials=[]
        for key,group in groupby(records,key=lambda r:(r['mode'],r.get('height'))):
            part=list(group)
            x=list(integrate(mj,xml,part,two))
            trials.extend(x)
            stats.append(dict(name=name,mode=key[0],height=key[1],steps=len(x),
                max_rad=max(r['angle_error_rad'] for r in x),max_mm=max(r['end_error_mm'] for r in x),
                max_work_j=max(r['work_error_j'] for r in x),
                first_over_1mm=next((r['ms'] for r in x if r['end_error_mm']>1),None)))
            if key==('Bounded','1'):
                for field,base in [('upper',.295),('fore',.265),('inertia',1.),('friction',1.),('mass',1.)]:
                    for factor in (.85,1.,1.15):
                        s=arm_xml(True,**{field:factor*base})
                        path=list(integrate(mj,s,part,True))
                        sensitivity.append(dict(parameter=field,factor=factor,value=base*factor,
                            peak_mm=max(r['end_error_mm'] for r in path),end_mm=path[-1]['end_error_mm']))
        table(out/(name+'.csv'),trials)
    table(out/'comparison.csv',stats)
    table(out/'sensitivity.csv',sorted(sensitivity,key=lambda r:-r['peak_mm']))
    summary=dict(mujoco=mj.__version__,source_dll=(folder/'assembly.sha256').read_text().strip(),
                 scenarios=len(stats),steps=sum(r['steps'] for r in stats),peak_mm=max(r['max_mm'] for r in stats),
                 peak_rad=max(r['max_rad'] for r in stats),peak_work_j=max(r['max_work_j'] for r in stats),
                 cup=cup(mj,source,out))
    print(summary)
    save(out/'summary.json',summary)
    require(len(stats)==19 and summary['steps']==6840 and summary['peak_mm']<.01 and
            summary['peak_rad']<1e-5 and summary['peak_work_j']<1e-5,'model_mismatch')


if __name__=='__main__':
    study(*map(Path,sys.argv[1:]))
