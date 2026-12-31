"""Independent paired auricles for Jade A. Design space in local millimetres.

Source: Sean Buckley & Olaf Delgado-Friedrichs et al., CharMorph Vitruvian
c252d1fc7f00ba59d87b66b3d32fa3471fc6ee44 (CC0). AF rest sculpt.
The preauricular strip is feathered medially and tucks underneath the head.
The A design is used as a proportion reference, no artwork embedded.
"""
from pathlib import Path
import numpy as np
ROOT=Path(__file__).resolve().parents[3]/'LL01-Sculpt-Preview'
SOURCE=ROOT/'work/sculpt/AF.npz'
def s(t):
    a=np.clip(t,0.,1.);return a*a*(3.-2.*a)
def skin_width(y,z,tone=False):
    # Reproject the local scalp below the ear, locating each sample in an
    # adjacent pair of head-mesh rows. No dependency on SciPy inside Blender.
    head=np.load(ROOT/'work/jade/pony06/surface.npy')[:,:561,:]
    ix=np.searchsorted(head[250:,400,2],z)+250
    iy=np.zeros_like(ix)
    for _ in range(2):
        for j in np.unique(ix):
            ids=ix==j
            iy[ids]=np.searchsorted(head[j,:,1],y[ids])
        for j in np.unique(iy):
            ids=iy==j
            ix[ids]=np.searchsorted(head[210:,j,2],z[ids])+210
    if tone:
        with np.load(ROOT/'work/jade/pony06/skin.npz') as data:
            head=np.concatenate([head,data['tone'][:,:561,:]],axis=2)
    def row(k):
        left,right=head[k,iy-1],head[k,iy]
        t=(y-left[:,1])/(right[:,1]-left[:,1])
        return left+(right-left)*t[:,None]
    lo,hi=row(ix-1),row(ix)
    t=(z-lo[:,2])/(hi[:,2]-lo[:,2])
    h=lo+t[:,None]*(hi-lo)
    return (h[:,0],h[:,3:6]) if tone else h[:,0]
def build():
    with np.load(SOURCE) as src:
        mesh=src['v'].astype('d')*1000
        allfaces=src['loops'].reshape(-1,4)
    x,y,z=mesh.T
    r=np.hypot((y-29.)/32.,(z-1610.)/39.)
    mask=(r<1)&(x>44)
    q,indices=np.unique(allfaces[mask[allfaces].all(1)].ravel(),return_inverse=True)
    f=indices.reshape(-1,4).astype('i')
    r=r[q]
    x,y,z=mesh[q].T
    def g(t,w):return np.exp(-(t/w)**2)
    # Supplied AF helix and antihelix are retained; fit the tragus, scapha and lobe.
    concha=g(y-27.,8.5)*g(z-1608.,10.1)
    canal=g(y-24.6,4.5)*g(z-1605.,6.1)
    lobe=g(y-24.,12)*g(z-1586,10.)
    x1=70.5+(x-74.)*.766-1.71*lobe-.7*concha
    y1=-.26+1.04*y-.53*g(y-43,9)*g(z-1607,26.)
    z1=1624.58+.986*(z-1610.)
    # Estimate the underlying AF temple, transfer residual relief to the Jade scalp.
    tags=[1571,1580,1590,1600,1610,1620,1630,1640,1650]
    grid=np.array([[59.8,59.7,58.,56.,54.,51.,47.],
                   [63.6,63.6,62.,59.2,57.8,55.6,52.],
                   [67.,67.,65.,62.,60.8,59.,56.],
                   [69.5,69.8,67.,65.,64.,62.7,60.],
                   [71.,71.9,70.1,68.5,68.,67.,64.],
                   [72.1,72.8,72.9,72.,71.5,70.6,68.4],
                   [72.9,73.7,74.4,74.7,74.4,73.6,71.4],
                   [73.5,74.6,75.55,76.3,76.,75.6,73.9],
                   [74.,75.1,76.,76.9,77.2,76.9,75.9]])
    left=np.clip(np.floor(y/10).astype('i'),0,5)
    zz=np.stack([np.interp(z,tags,row) for row in grid.T])
    j=np.arange(len(x))
    basal=zz[left,j]+(zz[left+1,j]-zz[left,j])*np.clip(y/10-left,0.,1.)
    depth=x-basal
    H,tone=skin_width(y1,z1,True)
    surface=H-1.15+.93*depth
    lift=5.23*g(y-25.,8.8)*g(z-1608.,12.4)+3.25*g(y-28.,11.)*g(z-1622.,16.)
    surface+=lift
    x1=surface+(x1-surface)*s((depth-.9)/8.)
    # Recess the full raw cut border and smooth into the temple.
    x1-=2.75*s((r-.735)/.159)
    x1-=1.9*g(y-14.,6.5)*g(z-1585,9.)
    # Fold of the antihelix and gently cupped concha.
    x1+=2.95*g(y-31.5,5.)*g(z-1608.,9.)
    x1+=1.75*g(y-34.5,5.)*g(z-1623.,7.)
    x1+=1.38*g(y-39.,3.0)*g(z-1618.,11.)
    x1+=1.32*g(y-(32.+.43*(z-1620)),3.2)*g(z-1621.,8.)
    x1+=1.15*g(y-30.,3.25)*g(z-1599.,3.8)
    x1-=1.34*g(y-15.,3.6)*g(z-1600.,3.9)
    x1+=1.62*g(y-20.,4.2)*g(z-1607.,3.5)
    x1-=1.46*g(y-21.,6.)*g(z-1612.,2.1)
    v=np.stack([x1,y1,z1],1)
    # Subtle perfusion, darker cartilaginous recesses, mild reflected warmth.
    recess=s((75.-x)/7.)*concha
    pink=g(x-82.,8.)*g(y-39.,23.)*.79+concha*.61+lobe*.71
    rgb=tone+np.outer(pink,[.022,-.012,-.009])
    rgb*=1.-np.outer(recess,[.07,.11,.12])-np.outer(canal,[.12,.15,.14])
    rgb+=np.outer(g(y-36.,6.)*g(z-1627.,6.),[-.03,-.033,-.023])
    rgb=tone+(rgb-tone)*s((x1-H)/3.)[:,None]
    c=np.column_stack([rgb,np.ones(len(v))])
    uv=np.column_stack([.5+(y-29.)/67.,.5+(z-1610.)/80.])
    return v,f,c,uv
def material():
    import bpy
    m=bpy.data.materials.new('A · Auricle | skin and concha')
    m.use_nodes=True;m.diffuse_color=(.49,.273,.196,1.)
    nt=m.node_tree
    def node(kind,x,y):
        o=nt.nodes.new('ShaderNode'+kind);o.location=(x,y);return o
    p=nt.nodes.get('Principled BSDF');p.location=(130,260)
    nt.nodes.get('Material Output').location=(530,260)
    p.inputs['Roughness'].default_value=.512
    p.inputs['IOR'].default_value=1.417
    p.inputs['Specular IOR Level'].default_value=.313
    p.inputs['Subsurface Weight'].default_value=.385
    p.inputs['Subsurface Scale'].default_value=.00117
    p.inputs['Subsurface Radius'].default_value=(1.,.465,.267)
    a=node('Attribute',-930,360);a.attribute_name='AuricleTone'
    coord=node('TexCoord',-1170,-20)
    specks=node('TexNoise',-880,-115)
    specks.inputs['Scale'].default_value=1400.
    specks.inputs['Detail'].default_value=3.8
    nt.links.new(coord.outputs['Object'],specks.inputs['Vector'])
    b=node('Bump',-285,-165)
    b.inputs['Strength'].default_value=.185;b.inputs['Distance'].default_value=.000084
    nt.links.new(specks.outputs['Fac'],b.inputs['Height'])
    nt.links.new(b.outputs['Normal'],p.inputs['Normal'])
    oc=node('AmbientOcclusion',-560,305)
    oc.inputs['Distance'].default_value=.0038;oc.samples=4
    mult=node('MixRGB',-205,330)
    mult.blend_type='MULTIPLY';mult.inputs[0].default_value=.118
    nt.links.new(a.outputs['Color'],mult.inputs[1])
    nt.links.new(oc.outputs['Color'],mult.inputs[2])
    nt.links.new(mult.outputs[0],p.inputs['Base Color'])
    return m
def make(collection,holder):
    import bpy
    v,f,c,uv=build()
    mat=material()
    result=[]
    for sign,side in [(1,'L'),(-1,'R')]:
        P=v*[sign,1,1]*.001
        F=f if sign>0 else f[:,::-1].copy()
        m=bpy.data.meshes.new('Vitruvian · Pinna '+side)
        m.from_pydata(P.tolist(),[],F.tolist())
        m.polygons.foreach_set('use_smooth',np.ones(len(F),bool))
        m.uv_layers.new(name='Auricle · lateral',do_init=False).data.foreach_set('uv',uv[F].astype('f').ravel())
        m.color_attributes.new(name='AuricleTone',type='FLOAT_COLOR',domain='POINT').data.foreach_set('color',c.astype('f').ravel())
        m.materials.append(mat);m.update()
        obj=bpy.data.objects.new('Jade | Auricle · '+side,m)
        collection.objects.link(obj);obj.parent=holder
        obj['Source']='CharMorph Vitruvian (CC0) · c252d1fc · AF fitted auricle. Local colour and curvature.'
        result.append(obj)
    return result
