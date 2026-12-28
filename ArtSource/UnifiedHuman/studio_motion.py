"""Blender 5, -b --factory-startup -P studio_motion.py -- <human_base_meshes_bundle.blend> [chair project]"""
import bpy,bmesh,sys
from pathlib import Path
from math import pi,sin,cos,atan2,hypot,exp,radians
from mathutils import Vector as V
from mathutils.bvhtree import BVHTree
import numpy as np
here=Path(__file__).resolve().parent
args=sys.argv[sys.argv.index('--')+1:]
out=here.parents[1]/'Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/Models'
def sat(x):return max(0,min(1,x))
def cut(bm,point,axis,select=lambda p:True):
    faces=[f for f in bm.faces if select(f.calc_center_median())]
    edges={e for f in faces for e in f.edges}
    bmesh.ops.bisect_plane(bm,geom=faces+list(edges),plane_co=point,plane_no=axis,dist=.000001)
def discard(bm,test):
    bmesh.ops.delete(bm,geom=[v for v in bm.verts if test(v.co)],context='VERTS')
def finish(bm,obj):
    bmesh.ops.triangulate(bm,faces=list(bm.faces))
    for f in bm.faces:f.smooth=True
    bm.to_mesh(obj.data);bm.free();obj.data.update()
def clothing(body,rig,scale,female):
    bm=bmesh.new();bm.from_mesh(body.data)
    for v in bm.verts:v.co*=scale
    def joint(k):return rig.matrix_world@rig.data.bones[k].head_local
    shoulder=joint('upperarm_l');elbow=joint('lowerarm_l')
    hip=joint('thigh_l').z;knee=joint('calf_l').z
    hem=hip*.39+knee*.61
    waist=hip+(.101 if female else .095)
    collar=joint('neck_01').z-.008
    sleeve=shoulder.lerp(elbow,.53)
    axis=(elbow-shoulder).normalized()
    cut(bm,(0,0,collar),(0,0,1))
    discard(bm,lambda p:p.z>collar+.00001)
    for z in (hem-.006,hem-.003,hem,hem+.006,hem+.012,waist-.008,waist,waist+.012,collar-.014,collar-.009):
        cut(bm,(0,0,z),(0,0,1),lambda p:abs(p.z-z)<.08)
    for s in (1,-1):
        for off in (.006,.003,0,-.007,-.014):
            cut(bm,(s*sleeve.x,0,sleeve.z+off/axis.z),(s*axis.x,0,axis.z),
                lambda p:p.x*s>shoulder.x*.77 and abs(p.z-sleeve.z)<.15)
        # Raglan seams, slanted side inset and a narrow woven stripe
        for dx in (0,.006):
            cut(bm,(s*(.080+dx),0,collar),(s,0,.54),lambda p:p.z>collar-.22 and s*p.x>0)
            cut(bm,(s*(.105+dx),0,waist),(s,0,-.16),lambda p:waist-.04<p.z<collar-.04 and s*p.x>0)
        for y in (-.033,-.028,-.007):
            cut(bm,(0,y,hem),(0,1,-.076),lambda p:hem-.03<p.z<waist+.03 and s*p.x>.13)
    bm.normal_update()
    for f in bm.faces:
        x,y,z=f.calc_center_median();x=abs(x)
        d=(x-sleeve.x)*axis.x+(z-sleeve.z)*axis.z
        m=0
        if hem<z<waist and x<shoulder.x*1.47:
            line=y-.076*(z-hem)
            m=2
            if x>.145 and -.033<line<-.007:m=3 if line<-.028 else 5
            if z<hem+.006 or z>waist-.008:m=5
        elif z>=waist and (x<shoulder.x*.96 or d<0):
            seam=x-.080+.54*(z-collar)
            side=x-.105-.16*(z-waist)
            m=1
            if side>0:m=5 if side>.006 else 3
            if z>collar-.19 and seam>0:m=5 if seam>.006 else 6
            if z>collar-.014:m=5 if z>collar-.009 else 3
            if x>shoulder.x*.90 and d>-.014:m=3 if d<-.007 else 2
            if z<waist+.012:m=5
        f.material_index=m
    # Cloth ease, compressing underarms, separate turned bindings and folds.
    for v in bm.verts:
        x,y,z=v.co
        if not any(f.material_index for f in v.link_faces):continue
        side=sat((abs(x)-.012)/.08)
        if z<waist:
            taper=sat((waist-z)/.24)
            ease=(.008+.016*taper**2+.0025*sin(58*x+11*z))*side
            if z<hem+.012:ease+=.003
            if abs(x)<.09:ease*=sat(abs(y)/.08)
        else:
            d=(abs(x)-sleeve.x)*axis.x+(z-sleeve.z)*axis.z
            ease=.009+.009*sat((waist+.30-z)/.28)
            ease+=.003*sin(98*z+6*sin(12*x))*sat((waist+.19-z)/.15)
            if z>collar-.014:ease=.006
            if abs(x)>shoulder.x and d>-.09:ease=.011+.006*sat(1+d/.09)
            if abs(x)>shoulder.x*.9 and -.014<d<0:ease+=.003
            if z<waist+.012:ease+=.002
        v.co+=v.normal*ease
    # Filter thin triangles where a seam crosses the original anatomical poles.
    band=[v for v in bm.verts if abs(v.co.z-hem)<.023 or abs(v.co.z-waist)<.025 or (v.co.z>collar-.03 and not v.is_boundary)]
    for _ in range(3):
        bmesh.ops.smooth_vert(bm,verts=band,factor=.32,use_axis_x=True,use_axis_y=True,use_axis_z=False)
    # neckline is stitched to the new Studio neck below
    return bm,collar

def create(name,female):
    bpy.ops.wm.open_mainfile(filepath=str(here/(name+'.blend')))
    rig=bpy.data.objects['Human.rig'];body=bpy.data.objects['Performance'];eyes=bpy.data.objects['Gaze']
    scale=body.matrix_world.to_scale().x
    for key in ('Ice','Copper','Brow','Lips','Line','Light'):
        body.data.materials.append(bpy.data.materials.new(key))
    bm,collar=clothing(body,rig,scale,female)
    weights=bm.verts.layers.deform.active
    head=body.vertex_groups['head'].index;neck=body.vertex_groups['neck_01'].index
    def vert(p):
        v=bm.verts.new(p)
        f=sat((p[2]-collar-.01)/.058)
        if f>0:v[weights][head]=f
        if f<1:v[weights][neck]=1-f
        return v
    def face(v,m):
        f=bm.faces.new(v);f.material_index=m;return f
    key='GEO-body_'+('female' if female else 'male')+'_realistic'
    with bpy.data.libraries.load(args[0]) as (src,dst):dst.objects=[k for k in src.objects if k.startswith(key)]
    for o in dst.objects:bpy.context.collection.objects.link(o)
    bpy.context.view_layer.update()
    base=bpy.data.objects[key]
    center=base.matrix_world.translation.x
    mesh=bmesh.new();mesh.from_mesh(base.data)
    mesh.transform(base.matrix_world)
    top=max(v.co.z for v in mesh.verts)
    dz=(1.65 if female else 1.76)-top
    for v in mesh.verts:v.co+=V((-center,0,dz))
    crown=top+dz
    level=collar+.014
    cut(mesh,(0,0,level),(0,0,1))
    discard(mesh,lambda p:p.z<level-.00001)
    mesh.verts.index_update()
    # Subdivision smooths the orbital rims and the silhouette of the lips
    bmesh.ops.subdivide_edges(mesh,edges=list(mesh.edges),cuts=1,use_grid_fill=True,smooth=.64)
    mesh.normal_update()
    surface=BVHTree.FromBMesh(mesh)
    def front(x,z):
        hit=surface.ray_cast(V((x,-.3,z)),V((0,1,0)))[0]
        return hit.y if hit else -.12
    rim=[v for v in bm.verts if v.is_boundary and v.co.z>collar-.014]
    mapping={v:vert(v.co) for v in mesh.verts}
    throat=[mapping[v] for v in mesh.verts if v.is_boundary and abs(v.co.z-level)<.004]
    # Continuous projected facial tint. No hard material boundary at the mouth.
    uv=bm.loops.layers.uv.verify()
    Y,X=np.mgrid[0:512,0:512]/511.
    X=(X-.5)*.2; Y=(1-Y)*.25
    def blur(x,y,w,h):return np.exp(-((abs(X)-x)/w)**2-((Y-y)/h)**2)
    baseTone=np.ones((512,512,4))
    lips=.177 if female else .186
    mid=lips-.003*(X/.026)**2
    edge=np.clip(1-(X/.026)**2,0,1)**.65
    width=np.where(Y<mid,.005+.002*np.sin(X*160)**2,.007)
    mouth=np.clip(((width*edge-abs(Y-mid))/.003)+.5,0,1)*np.clip(edge*6,0,1)
    eyesY=.107 if female else .111
    for tint,amount in [
            ((1,.86,.84),blur(.052,.145,.023,.019)),
            ((.77,.68,.65),blur(.033,eyesY-.004,.023,.012)),
            ((.63,.53,.48),blur(.010,.152,.005,.002)),
            ((.97,.62,.64) if female else (.9,.73,.72),mouth),
            ((.48,.32,.34),blur(0,mid,.022,.0013))]:
        baseTone[:,:,:3]*=1-(1-np.array(tint))*amount[:,:,None]
    tex=bpy.data.images.new(name+'Face',512,512,alpha=False)
    tex.colorspace_settings.name='Non-Color'
    tex.pixels.foreach_set(baseTone.astype('float32').ravel())
    tex.filepath_raw=str(here.parents[1]/'Assets/Resources/Motion'/(name+'Face.png'));tex.file_format='PNG';tex.save()
    for f in mesh.faces:
        x,y,z=f.calc_center_median();depth=crown-z
        frontFace=y<-.064
        patch=face([mapping[v] for v in f.verts],9 if frontFace else 0)
        if frontFace:
            for l in patch.loops:
                l[uv].uv=(.5+l.vert.co.x/.2,1-(crown-l.vert.co.z)/.25)
    print(name,'collar',len(rim),len(throat),level)
    # Zipper rings of different topology in polar order, with no open neck.
    def angle(v):return atan2(v.co.x,-v.co.y-.018)%(2*pi)
    for ring in [rim,throat]:ring.sort(key=angle)
    i=j=0
    while i<len(rim) or j<len(throat):
        a=rim[i%len(rim)];b=throat[j%len(throat)]
        def nxt(r,k):return angle(r[(k+1)%len(r)])+(2*pi if k+1>=len(r) else 0)
        if j==len(throat) or i<len(rim) and nxt(rim,i)<nxt(throat,j):
            i+=1;face((a,rim[i%len(rim)],b),5)
        else:
            j+=1;face((a,throat[j%len(throat)],b),5)
    gaze=bmesh.new()
    w=gaze.verts.layers.deform.new()
    eyeBone=eyes.vertex_groups.get('head') or eyes.vertex_groups.new(name='head')
    for key2 in ('Line','Light'):eyes.data.materials.append(bpy.data.materials[key2])
    for side in [-1,1]:
        eye=bpy.data.objects[key+'.eye.'+('L' if side>0 else 'R')]
        c=eye.matrix_world.translation+V((-center,0,dz))
        # Concentric corneal rings with a dark limbus, pupil and pinpoint reflection
        def globe(p,axes,mat):
            rings=[]
            for ai in [0.01,6,10,14,19,23,26,29,34,42,52,65,80,95,110,130,150,170,179.99]:
                a=radians(ai);row=[]
                for k in range(32):
                    b=k*pi/16
                    v=gaze.verts.new(p+V((axes*sin(a)*cos(b),-axes*cos(a),axes*sin(a)*sin(b))))
                    v[w][eyeBone.index]=1.;row.append(v)
                if rings:
                    for k in range(32):
                        f=gaze.faces.new((rings[-1][k-1],row[k-1],row[k],rings[-1][k]))
                        f.material_index=mat if mat else 2 if ai<=10 or ai==26 else 1 if ai<26 else 0
                rings.append(row)
        c.y+=.0016;c.z-=.0007
        globe(c,.0131,0);globe(c+V((-.002,-.01285,.0026)),.00085,3)
        prev=None
        for i in range(25):
            t=i/24;x=side*(.012+.044*t)
            z=c.z+.015+.004*sin(pi*t)-.001*t
            thick=(.0049 if female else .0062)*(.12+.88*sin(pi*t**.72)**.55)
            row=[vert((x,front(x,h)-.00065,h)) for h in (z-thick*.5,z+thick*.5)]
            if prev:
                f=[prev[0],row[0],row[1],prev[1]]
                face(f if side>0 else f[::-1],8)
            prev=row
    finish(gaze,eyes)
    for v in eyes.data.vertices:v.co/=scale
    hair(vert,face,crown,female,surface)
    mesh.free()
    for v in bm.verts:v.co/=scale
    finish(bm,body)
    # Separate the two heads at the inside of the collar. Only one is drawn at a time.
    portrait=body.copy();portrait.data=body.data.copy();portrait.name='Portrait'
    bpy.context.collection.objects.link(portrait)
    for obj in (body,portrait):
        trim=bmesh.new();trim.from_mesh(obj.data)
        discard(trim,lambda p:(p.z*scale>collar+.005) if obj==body else (p.z*scale<collar-.014))
        if obj==body:
            # Relax the garment and the major hinge loops without moving soles or joint pivots.
            for j in range(6):
                keep=[v for v in trim.verts if not v.is_boundary and v.co.z*scale>.22 and
                      (abs(v.co.x)*scale<.24 or (v.co.z*scale>1.18 and abs(v.co.x)*scale<.38))]
                bmesh.ops.smooth_vert(trim,verts=keep,factor=.44,use_axis_x=True,use_axis_y=True,use_axis_z=True)
        finish(trim,obj)
    shell=body.copy();shell.data=body.data.copy();shell.name='Form'
    bpy.context.collection.objects.link(shell)
    porcelain(shell,head,neck,crown,scale,collar,female)
    for o in dst.objects:bpy.data.objects.remove(o,do_unlink=True)
    bpy.context.view_layer.update()
    bpy.ops.object.select_all(action='SELECT')
    bpy.context.view_layer.objects.active=rig
    bpy.context.preferences.filepaths.save_version=0
    bpy.ops.wm.save_as_mainfile(filepath=str(here/(name+'Motion.blend')),compress=True)
    bpy.ops.export_scene.fbx(filepath=str(out/(name+'.fbx')),use_selection=True,object_types={'ARMATURE','MESH','EMPTY'},use_armature_deform_only=True,add_leaf_bones=False,bake_anim=False)

    if len(args)>1:
        # Keep a single moving hand per side. The chair owns the wrist and palm.
        chair=Path(args[1])/'Assets/Neuralife/Wheelchair/Resources/Motion'
        chair.mkdir(exist_ok=True)
        obj=body
        trim=bmesh.new();trim.from_mesh(obj.data)
        for sign in (-1,1):
            elbow=rig.matrix_world@rig.data.bones['lowerarm_'+('l' if sign>0 else 'r')].head_local
            wrist=rig.matrix_world@rig.data.bones['hand_'+('l' if sign>0 else 'r')].head_local
            axis=(wrist-elbow).normalized()
            point=elbow.lerp(wrist,.71)/scale
            for v in trim.verts:
                if sign*v.co.x*scale<.25:continue
                t=(v.co*scale-elbow).dot(axis)
                p=elbow+axis*t
                # Blend into the inside of the existing Elena wrist extension.
                u=sat((t/(wrist-elbow).length-.41)/.30)
                v.co=v.co.lerp(p/scale,.53*u*u)
            cut(trim,point,axis,lambda v:sign*v.x*scale>.25)
            discard(trim,lambda v:sign*v.x*scale>.25 and (v-point).dot(axis)>.00001)
        finish(trim,obj)
        bpy.ops.object.select_all(action='SELECT')
        bpy.ops.export_scene.fbx(filepath=str(chair/(name+'Rider.fbx')),use_selection=True,object_types={'ARMATURE','MESH','EMPTY'},use_armature_deform_only=True,add_leaf_bones=False,bake_anim=False)

def porcelain(shell,head,neck,crown,scale,collar,female):
    # Smooth industrial study, sections measured relative to the Studio cranium.
    # z below crown, half width, anterior and posterior depth in mm.
    sections=[
        (0,1,-42,-40),(3,23,-69,-14),(12,45,-94,11),(28,62,-116,33),
        (52,74,-134,49),(80,78,-142,55),(105,77,-144,52),(130,74,-146,43),
        (154,70,-148,25),(177,63,-147,-4),(196,53,-145,-32),(213,40,-140,-69),
        (222,27,-135,-92),(227,14,-127,-108),(228,1,-119,-117)]
    mesh=bmesh.new();weights=mesh.verts.layers.deform.new()
    def loft(spec,facial):
        previous=[]
        for depth,width,front,rear in spec:
            row=[]
            for i in range(64):
                angle=2*pi*i/64
                x=width*sin(angle)
                y=(rear+front)/2-(rear-front)*.5*cos(angle)
                z=crown-depth*.001 if facial else collar+depth*.001
                if facial:
                    # soften the brow and keep the bridge on the sagittal plane
                    y-=6*exp(-((depth-137)/31)**2-(x/25)**2)*max(0,cos(angle))
                    if female:x*=.945;y*=.96
                v=mesh.verts.new(V((x*.001,y*.001,z))/scale)
                h=sat((z-collar)/.085) if not facial else 1
                if h:v[weights][head]=h
                if h<1:v[weights][neck]=1-h
                row.append(v)
            if previous:
                for i in range(64):
                    mesh.faces.new([previous[i-1],row[i-1],row[i],previous[i]])
            else:mesh.faces.new(row)
            previous=row
        mesh.faces.new(previous[::-1])
    loft(sections,True)
    loft([(126,45,-106,6),(80,46,-103,12),(40,47,-92,18),(18,50,-83,26),
          (0,54,-78,33),(-10,52,-73,30),(-24,44,-67,27)],False)
    bmesh.ops.subdivide_edges(mesh,edges=list(mesh.edges),cuts=2,use_grid_fill=True,smooth=.79)
    bmesh.ops.recalc_face_normals(mesh,faces=list(mesh.faces))
    for _ in range(4):bmesh.ops.smooth_vert(mesh,verts=list(mesh.verts),factor=.4,use_axis_x=True,use_axis_y=True,use_axis_z=True)
    finish(mesh,shell)

def hair(vert,face,top,female,surface):
    # Polar scalp shell. Varying sweep, cut and relief are fitted to each cranium.
    c=V((0,-.043,top-.096))
    def shell(n,m,sample):
        prev=[]
        for j in range(m+1):
            row=[];colors=[]
            for i in range(n):
                p,col=sample(2*pi*i/n,j/m)
                row.append(vert(p));colors.append(col)
            if prev:
                for i in range(n):face([prev[i-1],row[i-1],row[i],prev[i]],colors[i])
            prev=row
    def skull(a,u):
        a+=(-.55 if female else .78)*(1-u)**1.5
        t=abs(atan2(sin(a),cos(a)))
        line=[(0,58),( .32,56),(.70,61),(.97,76),(1.18,80),(1.28,103),(1.37,77),(1.69,76),(1.94,90),(2.13,125),(2.6,133),(pi,137)]
        edge=next(r+(s-r)*(t-x)/(y-x) for (x,r),(y,s) in zip(line,line[1:]) if t<=y)
        polar=radians(edge+1.7*sin(a*7)+1.2*sin(a*14))*(.001+.999*u)
        d=V((sin(a)*sin(polar),-cos(a)*sin(polar),cos(polar)))
        hit=surface.ray_cast(c+d*.22,-d)[0]
        if hit is None:hit=c+d*.092
        wave=a+(1-u)*(.67 if female else -.98)+.025*sin(8*a+u*5)
        strands=(.5+.5*sin(wave*29))**.6
        high=exp(-((atan2(sin(a+.32),cos(a+.32)))/.94)**2)
        h=.008+(.009 if female else .012)*cos(polar*.89)**2
        h+=(.003 if female else .010)*high*sin(pi*u)**.5
        h+=sin(pi*u)**.4*(.0028*strands+.0014*sin(wave*13)+.0007*sin(wave*65))
        h*=sat((1-u)*13)
        if u==1:h=-.002
        return hit+d*h,7 if strands>.94 and u<.94 else 4
    shell(168,36,skull)
    if female:
        def bun(a,u):
            v=pi*(.001+u*.998)
            r=.054*(1+.065*sin(a*13+v*3))*sin(v)
            return V((r*sin(a),.041-r*.85*cos(a),top+.002+.052*cos(v))),7 if sin(a*13+v*3)>.86 else 4
        shell(96,22,bun)
for name in ('Atlas','Iris'):create(name,name=='Iris')
