"""H02S Cycles hair study. The appearance recipes and geometry are editable.
CharMorph-Vitruvian CC0 guides, Upliner/CharMorph-Vitruvian at
c252d1fc7f00ba59d87b66b3d32fa3471fc6ee44 / hair.blend; no hair cards.
"""
import bpy, numpy as np, os, hashlib
from pathlib import Path
from mathutils import kdtree, bvhtree
from math import pi
from time import perf_counter

ROOT = Path(__file__).resolve().parents[3]
STORE = Path(os.environ.get('H02_HAIR_DIR', ROOT/'LL01-Sculpt-Preview/work/hair'))
PIN = '2abf4b59006148420e0087a98e9e9a13e02e4b0e6cca6ee73c63efbe6e8da811'
# count, radius (microns), pigment, warmth, roughness, part X, lift, loose strands
STYLES = {
    'AF': dict(count=55000,radius=62,melanin=.907,red=.13,rough=.345,part=.015,lift=.0085,fly=.012),
    'AM': dict(count=53000,radius=67,melanin=.945,red=.14,rough=.33,part=.036,lift=.009,fly=.021),
    'BF': dict(count=41000,radius=54,melanin=.666,red=.32,rough=.34,part=-.021,lift=.011,fly=.020),
    'BM': dict(count=53000,radius=64,melanin=.68,red=.24,rough=.35,part=-.035,lift=.013,fly=.020),
    'CF': dict(count=30500,radius=57,melanin=.858,red=.23,rough=.355,part=.009,lift=.038,fly=.023),
    'CM': dict(count=35500,radius=61,melanin=.902,red=.15,rough=.365,part=-.008,lift=.026,fly=.021),
}

def norm(x): return np.linalg.norm(x,axis=-1,keepdims=True)
def unit(x): return x/np.maximum(norm(x),1e-9)
def clamp(x):return np.clip(x,0.,1.)
def smooth(x):
    a=clamp(x)
    return a*a*(3-2*a)
def blend(a,b,w):return a+(b-a)*w

def guides(style):
    p=STORE/(style+'.npy')
    if p.exists():return np.load(p,allow_pickle=False)
    lib=STORE/'hair.blend'
    if hashlib.sha256(lib.read_bytes()).hexdigest()!=PIN:raise ValueError('Wrong Vitruvian hair.blend')
    with bpy.data.libraries.load(str(lib)) as (_,links):links.objects=['hair-src']
    obj=links.objects[0]
    try:
        bpy.context.scene.collection.objects.link(obj)
        for k,s in enumerate(obj.particle_systems):
            s.settings.child_type='NONE'
            s.settings.display_percentage=100
            obj.modifiers[k].show_viewport=s.name==style
        bpy.context.view_layer.update()
        src=obj.evaluated_get(bpy.context.evaluated_depsgraph_get()).particle_systems[style]
        g=[]
        for h in src.particles:
            if len(h.hair_keys)<3:continue
            pts=np.array([k.co[:] for k in h.hair_keys])
            a=np.linspace(0,1,len(pts));b=np.linspace(0,1,25)
            g.append(np.column_stack([np.interp(b,a,v) for v in pts.T]))
        result=np.asarray(g,'f')
        np.save(p,result)
        return result
    finally:
        bpy.data.objects.remove(obj,do_unlink=True)

def shaft(code,d):
    mat=bpy.data.materials.new('H02S '+code+' | fibre')
    mat.use_nodes=True
    nodes=mat.node_tree.nodes
    nodes.clear()
    sh=nodes.new('ShaderNodeBsdfHairPrincipled')
    sh.model='CHIANG'
    sh.parametrization='MELANIN'
    for k,val in [('Melanin',d['melanin']),('Melanin Redness',d['red']),('Roughness',d['rough']),
                  ('Radial Roughness',.435),('Coat',.0),('Random Color',.068 if code[0]=='A' else .13),('Random Roughness',.13)]:
        sh.inputs[k].default_value=val
    out=nodes.new('ShaderNodeOutputMaterial');out.location=(380,0)
    mat.node_tree.links.new(sh.outputs[0],out.inputs['Surface'])
    return mat

def curves(body,name,P,radius,mat):
    N,L=P.shape[:2]
    if not np.isfinite(P).all():raise ValueError('Invalid fibre')
    hair=bpy.data.hair_curves.new(name)
    hair.add_curves([L]*N)
    hair.attributes['position'].data.foreach_set('vector',np.ascontiguousarray(P,dtype='f').ravel())
    attr=hair.attributes.new('radius','FLOAT','POINT')
    attr.data.foreach_set('value',np.ascontiguousarray(radius,dtype='f').ravel())
    hair.materials.append(mat)
    obj=bpy.data.objects.new(name,hair)
    bpy.context.scene.collection.objects.link(obj)
    obj.parent=body
    obj['strand_count']=N
    return obj

def roots(F,V,B,n,rng,code):
    # Anatomical hairline envelope with recessions, small temple points, ear openings and tapered nape.
    faces=F[B[F,2].mean(axis=1)>1.534]
    tri=np.concatenate([faces[:,:3],faces[:,[0,2,3]]])
    a,b,c=B[tri].transpose(1,0,2)
    areas=np.linalg.norm(np.cross(b-a,c-a),axis=1)
    out=[]
    for _ in range(8):
        idx=tri[rng.choice(len(tri),size=2*n,p=areas/areas.sum())]
        w=rng.exponential(size=idx.shape);w/=w.sum(axis=1,keepdims=True)
        p=np.sum(B[idx]*w[:,:,None],axis=1)
        x,y,z=p.T
        angle=np.degrees(np.arctan2(np.abs(x)/.079,(.028-y)/.100))
        line=np.interp(angle,[0,10,23,34,42,49,53,58,63,68,72,77,82,90,100,106,112,119,131,145,161,180],
                      [1.687,1.690,1.687,1.685,1.682,1.675,1.658,1.651,1.647,1.626,1.615,1.621,1.643,1.647,1.644,1.627,1.600,1.577,1.560,1.550,1.547,1.548])
        if code[1]=='M':
            line+=.006*np.exp(-((angle-34)/13)**2)+.005*(angle<43)
        line+=.0012*np.sin(x*394+y*101)+.0006*np.cos(y*700-z*311)
        margin=z-line
        good=(margin>rng.normal(.000,.0017,len(z))) & ~((np.abs(x)>.076)&(y>.008)&(y<.054)&(z<1.646))
        out.append((idx[good],w[good],margin[good]))
        if sum(len(a[0]) for a in out)>=n:break
    idx,w,m=[np.concatenate(items)[:n] for items in zip(*out)]
    if len(idx)!=n:raise ValueError('Insufficient Vitruvian scalp')
    rest,actual=(B[idx]*w[:,:,None]).sum(1),(V[idx]*w[:,:,None]).sum(1)
    # Resolve the diagonal choice of slightly non-planar quads against the real scalp.
    mesh=bvhtree.BVHTree.FromPolygons(V,faces,all_triangles=False)
    actual=np.array([mesh.find_nearest(v)[0][:] for v in actual],dtype='f')
    return rest,actual,m

def nearest(R,G):
    tree=kdtree.KDTree(len(G))
    for i,q in enumerate(G):tree.insert(q[0],i)
    tree.balance()
    I=np.array([[v[1] for v in tree.find_n(q,3)] for q in R])
    a=G[I]
    dist=norm(R[:,None]-a[:,:,0])
    weights=(dist+.0018)**-1.65
    weights[:,0]*=1.5
    return (a*(weights/weights.sum(axis=1,keepdims=True))[:,:,None]).sum(1)

def scalp_atlas(F,V,center):
    tree=bvhtree.BVHTree.FromPolygons(V,F,all_triangles=False)
    phi=np.arange(-180,181)*np.pi/180
    lat=np.arange(-50,91)*np.pi/180
    A,H=np.meshgrid(phi,lat)
    D=np.stack((np.sin(A)*np.cos(H),np.cos(A)*np.cos(H),np.sin(H)),axis=-1).reshape(-1,3)
    dist=np.array([tree.ray_cast(center,d,.170)[3] or .087 for d in D],dtype='f').reshape(A.shape)
    # A second cylindrical atlas keeps long waves clear of ears and neck.
    heights=np.linspace(center[2]-.189,center[2]+.018,208)
    A,H=np.meshgrid(phi,heights)
    direction=np.stack((np.sin(A),np.cos(A),np.zeros_like(A)),axis=-1)
    origin=direction*.24+np.array([center[0],center[1],0.])
    origin[:,:,2]=H
    side=np.array([.24-(tree.ray_cast(p,-d,.24)[3] or .20) for p,d in zip(origin.reshape(-1,3),direction.reshape(-1,3))],dtype='f').reshape(A.shape)
    for _ in range(7):
        side=np.maximum(side,np.maximum(np.roll(side,1,1),np.roll(side,-1,1))-.0012)
        side[1:-1]=np.maximum(side[1:-1],np.maximum(side[2:],side[:-2])-.0015)
    return dist,side

def outside(P,center,atlas,gap):
    atlas,side=atlas
    D=P-center
    r=norm(D)
    az=np.clip(180+np.degrees(np.arctan2(D[:,:,0],D[:,:,1])),0.,359.999)
    el=np.clip(50+np.degrees(np.arcsin(np.clip(D[:,:,2]/np.maximum(1e-8,r[:,:,0]),-1,1))),0.,139.999)
    i=az.astype('i');j=el.astype('i')
    H=blend(blend(atlas[j,i],atlas[j,i+1],az-i),blend(atlas[j+1,i],atlas[j+1,i+1],az-i),el-j)
    need=(H[:,:,None]+gap-r)*smooth((el[:,:,None]-1)/18)
    P=P+unit(D)*np.maximum(0,need)*smooth((D[:,:,2:3]+.065)/.045)
    h=np.clip(189+1000*D[:,:,2],0.,206.999)
    k=h.astype('i')
    shell=blend(blend(side[k,i],side[k,i+1],az-i),blend(side[k+1,i],side[k+1,i+1],az-i),h-k)
    radial=P[:,:,:2]-center[:2]
    amount=np.maximum(0,shell[:,:,None]+gap+.00048-norm(radial))
    P[:,:,:2]+=unit(radial)*amount*smooth((.015-D[:,:,2:3])/.028)
    return P

def gathered(R,d,t,rng):
    C=np.array([0,.029,1.647]);rad=np.array([.079,.100,.102])
    x,y,z=R.T;L=len(R)
    u=unit((R-C)/rad)
    part=d['part']-y*.09
    side=np.tanh((x-part)*104+rng.normal(0,.31,L))
    # Sweep from a broken near-central part, tuck behind each ear and wrap the nape.
    crown=clamp((z-1.602)/.085)*clamp((.124-y)/.12)
    splay=side*(.28+.60*crown)*(.92+.12*np.cos(170*x-103*y))
    knot=np.column_stack((.19*side+rng.normal(0,.06,L),np.ones(L),-.61+rng.normal(0,.07,L)))
    D=np.stack((splay,.03+0*x,.14+.57*crown-.17*clamp((y-.014)/.087)),axis=-1)
    perp=unit(u[:,None]*(1-t)+knot[:,None]*t+D[:,None]*np.sin(t*np.pi))
    lift=d['lift']*(1+.13*np.sin(203*x+97*y)+.23*rng.random(L))
    Q=C+perp*rad+perp*(lift[:,None,None]*np.sin(np.pi*t)+.002)
    Q[:,:,2]+=d['lift']*smooth(t[:,:,0]*5)*smooth((Q[:,:,2]-1.685)/.062)*(.52+.15*np.sin(x*172+y*77))[:,None]
    Q+=((R-Q[:,0])[:,None])*(1-t)**5
    end=np.array([0,.132,1.581])+np.column_stack((side*.009,rng.normal(0,.004,L),rng.normal(0,.008,L)))
    return blend(Q,end[:,None],smooth((t-.83)/.17))

def through(P,steps):
    # A cubic B-spline with repeated ends keeps a smooth tangent through the part.
    Q=np.concatenate((P[:,:1],P,P[:,-1:]),axis=1)
    u=np.linspace(0,P.shape[1]-1,steps)
    i=np.minimum(u.astype(int),P.shape[1]-2);w=(u-i)[None,:,None]
    a,b,c,d=[Q[:,i+j] for j in range(4)]
    path=((1-w)**3*a+(3*w**3-6*w*w+4)*b+(-3*w**3+3*w*w+3*w+1)*c+w**3*d)/6.
    return path+(P[:,:1]-path[:,:1])*np.exp(-u*1.15)[None,:,None]

def undergrowth(code,R,S,d,rng,center,atlas):
    # A bed of short, close tangential fibres breaks up the part and allows
    # longer locks above to move independently without exposing broad skin.
    cut=R[:,1]<.077
    q=R[cut];s=S[cut]
    n=len(q);x,y,z=q.T
    axis=unit(s-center)
    forward=clamp((z-1.621)/.069)
    part=np.tanh((x-d['part'])*78)
    a=np.stack((.24*part+.15*np.cos(240*y+31*z),.4+.51*forward,-.91+1.24*forward),axis=-1)
    a=unit(a-axis*(axis*a).sum(-1,keepdims=True))
    t=np.linspace(0.,1.,11)[None,:,None]
    angle=t*rng.uniform(.23,.61,(n,1,1))
    vec=unit(axis[:,None]*np.cos(angle)+a[:,None]*np.sin(angle))
    raw=center+vec*(norm(s-center)[:,None]+rng.uniform(.0012,.005,(n,1,1))*np.sin(t*2.6))
    raw+=rng.normal(0,.00060,(n,1,3))*np.sin(3*t)
    out=outside(raw,center,atlas,.00042+.0017*np.sin(2.4*t))
    out[:,0]=s-.00019*axis
    return out

def veil(R,S,d,rng,center,ratio,atlas):
    # Alternating temple rolls, inset part and loose, independent cheek pieces.
    x,y,z=R.T;part=d['part']
    idx=np.where((z>1.693)&(y<.027)&(np.abs(x-part)<.044))[0]
    sampled=rng.choice(idx,int(len(R)*.228))
    parts=R[sampled];s=S[sampled];n=len(s)
    x,y,z=parts.T
    side=np.where(x+rng.normal(0,.002,n)<part,-1,1)
    lock=np.floor((x*1.5+y)*104)+side
    swell=.5+.5*np.sin(lock*8.52+side)
    twist=.5+.5*np.cos(lock*11.13+side)
    fringe=(rng.random(n)<.044)&(y<-.009)
    w=clamp((y+.054)/.083)
    def point(dx,dy,dz):
        return np.column_stack((side*dx+rng.normal(0,.001,n),
                                np.broadcast_to(dy,n)+rng.normal(0,.0015,n),
                                np.broadcast_to(dz,n)+rng.normal(0,.0016,n)))
    r1=parts+np.column_stack((side*(.015+.004*swell),-.009+.006*w,.005+.006*twist+.006*(1-w)))
    r2=point(.038+.010*swell,-.063+.059*w-.006*twist,1.719+.009*twist+.023*w)
    r3=point(.069+.009*swell,-.045+.041*w-.008*twist,1.683+.016*swell+.029*w)
    r4=point(.079+.007*twist,-.006+.023*w,1.658+.011*twist+.017*w)
    r5=point(.084+.005*swell,.034+.019*w,1.647+.009*twist+.011*w)
    r6=point(.068+.011*twist,.077+.009*w,1.630+.017*swell)
    r7=point(.044+.006*swell,.113,1.598+.014*swell)
    r8=point(.008,.132,1.582)
    r3[fringe]+=np.column_stack((side[fringe]*-.003,np.full(fringe.sum(),-.009),np.full(fringe.sum(),-.016)))
    for point_set,pos in [(r4,(.077,-.044,1.64)),(r5,(.074,-.036,1.618)),(r6,(.073,-.031,1.59)),(r7,(.077,-.04,1.57)),(r8,(.077,-.046,1.55))]:
        point_set[fringe]=point(pos[0]-.006*swell,pos[1]+.012*twist,pos[2]+.043*twist)[fringe]
    P=through(np.stack([parts,r1,r2,r3,r4,r5,r6,r7,r8],axis=1),41)
    t=np.linspace(0,1,41)[None,:,None]
    Q=center+(P-[0,.029,1.647])*ratio
    Q+=(s-Q[:,0])[:,None]*(1-t)**5
    Q+=rng.normal(0,.0012,(n,1,3))*np.sin(t*8)+np.sin(rng.random((n,1,3))*pi+t*16)*.00052*t
    normal=unit(Q-center)
    scatter=rng.uniform(.0005,.003,(n,1,1))+.006*(rng.random((n,1,1))<.037)
    Q+=normal*(.0021+scatter)*np.sin(t*pi*1.12)
    Q=outside(Q,center,atlas,(.0027+scatter)*smooth(t*12))
    Q[:,0]=s-.0002*unit(s-center)
    return Q

def down(R,S,margin,d,rng,center,atlas):
    sel=np.where((margin<.009)&(R[:,1]<.008))[0]
    idx=rng.choice(sel,max(48,int(.052*len(R))))
    r=R[idx];s=S[idx];n=len(s)
    x,y,z=r.T
    t=np.linspace(0,1,14)[None,:,None]
    axis=unit(s-center)
    side=np.sign(x-d['part'])
    low=smooth((1.675-z)/.042)
    direction=np.stack((side*rng.uniform(.4,1.0,n),.7-.54*low,.42-1.29*low),axis=-1)
    along=unit(direction-axis*(direction*axis).sum(-1,keepdims=True))
    h=unit(np.cross(axis,along))
    f=rng.uniform(.010,.038,(n,1,1))
    q=s[:,None]+along[:,None]*(f*t)
    q+=axis[:,None]*rng.uniform(.001,.006,(n,1,1))*np.sin(3*t)
    q+=h[:,None]*rng.uniform(-.009,.009,(n,1,1))*np.sin(t*4.6)
    out=outside(q,center,atlas,.00078)
    out[:,0]=s-.0002*axis
    return out


def ringlets(R,d,t,rng):
    # Natural coils share phase and direction inside each small root patch;
    # the wider sweep from the forehead curls out over the ears and nape.
    C=np.array([0,.029,1.648])
    tile=.013
    grid=np.floor((R-C+rng.normal(0,.00055,R.shape))/tile)
    source=C+(grid+.5)*tile
    x,y,z=source.T
    seed=grid@np.array([11.372,8.154,23.764])
    a=np.sin(seed);b=np.sin(13.952*seed);c=np.sin(6.126*seed)
    front=smooth((.062-y)/.114)
    crown=smooth((z-1.616)/.100)
    sign=np.where(x>d['part']-.06*y,1.,-1.)
    theta=np.arctan2(abs(x)/.079,(.029-y)/.101)
    ring=np.maximum(.07,np.hypot(x/.079,(y-.029)/.101))
    target=theta+(.49+.25*b+.105*a)*smooth((pi-theta)/1.2)
    target=np.maximum(target,1.51+.21*a+.14*b)
    target=np.minimum(pi+.034,target)
    f=t[:,:,0]
    turn=theta[:,None]+(target-theta)[:,None]*np.sin(1.53*f)
    height=d['lift']*(.55+.42*crown)*(.95+.24*a+.20*b)
    reach=ring[:,None]+(1.078-ring[:,None])*np.sin(f*1.74)
    radial=height[:,None]*(.72+.13*np.sin(f*5))*np.sin(f*1.95)
    outward=sign[:,None]*np.sin(turn)
    depth=-np.cos(turn)
    drop=(.032+.054*crown-.022*front+.014*b+.010*c)
    sweep=np.stack((outward*(reach*.079+radial),.029+depth*(reach*.101+radial),
                    z[:,None]+height[:,None]*np.sin(f*3.34)-drop[:,None]*f**1.68),axis=-1)
    sweep+=(R-source)[:,None]*(.10+.90*np.exp(-f*8.3))[:,:,None]
    phase=seed[:,None]*.71+2*pi*f*(3.35+.48*a[:,None]+.41*b[:,None])
    phase+=rng.normal(0,.115,(len(R),1))+rng.normal(0,.30,(len(R),1))*f
    amount=(.0076+.0018*c[:,None]+rng.normal(0,.0006,(len(R),1)))*smooth(f*10.)
    side=amount*np.cos(phase)
    along=amount*np.sin(phase)
    sweep[:,:,0]+=side*outward+along*np.cos(turn)*np.sin(1.32*f)
    sweep[:,:,1]+=side*depth+along*np.sin(turn)*np.sin(1.32*f)
    sweep[:,:,2]+=along*np.cos(1.32*f)
    return sweep

def short(R,d,t,rng,code):
    mirror=np.array([-1.,1.,1.]) if code=='BM' else np.ones(3)
    guide=guides('Combover_zoro_d')
    G=nearest((R-[d['part']-.036*mirror[0],0,0])*mirror,guide)*mirror
    delta=(G-G[:,:1])
    C=np.array([.0,.028,1.646])
    n=unit(R-C)
    length=rng.uniform(.87,1.04,(len(R),1,1))
    volume=clamp((R[:,2]-1.644)/.083)[:,None,None]
    q=R[:,None]+delta*length
    # Layered front and tapered sideburns.
    q+=n[:,None]*d['lift']*(.14+.86*volume)*np.sin(t*2.08)
    q[:,:,2]-=smooth((t[:,:,0]-.42)/.58)**1.5*(.007 if code=='BM' else .010)
    if code=='AM':
        front=clamp((-.014-R[:,1])/.056)[:,None]
        q[:,:,2]-=front*(.009+.008*np.cos(R[:,0:1]*159))*t[:,:,0]**1.4
        q[:,:,1]-=front*.005*t[:,:,0]
    return q

def bob(R,d,t,rng):
    off=np.array([d['part'],0,0])
    G=nearest(R-off,guides('Bob'))
    idx=np.arange(t.shape[1])*(G.shape[1]-1)/(t.shape[1]-1)
    lo=idx.astype(int)
    G=blend(G[:,lo],G[:,np.minimum(lo+1,G.shape[1]-1)],(idx-lo)[None,:,None])
    q=G+off+(R-off-G[:,0])[:,None]*(1-.35*t)
    x,y,z=R.T
    side=np.sign(x-d['part'])
    q[:,:,0]-=d['part']*smooth(t[:,:,0]*2)
    q+=unit(q-[0,.027,1.646])*d['lift']*np.sin(t*2.7)
    wave=2*np.pi*(t[:,:,0]*1.47+.25)+np.sin(y[:,None]*116)+x[:,None]*28
    q[:,:,0]+=side[:,None]*.010*np.sin(wave)*smooth(t[:,:,0]*1.5)
    q[:,:,1]+=.009*np.cos(wave+.54)*smooth(t[:,:,0]*1.7)
    q[:,:,2]+=d['lift']*smooth(t[:,:,0]*4)*smooth((q[:,:,2]-1.681)/.064)
    # Graduate from shorter face-framing curls to longer nape strands.
    layer=smooth((.076-y)/.121)
    clump=.5+.5*np.cos(y*172+x*82)
    ztip=1.494+.014*clump+.030*layer**2+rng.normal(0,.005,len(R))
    ztip=np.maximum(ztip,1.489)
    q[:,:,2]+=(ztip-q[:,-1,2])[:,None]*t[:,:,0]**1.8
    front=smooth((1.712-q[:,:,2])/.052)*smooth((.030-q[:,:,1])/.063)
    bound=.070+.005*np.sin(wave)+.004*clump[:,None]
    u=np.abs(q[:,:,0])
    sweep=.5*(u+bound+np.sqrt((u-bound)**2+.00012))
    q[:,:,0]=blend(q[:,:,0],side[:,None]*sweep,front)
    q[:,:,0]*=1-.135*smooth((u-.071)/.049)*smooth(t[:,:,0]*3)
    q[:,:,1]+=front*clamp((-.031-q[:,:,1])/.044)*.020
    q[:,:,0]+=side[:,None]*.005*np.cos(wave+.4)*smooth(t[:,:,0]*1.3)
    return q

def coiled(R,d,t,rng,code):
    long=code=='CF'
    x,y,z=R.T
    C=np.array([0,.026,1.641])
    n=unit(R-C)
    a=unit(np.cross(n,[.22,.86,.09]))
    b=unit(np.cross(n,a))
    crown=clamp((z-1.607)/.093)
    v=d['lift']*(.18+.82*crown)*(.98+.17*np.cos(x*163+z*150)+.19*rng.random(len(R)))
    length=.080 if long else .028
    q=R[:,None]+n[:,None]*v[:,None,None]*np.sin(1.9*t)
    q[:,:,2]-=length*t[:,:,0]**2*(.44+.56*crown[:,None])
    phase=(x*138+y*188+z*87+(rng.normal(0,.65,len(R))))[:,None,None]
    tw=phase+2*np.pi*t*((4.8 if long else 2.6)+.65*np.sin(z*129+x*121)+rng.normal(0,.17,len(R)))[:,None,None]
    q+=(a[:,None]*np.cos(tw)+b[:,None]*np.sin(tw))*(.010 if long else .0049)*smooth(t*7)
    return q

def emit(body,name,P,mat,d,rng,scale=1.):
    N,L=P.shape[:2]
    t=np.linspace(0,1,L)[None]
    width=d['radius']*scale*1e-6*rng.uniform(.72,1.22,(N,1))*(1-.24*t-.70*t**6)
    return curves(body,name,P,width,mat)

def bun(body,mat,d,rng,center,ratio):
    N=9500
    t=np.linspace(0.,1.,38)[None,:]
    a=rng.uniform(0,2*pi,(N,1))
    knot=np.array([.0,.139,1.574])
    theta=a+(1.85*pi+rng.normal(.0,.5,(N,1)))*t
    phase=2*pi*t+a*.5
    r=(.025+rng.normal(0,.004,(N,1))+.012*np.cos(phase))*np.sin(.32+2.46*t)
    P=knot+np.stack((r*np.cos(theta),.020*np.sin(phase)+.006*np.sin(theta*2),r*.88*np.sin(theta)),axis=-1)
    P=blend(knot-[0,.030,0],P,smooth(t[:,:,None]*6))
    P=center+(P-[0,.029,1.647])*ratio
    return emit(body,'AF | low twist',P,mat,d,rng)

def make(body, base, verts, mats, code):
    start=perf_counter();d=STYLES[code];rng=np.random.default_rng(12988+ord(code[0])*141+ord(code[1]))
    B=np.asarray(base,dtype='f');V=np.asarray(verts,dtype='f')
    faces=np.empty((len(mats),4),'i')
    body.data.polygons.foreach_get('vertices',faces.ravel())
    F=faces[np.asarray(mats).reshape(-1)==4]
    F=F[B[F,2].max(axis=1)>1.440]
    scalp=(B[:,2]>1.658)&(abs(B[:,0])<.081)
    transform=np.linalg.lstsq(np.column_stack((B[scalp],np.ones(np.count_nonzero(scalp)))),V[scalp],rcond=None)[0]
    center=np.array([0,.029,1.647,1])@transform
    ratio=np.diag(transform[:3]).copy()
    atlas=scalp_atlas(F,V,center)
    N=int(d['count']*float(os.environ.get('H02_HAIR_DENSITY','1')))
    R,S,margin=roots(F,V,B,N,rng,code)
    L=44 if code[0]=='C' else (43 if code in ('AF','BF') else 25)
    t=np.linspace(0,1,L,dtype='f')[None,:,None]
    mat=shaft(code,d)
    layers=[]
    for start_idx in range(0,N,9000):
        sl=slice(start_idx,start_idx+9000);r=R[sl];s=S[sl];n=len(r)
        if code=='AF':P=gathered(r,d,t,rng)
        elif code=='BF':P=bob(r,d,t,rng)
        elif code=='CF':P=ringlets(r,d,t,rng)
        elif code=='CM':P=coiled(r,d,t,rng,code)
        else:P=short(r,d,t,rng,code)
        # Preserve true triangle contact; blend into a regional head morph away from the root.
        Q=P*ratio+center-np.array([0,.029,1.647])*ratio
        Q+=(s-Q[:,0])[:,None]*(1-t)**2
        free=(rng.random((n,1,1))<d['fly'])
        phase=rng.uniform(-pi,pi,(n,1,3))
        ripple=np.sin(phase+t*rng.uniform(5.,11.,(n,1,1)))-np.sin(phase)
        Q+=ripple*(.00075+.005*free)*t+np.sin(phase*3+t*22)*t*.00023
        gap=(rng.uniform(.00028,.0025,(n,1,1))+free*.003)*smooth(t*6)
        Q=outside(Q,center,atlas,gap)
        Q[:,0]=s-.00019*unit(s-center)
        layers.append(Q.astype('f'))
    shafts=np.concatenate(layers)
    width_mod=(.42+.58*smooth((margin+.002)/.008))[:,None]
    if code=='BF':
        front=(np.abs(shafts[:,:,0]-center[0])<.055)&(shafts[:,:,1]<center[1]-.054)
        crossing=(front&(shafts[:,:,2]<center[2]+.025)).any(axis=1)
        abrupt=(np.sum(np.diff(shafts,axis=1)**2,axis=2)>.019**2).any(axis=1)
        keep=~(crossing|abrupt)
        shafts,width_mod=shafts[keep],width_mod[keep]
    if code=='CF':
        screen=(np.abs(shafts[:,:,0]-center[0])<.055)&(shafts[:,:,1]<center[1]-.056)
        keep=~(screen&(shafts[:,:,2]<center[2]+.025)).any(axis=1)
        shafts,width_mod=shafts[keep],width_mod[keep]
    objects=[emit(body,code+' | scalp',shafts,mat,d,rng,width_mod)]
    if code in ('AF','BF','CF'):
        objects.append(emit(body,code+' | short undergrowth',undergrowth(code,R,S,d,rng,center,atlas),mat,d,rng,.9))
    if code=='AF':
        objects.append(emit(body,code+' | face frame',veil(R,S,d,rng,center,ratio,atlas),mat,d,rng,.91))
        objects.append(bun(body,mat,d,rng,center,ratio))
    objects.append(emit(body,code+' | temple down',down(R,S,margin,d,rng,center,atlas),mat,d,rng,.50))
    print('GROOM',code,N,'shafts',round(perf_counter()-start,2),'s',flush=True)
    return objects
