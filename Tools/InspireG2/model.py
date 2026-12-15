"""Extract SI model data without touching the original package. No Unity dependency."""
from pathlib import Path
from hashlib import sha256
import sys,xml.etree.ElementTree as ET,json,struct,shutil
names="pinky_mcp ring_mcp middle_mcp middle_yaw index_mcp index_yaw pinky_pip ring_pip middle_pip index_pip thumb_yaw thumb_mcp thumb_dip".split()
order=[12,10,8,7,5,4,13,11,9,6,1,2,3]
def vec(x):return list(map(float,x.split()))
def digest(p):return sha256(p.read_bytes()).hexdigest()
def build(src,out):
    doc=ET.parse(src/'right.urdf')
    links={x.get('name'):x for x in doc.findall('link')}
    joints={x.find('child').get('link'):x for x in doc.findall('joint')}
    cfg=(src/'config.yml').read_text(encoding='utf8').split('\nright:')[1].split('target_joint_names:')[1].strip().splitlines()[:13]
    dev=['right_'+x+'_joint' for x in names]
    assert [cfg[k-1].strip()[2:] for k in order]==dev
    nodes=[]; seen=[]; lo=[0.]*13; hi=lo.copy()
    hashes={}
    for f in ['right.urdf','config.yml','package.xml','LICENSE']: hashes[f]=digest(src/f)
    while len(seen)<len(links):
        before=len(seen)
        for name,x in links.items():
            if name in seen:continue
            j=joints.get(name)
            parent=j.find('parent').get('link') if j is not None else None
            if parent and parent not in seen:continue
            stl=x.find('visual/geometry/mesh')
            f=stl.get('filename').split('/')[-1]
            assert stl.get('scale','1 1 1')=='1 1 1'
            assert all(not any(vec(x.find('visual/origin').get(k))) for k in ('xyz','rpy'))
            data=(src/f).read_bytes()
            count=struct.unpack_from('<I',data,80)[0]
            assert count and len(data)==84+count*50 and not data.startswith(b'version https')
            hashes[f]=digest(src/f)
            n=dict(link=name,mesh=f,parent=seen.index(parent) if parent else -1,drive=-1,ratio=0,offset=0,xyz=[0]*3,rpy=[0]*3,axis=[0]*3)
            if j is not None:
                n.update(joint=j.get('name'),xyz=vec(j.find('origin').get('xyz')),rpy=vec(j.find('origin').get('rpy')))
                if j.get('type')!='fixed':
                    assert j.get('type')=='revolute'
                    a,b=[float(j.find('limit').get(k)) for k in ('lower','upper')]
                    m=j.find('mimic')
                    d=dev.index(m.get('joint') if m is not None else n['joint'])
                    k=float(m.get('multiplier')) if m is not None else 1
                    c=float(m.get('offset','0')) if m is not None else 0
                    n.update(drive=d,axis=vec(j.find('axis').get('xyz')),ratio=k,offset=c,lower=a,upper=b,follower=m is not None)
                    if m is None:lo[d],hi[d]=a,b
                    else:
                        u,v=sorted(((a-c)/k,(b-c)/k))
                        lo[d],hi[d]=max(lo[d],u),min(hi[d],v)
            seen.append(name);nodes.append(n)
        assert len(seen)>before
    assert len(nodes)==32 and sum(n.get('follower',False) for n in nodes)==5
    assert sum(n['drive']>=0 for n in nodes)==18 and order[10]==1 and order[0]==12
    for n in nodes:
        d=n['drive']
        if d<0:continue
        for i in range(101):
            a=(lo[d]+(hi[d]-lo[d])*i/100)*n['ratio']+n['offset']
            assert n['lower']-1e-7<=a<=n['upper']+1e-7
    out.mkdir(exist_ok=True,parents=True)
    model=dict(nodes=nodes,names=dev,lo=lo,hi=hi,configIndex=order,side='Right',deviceCalibration='unknown; not protocol angles',version='TianGong-01adf773-SI-1',sign=[1]*13,zero=[0]*13)
    (out/'G2Model.json').write_text(json.dumps(model,indent=2))
    (out/'G2Sources.json').write_text(json.dumps(hashes,indent=2))
    if '--mesh' in sys.argv:
        with (out/'G2Geometry.bytes').open('wb') as stream:
            for n in nodes:stream.write((src/n['mesh']).read_bytes())
    print(len(nodes),hi,seen)
if __name__=='__main__':build(Path(sys.argv[1]),Path(sys.argv[2]))
