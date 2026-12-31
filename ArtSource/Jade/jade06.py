"""Jade 06 A. Assemble and render from local geometry in Blender. Portrait design comparison."""
import bpy,sys,math,os,json,hashlib,numpy as np
from pathlib import Path
from mathutils import Vector,Matrix
sys.dont_write_bytecode=True
here=Path(__file__).resolve().parent
sys.path[:0]=[str(here),str(here.parent/'H02S')]
from base06 import *
import studio,surface,ear06,tail06
from surface import node,solid,attr
args=sys.argv[sys.argv.index('--')+1:]
mode=args[0]
FILE06=OUT/'Jade-06A.blend'
def read(a,prop,k,dtype='f'):
 out=np.empty((len(a),k),dtype);a.foreach_get(prop,out.ravel());return out
def group(n):
 c=bpy.data.collections.new(n);sc.collection.children.link(c);return c
def mount(c,n,d):
 o=bpy.data.objects.new(n,d);c.objects.link(o);o.parent=holder;return o
def mesh(n,v,fq,ft):
 m=bpy.data.meshes.new(n)
 m.vertices.add(len(v));m.vertices.foreach_set('co',v.astype('f').ravel())
 ls=np.r_[fq.ravel(),ft.ravel()].astype('i')
 m.loops.add(len(ls));m.loops.foreach_set('vertex_index',ls)
 m.polygons.add(len(fq)+len(ft))
 start=np.r_[np.arange(0,fq.size,4),fq.size+np.arange(0,ft.size,3)]
 m.polygons.foreach_set('loop_start',start.astype('i'))
 m.polygons.foreach_set('use_smooth',np.ones(len(start),bool));m.update(calc_edges=True)
 return m,ls
def attribute(m,key,value):
 data=np.asarray(value,'f')
 kind={1:('FLOAT','value'),3:('FLOAT_VECTOR','vector'),4:('FLOAT_COLOR','color')}[1 if data.ndim==1 else data.shape[1]]
 m.attributes.new(key,kind[0],'POINT').data.foreach_set(kind[1],data.ravel())
def unit(x):return x/np.maximum(np.linalg.norm(x,axis=-1,keepdims=True),1e-9)
def head():
 global FACE
 o=sc.objects['Jade | Head'];body=sc.objects['Jade | Body'].data
 skin=o.data.materials[0]
 p=np.load(SIX/'surface.npy');FACE=p
 import comb06
 gap=comb06.trace(p,0,mask=True)
 # Restore a lean cranial surface underneath the raised comb. Style from the untouched guide surface.
 scalp=ease(gap,0.,24.)
 stretch=ease(p[:,:,2],1641.,1694.)+.69*ease(p[:,:,1],49.,75.)*ease(p[:,:,2],1704.,1656.)
 contraction=scalp*np.minimum(1.,stretch)
 # The fitted pinnae depend on the uncompressed scalp across the full attachment.
 contraction*=1.-ease(p[:,:,1],-7.,1.)*ease(p[:,:,1],84.,66.)*ease(p[:,:,2],1680.,1655.)
 delta=(p-[0.,13.,1661.])*contraction[:,:,None]*[.176,.123,.068]
 p=p-delta
 rows,n,_=p.shape;d=np.load(BUILD/'head.npz');idx=d['neck']
 rim=read(body.vertices,'co',3)[idx].astype('d')*1000.
 v=p.reshape(-1,3)
 I=np.arange(len(v)).reshape(rows,n);J=np.roll(I,-1,1)
 quads=np.stack([I[:-1],J[:-1],J[1:],I[1:]],axis=-1).reshape(-1,4)
 fan=np.stack([I[-1],J[-1],np.full(n,len(v))],axis=1)
 R=np.arange(len(rim))+len(v)+1
 def phi(a):
  ang=np.unwrap(np.arctan2(a[:,0],a[0,1]+50.-a[:,1]))/(2*np.pi)
  return np.r_[ang-ang[0],1.]
 aa=phi(p[0]);bb=phi(rim);strip=[]
 i=j=0
 while i<n or j<len(rim):
  a=i%n;b=R[j%len(rim)]
  if i<n and (j==len(rim) or aa[i+1]<=bb[j+1]):
   strip.append((b,(i+1)%n,a));i+=1
  else:
   strip.append((b,R[(j+1)%len(rim)],a));j+=1
 v=np.vstack((v,[0.,p[-1,0,1]+.96,p[-1,0,2]+.14],rim))
 o.shape_key_clear();o.vertex_groups.clear()
 old=o.data
 m,ls=mesh('06 A · Continuous meridians / resampled 062',v*.001,quads,np.vstack((fan,strip)))
 o.data=m
 if old.users==0:bpy.data.meshes.remove(old)
 o.vertex_groups.new(name='Neck seam · 224').add(R.tolist(),1.,'REPLACE')
 # Longitudinal UVs. Place the only meridian cut at the nape.
 rows_uv=np.linspace(.022,.999,rows)
 u=np.r_[(I.ravel()/n+.5)%1,.5,(bb[:-1]+.5)%1]
 y=np.r_[np.repeat(rows_uv,n),1.,np.full(len(rim),.001)]
 lu=u[ls].copy()
 for begin,k in [(0,4),(quads.size,3)]:
  a=lu[begin:(quads.size if k==4 else None)].reshape(-1,k)
  wrap=np.ptp(a,axis=1)>.5
  a[wrap]=np.where(a[wrap]<.5,a[wrap]+1.,a[wrap])
 lu[quads.size+2:quads.size+n*3:3]=(lu[quads.size:quads.size+n*3:3]+lu[quads.size+1:quads.size+n*3:3])*.5
 uv=m.uv_layers.new(name='Jade 06 · Auricular and face',do_init=False)
 uv.data.foreach_set('uv',np.column_stack((.002+.996*lu,y[ls])).astype('f').ravel())
 t=np.load(SIX/'skin.npz')
 tone=np.tile([.47,.25,.174,1],(len(v),1))
 tone[:p.shape[0]*n,:3]=t['tone'].reshape(-1,3)
 density=ease(gap.ravel(),-1.6,4.4)
 tone[:-225,:3]=lerp(tone[:-225,:3],np.array([.019,.009,.007]),density[:,None])
 tone[-225,:3]=[.016,.012,.009]
 attribute(m,'JadeTone',tone)
 attribute(m,'JadeOil',np.r_[t['oil'].ravel(),np.full(225,.52)])
 attribute(m,'HairDensity',np.r_[density,1.,np.zeros(224)])
 norms=read(m.vertices,'normal',3)
 norms[R]=read(body.attributes['CutTangent'].data,'vector',3)[idx]
 w=ease(v[:,2],1518,1506)
 k=np.flatnonzero((v[:,2]<1518)&(np.arange(len(v))<len(v)-225))
 for j in np.array_split(k,10):
  u=np.linalg.norm(v[j,None,:]-rim[None,:,:],axis=2)
  wt=np.exp(-(u/6.5)**2)
  norms[j]=unit(wt@norms[R])
 attribute(m,'CutTangent',norms);attribute(m,'CutWeight',w)
 for n0 in skin.node_tree.nodes:
  if n0.type=='BUMP':
   n0.inputs['Strength'].default_value=.302;n0.inputs['Distance'].default_value=.000143
 m.materials.append(skin);m.update()
 o['Attribution']='Digital Reality Lab · HSRD-100 062 / CC BY 4.0 · A design matched, cheek and orbital sculpt, 3D resampling, new rear, new UV and surface colour.'
 o['Portrait version']='06 A · fitted closed smile'
 o['Grid rows']=rows;o['Grid columns']=n
 if mode=='save':
  o.shape_key_add(name='Jade 06 · A',from_mix=False)
  x0,y0,z0=v.T
  for sign,side in [(-1,'R'),(1,'L')]:
   w0=g(x0-sign*25.,14.)*g(z0-1580.5,10.)*ease(-y0,20.,55.)
   dst=v+w0[:,None]*np.array([-sign*2.,-3.2,-3.1])
   sk=o.shape_key_add(name='Relax smile · '+side,from_mix=False)
   sk.data.foreach_set('co',(dst*.001).astype('f').ravel());sk.value=0.
 print('head',len(v),len(m.polygons),len(m.loop_triangles),flush=True)
def eyes():
 for o in list(sc.objects):
  name=o.name
  if not name.startswith(('Tapered','Lid rims','Corneal')):continue
  m=o.data
  if o.type=='CURVE':
   for sp in m.splines:
    a=read(sp.points,'co',4);a[:,:3]=shape(a[:,:3]*1000)*.001
    sp.points.foreach_set('co',a.ravel())
   if name.startswith('Tapered'):m.bevel_depth*=1.12
   else:m.materials[0]=solid('06 · wet rim '+name,(.325,.125,.086),.27)[0]
  else:
   p=shape(read(m.vertices,'co',3)*1000)
   x,y,z=p.T
   dx=(abs(x)-30.32);dz=z-1642.58
   r=np.hypot(dx,dz)
   p[:,1]-=3.27*g(dx,5.5)*g(dz,6.1)
   m.vertices.foreach_set('co',(p*.001).astype('f').ravel())
   az=np.arctan2(dz,dx)
   up,bt,t=lids06(x)
   margin=np.minimum(up-z,z-bt)
   c=ease(abs(t),.53,1.)
   white=np.array([.322,.272,.254]) - np.outer(c,[.091,.116,.118])
   white-=np.outer(ease(-t,.65,1.),[.054,.075,.063])
   fibre=np.sin(az*155.+np.sin(r*1.3))*.086+np.cos(az*99.-r*.62)*.15+.18*np.sin(az*48.+r*.67)
   brown=np.array([.042,.019,.013])*(1.+fibre+.28*np.sin(r*5.1)-.21*np.sin(az))[:,None]
   brown*=1.-.735*ease(r,4.7,5.51)[:,None]
   brown=lerp(brown,np.array([.0028,.0013,.0018]),ease(r,2.72,2.32)[:,None])
   rgb=lerp(white,brown,ease(r,6.15,5.68)[:,None])
   rgb*=((1.-.37*ease(up-z,5.4,.1))*(1.-.33*ease(margin,1.8,.03)))[:,None]
   col=m.color_attributes['Relief']
   col.data.foreach_set('color',np.column_stack((rgb,np.ones(len(p)))).astype('f').ravel());m.update()
   bs=m.materials[0].node_tree.nodes.get('Principled BSDF')
   bs.inputs['Roughness'].default_value=.096;bs.inputs['Specular IOR Level'].default_value=.39
def strands(c,name,pts,radii,materials,ind,depth=.0001):
 cv=bpy.data.curves.new(name,'CURVE');cv.dimensions='3D';cv.resolution_u=1;cv.bevel_resolution=0;cv.bevel_depth=depth;cv.use_fill_caps=True
 obj=mount(c,name,cv)
 for m in materials:cv.materials.append(m)
 for p,r,i in zip(pts,radii,ind):
  path=cv.splines.new('POLY');path.points.add(len(p)-1);path.use_smooth=True;path.material_index=int(i)
  path.points.foreach_set('co',np.column_stack([p*.001,np.ones(len(p))]).astype('f').ravel())
  path.points.foreach_set('radius',np.asarray(r,'f'))
 return obj
def brows(c):
 # interpolate on the actual scanned forehead support
 rng=np.random.default_rng(45620)
 local=FACE[(FACE[:,0,2]>1650)&(FACE[:,0,2]<1668),:290]
 def depth(x,z):
  j=np.interp(z,local[:,0,2],np.arange(len(local)))
  a=np.clip(np.floor(j).astype(int),0,len(local)-2)
  def cut(k):
   r=np.interp(k,np.arange(len(local)),local[:,-1,0])/np.sin(np.pi*.5*(289/360.))
   v=np.arcsin(np.minimum(x/r,.99))*720./np.pi
   u=np.minimum(np.floor(v).astype(int),288)
   return lerp(local[k,u,1],local[k,u+1,1],v-u)
  return lerp(cut(a),cut(a+1),j-a)
 colors=[solid('06 · Brow hair '+str(i),co,.61)[0] for i,co in enumerate([(.03,.016,.012),(.05,.032,.024),(.084,.044,.027)])]
 for side,sign in [('L',1.),('R',-1.)]:
  m=274;t=np.linspace(0,1,13)[None,:]
  a=rng.uniform(0.,1.,(m,1));b=rng.uniform(-1.,1.,(m,1))
  start=11.4+a*36.;length=rng.uniform(3.,8.2,(m,1))*(.185+.815*ease(a,0.,.62))
  x=start+t*length
  z=1660.-.0064*(x-37.)**2-.0102*np.maximum(0,x-40.)**2
  z+=b*(2.48-1.91*a)+(.2+1.56*(1.-a))*(t*2.-1.)+rng.uniform(-.6,.6,(m,1))
  y=depth(x,z)-(.40+.21*np.sin(t*np.pi))+rng.uniform(-.16,.125,(m,1))
  pt=np.stack([sign*x,y,z],axis=-1)
  radii=.445*rng.uniform(.7,1.36,(m,1))*(1.-.92*t**2)
  strands(c,'Brow · A · '+side,pt,radii,colors,rng.integers(0,3,m))
def outfit():
 # Raise the ribbed neckline, carrying the zip, tape, seams and knit as one.
 def shift(p):
  x,y,z=p.T[:3]
  band=ease(z,1.315,1.463)*ease(abs(x),.163,.062)*ease(y,.122,.015)
  z+=.0112*band
  y+=.0036*band*ease(y,.018,-.02)
  return p
 for o in sc.objects:
  if not any(c.name.startswith('04') for c in o.users_collection):continue
  if o.type=='MESH':
   p=shift(read(o.data.vertices,'co',3))
   o.data.vertices.foreach_set('co',p.ravel());o.data.update()
  elif o.type=='CURVE':
   for s in o.data.splines:
    if s.type=='BEZIER':
     for prop in ['co','handle_left','handle_right']:
      pts=s.bezier_points
      pts.foreach_set(prop,shift(read(pts,prop,3)).ravel())
    else:s.points.foreach_set('co',shift(read(s.points,'co',4)).ravel())
 for mat in sc.objects['AF · Training jersey'].data.materials:
  for n in mat.node_tree.nodes:
   if n.type=='BUMP':
    n.inputs['Strength'].default_value=.43;n.inputs['Distance'].default_value=.000195
def studio6():
 # Neutral studio and the same unoccluded view directions as the approved diptych.
 back=sc.objects['Studio sweep'];bs=back.data.materials[0].node_tree.nodes.get('Principled BSDF')
 bs.inputs['Base Color'].default_value=(.294,.329,.38,1.)
 bs.inputs['Emission Color'].default_value=(.354,.415,.523,1.);bs.inputs['Emission Strength'].default_value=.855
 for o in list(sc.objects):
  if o.type=='LIGHT':
   o.data.energy*=.74
   if 'fill' in o.name:o.data.energy=57.
   if 'hair light' in o.name:o.data.energy=104.;o.location=(1.04,.94,2.71);studio.look(o,[0.,0.,1.58])
   if 'eye card' in o.name:
    o.data.shape='DISK';o.data.size=.161;o.data.energy=15.8;o.location=(-.34,-1.02,1.93);studio.look(o,[0.,-.06,1.55])
   if 'softbox' in o.name:
    o.data.size=1.61;o.data.size_y=2.14;o.data.energy=126.;o.location.z=3.26;studio.look(o,[0.,0.,1.53])
 sc.world.node_tree.nodes.get('Background').inputs[1].default_value=.24
 sc.view_settings.exposure=-.675
 sc.cycles.max_bounces=4;sc.cycles.diffuse_bounces=2
 sc.cycles.device='CPU';sc.cycles.use_denoising=True
 sc.cycles.adaptive_threshold=.022;sc.render.use_persistent_data=True
def cam(view,preview=False,pair=False):
 f=holder.scale.x
 cw,ch=768,1024
 t=dict(front=0,side=90,angle=39,reverse=-42,rear=180,full=0,left=-90,eye=0,cover=-17)[view]
 theta=math.radians(t)
 target=np.array([2.66 if view=='front' else 0.,0.,1642.-(512-380)/2.55])
 wmm=cw/2.55
 if view=='side':
  target[1]=(1152-1038)/2.52;target[2]=1642.-(512-370)/2.52;wmm=cw/2.52
 if view in ('rear','angle','reverse','left'):
  target[1]=31. if view!='left' else 46.
  if view=='rear':target[2]=1578.
  wmm=342.
 if view=='eye':wmm=170.;ch=666;cw=1440;target[2]=1641.
 if view=='cover':target[2]=1545.;wmm=431.;cw=884;ch=1024
 if view=='full':target[2]=889.;wmm=1398.;cw=1000;ch=1350
 pitch=math.radians(2.85) if view=='front' else 0.
 target[2]-=65.8*math.sin(pitch)
 target=target*.001*f+[0,0,holder.location.z]
 cam=sc.camera;cam.data.type='ORTHO';cam.data.sensor_fit='HORIZONTAL'
 cam.data.ortho_scale=.001*wmm*f
 cam.location=Vector(target)+Vector([3.*math.sin(theta),-3.*math.cos(theta),3.*math.tan(pitch)])
 studio.look(cam,Vector(target))
 sc.objects['Studio sweep'].rotation_euler.z=theta
 factor=1. if pair or mode=='inspect' else .63 if preview else 1.5 if view in ('front','side','angle','cover') else 1.22
 sc.render.resolution_percentage=100
 sc.render.resolution_x=int(cw*factor);sc.render.resolution_y=int(ch*factor)
 sc.cycles.samples=14 if mode=='inspect' else 6 if preview else 25 if view in ('front','angle','side') else 16
 if preview:
  sc.cycles.max_bounces=3;sc.render.use_simplify=True;sc.cycles.texture_limit_render='1024'
 sc.view_layers[0].update()
def generate():
 global sc,holder
 bpy.ops.wm.open_mainfile(filepath=str(DEST05/'Jade-05.blend'),load_ui=False,use_scripts=False)
 sc=bpy.context.scene
 holder=next(o for o in sc.objects if o.name.startswith('Jade · A pose'))
 for o in list(sc.objects):
  if o.name.startswith(('Groom ·','Jade | Hair Cards','Brow ·')):bpy.data.objects.remove(o,do_unlink=True)
 for c in list(bpy.data.collections):
  if 'Hair Cards' in c.name:bpy.data.collections.remove(c)
 for t in list(bpy.data.texts):
  if t.name.startswith('Jade'):bpy.data.texts.remove(t)
 head();eyes();outfit()
 c=bpy.data.collections['03 · Hair study'];c.name='03 · A | high ponytail'
 brows(c);ear06.make(group('05 · A | left and right ear'),holder)
 if mode!='debug':
  import comb06
  tail06.make(c,holder)
  comb06.make(c,holder,FACE,mesh,mount,strands)
 studio6()
 print('06 objects',len(sc.objects),flush=True)
 if mode=='save':
  cam('front')
  bpy.data.texts.new('Jade · A / 06').write((here/'notes06.txt').read_text(encoding='utf-8-sig'))
  bpy.context.preferences.filepaths.save_version=0
  for area in bpy.context.screen.areas:
   if area.type=='VIEW_3D':
    sp=area.spaces.active;sp.overlay.show_overlays=False
    r=sp.region_3d;r.view_perspective='ORTHO';r.view_location=(0.,0.,1.50);r.view_rotation=Matrix.Rotation(math.pi/2,3,'X').to_quaternion();r.view_distance=.43
  sc.render.filepath='//Jade06-front.png'
  bpy.ops.outliner.orphans_purge(do_local_ids=True,do_linked_ids=False,do_recursive=True)
  bpy.ops.wm.save_as_mainfile(filepath=str(FILE06),compress=True)
def plaster():
 white=solid('Jade A · unpainted',(.642,.623,.59),.62)[0]
 clay=white.copy();clay.name='Jade · plaster matched neck normals'
 nt=clay.node_tree
 ps=nt.nodes.get('Principled BSDF')
 ns=node(nt,'Attribute',-700,-100);ns.attribute_name='CutTangent'
 geo=node(nt,'NewGeometry',-680,-420)
 weight=attr(nt,'CutWeight',-660,140,False)
 mix=node(nt,'MixRGB',-100,-230);mix.use_clamp=False
 nt.links.new(weight,mix.inputs[0]);nt.links.new(geo.outputs['Normal'],mix.inputs[1])
 nt.links.new(ns.outputs['Vector'],mix.inputs[2]);nt.links.new(mix.outputs[0],ps.inputs['Normal'])
 for o in sc.objects:
  if o.type not in ('CURVE','MESH') or o.name.startswith(('Studio sweep','Tapered','Brow')):continue
  if o.name.startswith('Corneal'):
   a=o.data.color_attributes['Relief'];co=read(a.data,'color',4)
   co[:,:3]=(co[:,:3]@[.25,.64,.11])[:,None];a.data.foreach_set('color',co.ravel())
  else:
   for slot in o.material_slots:slot.material=clay if o.name in ['Jade | Body','Jade | Head'] else white
def render():
 preview=mode in ('debug','preview','look','soft','inspect')
 folder=SIX if preview else OUT/'Clay' if mode=='clay' else OUT
 folder.mkdir(exist_ok=True)
 if mode in ('clay','soft'):plaster()
 for v in args[1:]:
  cam(v,preview)
  sc.render.filepath=str(folder/('Jade06-'+v+'.png'))
  bpy.ops.render.render(write_still=True)
if mode in ('preview','debug','save','inspect'):generate()
else:
 bpy.ops.wm.open_mainfile(filepath=str(FILE06),load_ui=False,use_scripts=False)
 sc=bpy.context.scene;holder=next(o for o in sc.objects if o.name.startswith('Jade · A pose'))
if mode!='save':render()
