"""Jade A, high ponytail fall and wrapped elastic. Blender 5.2.3.
Designed from the approved A side elevation, then swept in 3D and fitted
against the AF sport jersey. All control stations in local millimetres.
"""
import bpy
import numpy as np

# left/right drift, ventral contour (y,z), dorsal contour (y,z), half-breadth.
# The compressed root shares an oblique cross section with the swept-back hair.
STATIONS=np.array([
 [ 0, 93.0,1717.4, 84.1,1745.0,14.6],
 [ 0,100.3,1717.9, 91.7,1748.2,15.8],
 [ 0,104.3,1720.4,100.8,1755.0,19.5],
 [-1,108.3,1721.8,113.6,1764.8,26.4],
 [-2,110.1,1718.2,130.8,1768.2,33.3],
 [-2,111.0,1706.2,149.2,1754.5,36.6],
 [-2,111.6,1688.1,161.6,1728.6,37.2],
 [-1,112.7,1668.7,167.8,1701.6,38.1],
 [-1,113.1,1646.4,170.3,1670.8,39.9],
 [-2,111.8,1625.1,170.3,1644.2,41.1],
 [-3,108.4,1603.7,170.6,1620.2,41.8],
 [-2,105.1,1583.6,171.8,1597.2,41.4],
 [-1,104.2,1565.2,172.8,1574.5,40.2],
 [ 0,107.8,1548.3,173.6,1551.8,40.2],
 [ 1,114.7,1531.4,174.9,1529.5,41.8],
 [ 4,123.6,1513.7,177.3,1508.3,41.4],
 [ 6,134.2,1495.4,180.3,1488.1,39.3],
 [ 7,145.0,1476.3,182.5,1468.2,36.3],
 [ 7,152.3,1456.7,182.9,1449.7,31.4],
 [ 5,156.4,1439.6,181.6,1433.3,24.5],
 [ 3,158.8,1424.0,178.2,1418.6,16.9],
 [ 0,159.2,1410.4,172.4,1405.0, 8.7],
 [-3,157.6,1400.7,165.5,1395.8, 3.7],
 [-6,156.0,1394.8,157.0,1391.7, 0.6],
],float)
DT=np.gradient(STATIONS,axis=0)
L=len(STATIONS)-1
TWOPI=2.*np.pi
def ease(t):
    t=np.clip(t,0.,1.)
    return t*t*(3.-2.*t)
def sample(t):
    k=np.clip(t.astype('i'),0,L-1)
    r=t-k
    return (STATIONS[k].T*((1-r)**2*(1+2*r))+STATIONS[k+1].T*(r*r*(3-2*r))
            +DT[k].T*(r*(1-r)**2)+DT[k+1].T*(r*r*(r-1.)))
def mount(c,h,name,m):
    o=bpy.data.objects.new(name,m)
    c.objects.link(o)
    o.parent=h
    return o
def colour(name,col,rough,spec):
    m=bpy.data.materials.new(name)
    m.diffuse_color=(*col,1.)
    m.use_nodes=True
    nt=m.node_tree
    bs=nt.nodes.get('Principled BSDF')
    bs.inputs['Base Color'].default_value=(*col,1.)
    bs.inputs['Roughness'].default_value=rough
    bs.inputs['Specular IOR Level'].default_value=spec
    return m,bs
def surf(c,h,name,v,mats):
    nr,nc=v.shape[:2]
    ix=np.arange(nr*nc).reshape(nr,nc)
    a=ix[:-1]
    b=np.roll(a,-1,1)
    f=np.stack([a,b,b+nc,a+nc],-1).reshape(-1,4)
    looped=name.startswith('A · Elastic')
    caps=[];cap_uv=np.zeros((0,2))
    if looped:
        v=v[:-1]
        f%=v.shape[0]*nc
    else:
        caps=[ix[0,::-1].tolist(),ix[-1].tolist()]
        cap_uv=np.vstack([.5+.45*np.column_stack([np.sin(ii*TWOPI/nc),np.cos(ii*TWOPI/nc)]) for ii in (ix[0,::-1],ix[-1])])
    me=bpy.data.meshes.new(name)
    me.from_pydata((v*.001).reshape(-1,3).tolist(),[],f.tolist()+caps)
    for mat in mats:me.materials.append(mat)
    me.polygons.foreach_set('use_smooth',np.ones(len(f)+len(caps),bool))
    uv=me.uv_layers.new(name='Wrap',do_init=False)
    U,V=np.meshgrid(np.arange(nc)/nc,np.arange(nr-1)/(nr-1))
    coords=np.stack([U,V],-1)[...,None,:]+np.array([[0,0],[1/nc,0],[1/nc,1/(nr-1)],[0,1/(nr-1)]])
    uv.data.foreach_set('uv',np.vstack((coords.reshape(-1,2),cap_uv)).astype('f').ravel())
    me.update()
    return mount(c,h,name,me)
def elastic(c,h):
    m,bs=colour('A · Double-wound charcoal knit',(.008,.0092,.0113),.75,.20)
    bs.inputs['Sheen Weight'].default_value=.039
    nt=m.node_tree
    def add(tag,x,y):
        n=nt.nodes.new('ShaderNode'+tag)
        n.location=(x,y)
        return n
    uv=add('TexCoord',-1010,-250)
    mul=add('VectorMath',-811,-230);mul.operation='MULTIPLY'
    mul.inputs[1].default_value=(418.,57.,1.)
    noise=add('TexNoise',-578,-191)
    noise.inputs['Scale'].default_value=1.
    noise.inputs['Detail'].default_value=1.8
    bump=add('Bump',-272,-148)
    bump.inputs['Strength'].default_value=.44
    bump.inputs['Distance'].default_value=.00014
    for f,t in [(uv.outputs['UV'],mul.inputs[0]),(mul.outputs[0],noise.inputs['Vector']),
                (noise.outputs['Fac'],bump.inputs['Height']),(bump.outputs['Normal'],bs.inputs['Normal'])]:
        nt.links.new(f,t)
    axial=np.array([0.,.95,.312]);axial/=np.linalg.norm(axial)
    center=np.array([0.,91.,1732.])
    A=np.arange(128)[None,:]*TWOPI/128
    circle=np.stack([np.cos(A),np.sin(A)*axial[2],-np.sin(A)*axial[1]],-1)
    rings=[]
    for i in [-1,1]:
        angle=np.arange(33)[:,None]*TWOPI/32
        r=15.7+.22*np.sin(3.*A+.27*i)+.15*np.cos(6*A)+2.63*np.cos(angle)
        d=i*2.98+.25*np.sin(A*2.)+2.949*np.sin(angle)
        v=center+circle*r[...,None]+d[...,None]*axial
        ob=surf(c,h,'A · Elastic '+('inner' if i<0 else 'outer'),v,[m])
        rings.append(ob)
    return rings
def basis(t):
    x,y0,z0,y1,z1,w=sample(t)
    return (np.column_stack((x,.5*(y0+y1),.5*(z0+z1))),
        np.column_stack((t*0.,.5*(y1-y0),.5*(z1-z0))),
        w)
def frame(t,theta,rho):
    # The bundle opens just beyond the elastic, then twists toward its free tip.
    mid,back,wide=basis(t)
    u=t/L
    s=ease((t-1.)/4.)
    spread=s*(.39+.61*ease((t-4.)/3.3))
    a=theta+s*(.22*np.sin(t*.35)-.38*u+.105*np.sin(3.0*theta+t*.25))
    r=rho*(1+spread*(.026*np.cos(a*9.+.1*t)+.018*np.sin(a*23.-.23*t)+.014*np.sin(a*42.+.24*t)))
    p=mid+r[...,None]*np.cos(a)[...,None]*back
    p[...,0]+=wide*r*np.sin(a)
    return p

def silk():
    mats=[]
    for i,(col,rough) in enumerate([
        ((.011,.0065,.0057),.48),
        ((.018,.010,.0079),.459),
        ((.022,.014,.011),.445),
        ((.032,.019,.014),.424),
        ((.042,.024,.015),.411),
        ((.061,.034,.021),.401)
    ]):
        m,bs=colour('A · Pooled chestnut %02d'%i,tuple(1.39*v for v in col),rough-.044,.254)
        bs.inputs['Anisotropic'].default_value=.45
        bs.inputs['Sheen Weight'].default_value=.023
        mats.append(m)
    return mats

def make(collection,holder):
    npgen=np.random.default_rng(61742)
    f=npgen.uniform
    obs=elastic(collection,holder)
    mats=silk()
    t=np.linspace(0.,L-2.3,102)
    # Deep core with fluted relief. Surface layers below occlude most of the core.
    a=np.arange(156)*TWOPI/156.
    core=np.stack([frame(t,x,(.74+.026*np.sin(18*x)+.017*np.cos(29*x))*(.013+.987*ease((L-2.29-t)/5.5))) for x in a],1)
    ob=surf(collection,holder,'A · Tail heart',core,mats)
    ob.data.polygons.foreach_set('material_index',np.r_[np.tile(npgen.choice([0,1,2],size=len(a),p=[.42,.49,.09]),len(t)-1),0,0].astype('i'))
    obs.append(ob)
    n=104
    clumps=[]
    for k in range(n):
        clumps.append((TWOPI*(k+f(-.32,.32))/n,f(.885,.994),f(0.,TWOPI),f(0.,TWOPI),
                       f(18.55,23.2),f(.54,1.54),npgen.choice([0,1,2,3,4],p=[.122,.37,.345,.147,.016])))
    for layer,(name,N,samples) in enumerate([('locks',3*n,82),('silks',13*n,75),('flyaways',154,75)]):
        cv=bpy.data.curves.new('A · Tail '+name,'CURVE')
        cv.dimensions='3D';cv.bevel_depth=.001;cv.resolution_u=1;cv.bevel_resolution=0;cv.use_fill_caps=True
        ob=mount(collection,holder,'A · Tail '+name,cv)
        obs.append(ob)
        for m in mats:cv.materials.append(m)
        u=np.linspace(0.,1.,samples)
        for i in range(N):
            theta,r,ph,ph1,tip,group,idx=clumps[i%n]
            k=i//n
            theta+=f(-.027,.027)
            scale=group
            if layer==0:
                width=f(.53,1.02)*group**.36
                if k==1:r-=.094
                if k==2:r-=.04
                d=f(.22,.69);separate=f(.16,.76)
            elif layer==1:
                width=f(.078,.232)*group**.37
                r+=f(.009,.053);d=f(.24,1.06);separate=f(.49,1.55)
            else:
                width=f(.062,.119);r=f(.943,1.075)
                d=f(1.43,6.6);separate=f(2.4,6.9)
                tip=f(9.,22.53) if i%4==0 else f(18.3,23.0)
            note1=f(0,TWOPI);note2=f(0,TWOPI)
            idx=int(np.clip(idx+npgen.choice([-1,0,1],p=[.195,.565,.24]),0,5))
            end=min(tip+f(-.76,.94),23.)
            t=u*end
            spread=ease((t-.88)/4.)
            a=theta+spread*(.127*np.sin(.35*t+ph)+.067*np.cos(.64*t+ph1)+.023*np.cos(.34*t+note1))
            radial=r+spread*(.044*np.cos(.61*t+ph)+.031*np.sin(.88*t+ph1))
            radial=(.932*r+.068*radial)*(.92+.08*spread)+spread*(radial-r)*.91
            if layer==2:radial-=.101*(1-spread)
            if layer==1 and k>=11:
                # Parted contours on the main locks can leave a conspicuous
                # valley at the crown. Sweep a lighter outer layer across it.
                b=(i%n+f(-.35,.35))/n
                a0=(2.*b-1.)*1.14+.064*np.cos(note1+t*.66)
                a=a0+.092*np.sin(.5*t+ph)
                radial=.89+spread*(.128+f(-.014,.021)+.028*np.cos(ph1+.58*t))
            p=frame(t,a,radial)
            drift=np.column_stack([np.cos(t*.55+note1)+.29*np.sin(1.4*t+note2),
                np.sin(t*.58+note2)+.28*np.sin(1.3*t+note1),.7*np.sin(.64*t+note1)])
            p+=drift*(d*spread[:,None]+separate*ease((t-19.)/4.)[:,None])
            p[:,0]+=ease((t-16.)/6.)*(np.sin(ph1)*8.+f(-3.,3.))
            p[:,1]+=ease((t-16.)/6.)*(np.cos(ph)*6.+f(-2.,3.))
            p[:,2]+=ease((t-17.)/5.)*f(-3.,9.)
            # Stabilise the inside edge at the shoulder. A soft lower bound
            # preserves directional flow and keeps the silhouette off the cloth.
            p[:,1]-=ease((t-20.)/3.)*1.8
            z=p[:,2]
            back=np.interp(z,[1360,1400,1420,1440,1460,1470,1480,1490,1500,1510,1525,1545,1590,1630,1665,1690,1710],
                [154.,153.6,152.2,150.,145.,141.,136.,128.,124.,120.,109.,92.,91.,96.,98.,100.,86.])
            dif=p[:,1]-back-width
            p[:,1]+=ease((1710.-z)/24.)*.5*(np.sqrt(dif*dif+4.4)-dif)
            radius=width*(.46+.54*spread)*(1.-.25*ease((t-13.)/7.))*ease((end-t)/f(1.6,6.4))
            radius=np.maximum(.003,radius)
            sp=cv.splines.new('POLY');sp.points.add(samples-1)
            sp.points.foreach_set('co',np.column_stack((p*.001,np.ones(samples))).astype('f').ravel())
            sp.points.foreach_set('radius',radius.astype('f'))
            sp.material_index=idx;sp.use_smooth=True
    for ob in obs:
        ob['Jade06']='A · Hair | local 3D groom, black double elastic, tied high at (0,91,1732) mm'
    return obs
