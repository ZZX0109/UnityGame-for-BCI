"""Micro-groom on the deformed sculpt. Eye margins are found on the actual skin/globe silhouette."""
import bpy,numpy as np
from mathutils.bvhtree import BVHTree
from mathutils import Vector
from groom_new import shaft,curves,STYLES
def apply(body,mat,loops,counts,final,rest,code):
    female=code.endswith('F');grp=code[0]
    rng=np.random.default_rng(151+sum(map(ord,code)))
    points=final*1000
    f=loops.reshape(-1,4)
    head=f[((mat==4)|(mat==5)) & (rest[f[:,0],2]>1.472) & (rest[f[:,0],1]<.041)]
    ball=f[mat==3]
    def tree(q):
        ix,t=np.unique(q.ravel(),return_inverse=True)
        return BVHTree.FromPolygons(points[ix].tolist(),t.reshape(-1,4).tolist())
    face=tree(head);sclera=tree(ball)
    def hit(tree,x,z):
        p=tree.ray_cast((x,-143,z),(0,1,0),151)[0]
        return p.y if p else 20
    cfg=STYLES[code].copy()
    cfg['melanin']=.78 if grp!='B' else .58
    cfg['rough']=.565
    brown=shaft(code+' brow',cfg)
    cfg['melanin']=.83
    lashmat=shaft(code+' lashes',cfg)
    def send(name,rows,ma,w,taper=.9):
        if not rows:return
        r=np.asarray(rows)
        t=np.linspace(0,1,r.shape[1])[None,:]
        radii=w*rng.uniform(.72,1.22,(len(rows),1))*(1.-t**1.53*taper)
        curves(body,name,r*.001,radii*1.e-6,ma)
    iris=points[np.unique(f[mat==0])]
    for s in (-1,1):
        eye=iris[iris[:,0]*s>0]
        cx,cy,cz=(eye.max(0)+eye.min(0))*.5
        # Two lengths of follicle, stacked roots, thinning tails. Each strand follows the brow ridge.
        rows=[]
        for j in range(585 if female else 826):
            u=rng.uniform(0,1)
            a=12.3+u*40.95+rng.normal(0,1.2)
            z=cz+(15.23 if female else 12.25)+s*.49+(.83 if grp=='B' else 0.)+2.68*np.sin(4.02*u-.54)-1.91*u**3
            spread=(2.92 if female else 3.61)*(1-.50*u**2)*min(1,.52+3.5*u)
            oz=np.clip(rng.normal(0,.5),-1.23,1.23)
            z+=spread*oz+rng.normal(0,.44)
            length=rng.uniform(2.8,6.2)*(1 if not female else .85)
            height=np.interp(u,[0,.12,.39,.68,1],[3.45,2.38,1.18,-.39,-2.26])-.91*oz+rng.normal(0,.61)
            bend=rng.uniform(.26,.82)
            line=[]
            for j,t in enumerate([0,.25,.50,.75,1.]):
                X=s*(a+length*t*(.43+.57*min(1,u*5)))
                Z=z+height*t+.36*np.sin(t*np.pi)
                Y=hit(face,X,Z)
                if Y>-8:break
                line.append([X,Y-.07-t*.24-bend*np.sin(np.pi*t),Z])
            if len(line)==5:rows.append(line)
        send('Sculpt | eyebrow '+str(s),rows,brown,34 if female else 39)
        # Upper and lower eyelid margin inferred as a function of x. Cast along the -Y camera axis.
        border=[]
        for dx in np.arange(-13.5,13.31,.22):
            x=cx+dx*s
            visible=[]
            for z in np.arange(cz-8.5,cz+9,.27):
                sphere=hit(sclera,x,z)
                if sphere<0 and hit(face,x,z)>sphere+.034:visible.append(z)
            if len(visible)>4:
                zs=[min(visible)-.32,max(visible)+.32]
                rootpoints=[]
                for k,z in enumerate(zs):
                    y=hit(face,x,z)
                    if y<-20:rootpoints.append([x,y,z])
                if len(rootpoints)==2:border.append(rootpoints)
        if len(border)<18:continue
        bd=np.asarray(border)
        for upper in (0,1):
            lines=[]
            margin=bd[:,upper,:]
            for j in range(193 if upper else 92):
                u=(j+rng.uniform(.03,.96))/(193 if upper else 92)
                k=.07+.917*u
                idx=k*(len(margin)-1)
                i=int(idx);pt=margin[i]*(1-idx+i)+margin[i+1]*(idx-i)
                x,y,z=pt
                z+=(.37+rng.uniform(-.11,.17))*(1 if upper else -1)
                y=min(hit(face,x,z),y-.34)-.11
                L=(8.32 if female else 6.75) if upper else 3.24
                L*=rng.uniform(.71,1.15)*(.35+.65*np.sin(np.pi*.8*u))
                ang=(u-.33)*1.05+rng.uniform(-.105,.105)
                line=[]
                for t in [0,.18,.42,.67,.86,1.]:
                    Z=z+(1 if upper else -1)*L*(t*t*.55-.06*t if upper else .48*t+.16*t*t)
                    X=x+s*L*t*ang
                    Y=min(y-L*(1.01*t-.22*t*t),hit(face,X,Z)-.12-t*.46)
                    line.append([X,Y,Z])
                lines.append(line)
            send('Sculpt | '+('upper' if upper else 'lower')+' lashes '+str(s),lines,lashmat,65 if upper else 42)
    if not female:
        # Short, individually oriented stubble with an irregular band on jaw, cheeks and upper lip.
        rows=[]
        for i in range(20200 if code=='BM' else 8100):
            x=rng.uniform(-64,64);a=abs(x);z=rng.uniform(cz-113,cz-35)
            under=z-cz
            if (a<24 and -81<under<-60) or (under>-54 and a<23):continue
            line=(min(-46,-79+(a-19)*.78)+rng.normal(0,2.4)) if a>23 else -51+rng.normal(0,.86)
            if under>line or under<-110+.0046*x*x:continue
            y=hit(face,x,z)
            if y>-9 or y<-84:continue
            length=rng.uniform(.28,1.58) if code=='BM' else rng.uniform(.21,.74)
            rows.append([(x,y+.028,z),(x+.045,y-.23*length,z-.54*length),(x+.125,y-.33*length,z-length)])
        send('Sculpt | stubble',rows,brown,43,.58)
