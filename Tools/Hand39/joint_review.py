"""Annotate surface intersections using the bore incidence table used in prepare.py.
Input positions and distances are world millimetres. A shared pin is not a waiver.
"""
from contacts import load,Path,np,csv,fcl,sys,collections
import json
base=Path(sys.argv[1])
groups=json.loads((base/'Fit/chains.json').read_text())
owners=[(1,),(3,),(1,4),(3,4),(3,2),(4,5),(2,5),(2,6),(0,5),(0,6)]
joints={}
for finger,g in enumerate(groups):
    for j,ids in enumerate(owners):
        if len(ids)!=2:continue
        pair=tuple(sorted('H39_%02d'%g['ids'][i] for i in ids))
        joints[pair]=(finger,j)
def rows(path):
    with path.open(encoding='utf-8-sig') as fp:return list(csv.DictReader(fp))
by_pair=collections.defaultdict(list);summary=[]
for study in ('Release','Stress'):
    seen={}
    for x in rows(base/study/'hits.csv'):
        a,b=x['a'],x['b']
        if not (a.startswith('H39_') and b.startswith('H39_')):continue
        pair=tuple(sorted((a,b)))
        by_pair[pair].append((study,x['pose'],int(x['trianglePairsCapped1024'])))
    for x in rows(base/study/'distances.csv'):
        if x['kind'] in ('skin','target','cross'):seen.setdefault(x['pose'],{})[x['kind']]=x['surfaceGapMm']
    labels=['finger','angleDeg','strokeMm','holeMm','lengthErrorMm','residualDeg','converged']
    with (base/study/'links-with-gaps.csv').open('w',newline='') as fp:
        writer=csv.writer(fp)
        writer.writerow(['sequence']+labels+['minHardwareSkinMm','minBetweenRegionsMm','minReferenceMm','snapshot'])
        for side in ('LR' if study=='Release' else 'F'):
            for row in rows(base/study/(side+'-sweep.csv' if study=='Release' else 'chain.csv')):
                name=side+str(row['frame']).zfill(3)
                data=seen[name]
                keys=labels if study=='Stress' else ['finger','deg','strokeMm','holeError','lengthError','residualDeg','valid']
                if study=='Stress':keys=['digit']+labels[1:]
                writer.writerow([name]+[row[k] for k in keys]+[data.get(k,'NA') for k in ('skin','cross','target')]+[name+'.png'])
with (base/'JointReview.csv').open('w',newline='') as fp:
    writer=csv.writer(fp)
    writer.writerow(['a','b','link','pivot','samples','first','largestCountView','trianglePairs','maxFaceCentroidRadiusMm','verification'])
    for pair,seq in sorted(by_pair.items()):
        first=seq[0];worst=max(seq,key=lambda v:v[-1])
        blob=base/worst[0]/(worst[1]+'.geo')
        parts=dict(load(blob))
        finger,j=joints.get(pair,(-1,-1));radius='NA'
        if j>=0:
            name=f'D{finger} P{j}'
            center=parts[name][0].mean(0)
            axis=parts[name+'1'][0].mean(0)-parts[name+'-1'][0].mean(0)
            axis/=np.linalg.norm(axis)
            objs=[]
            for key in pair:
                v,f=parts[key];m=fcl.BVHModel();m.beginModel(len(f),len(v));m.addSubModel(v,f);m.endModel()
                objs.append(fcl.CollisionObject(m))
            r=fcl.CollisionResult()
            fcl.collide(*objs,fcl.CollisionRequest(num_max_contacts=1024,enable_contact=True),r)
            points=[]
            for contact in r.contacts:
                for key,k in zip(pair,(contact.b1,contact.b2)):
                    v,f=parts[key];points.append(v[f[k]].mean(0))
            dx=np.array(points)-center
            radius=round(float(np.linalg.norm(np.cross(dx,axis),axis=1).max()),4)
        writer.writerow([*pair,finger,'PQBCDEFGHI'[j] if j>=0 else 'unmapped',len(seq),first[0]+'/'+first[1]+'.png',worst[0]+'/'+worst[1]+'.png',worst[2],radius,'shared pivot, clearance unknown' if j>=0 else 'unexplained'])
        print(pair,finger,j,worst[-1],radius)
