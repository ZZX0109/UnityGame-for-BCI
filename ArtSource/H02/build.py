"""H02 source + FBX generator. Execute in Blender background with -- raw-root Male|Female."""
import bpy,bmesh,sys,math,random,json,os
from mathutils import Vector,Matrix,Quaternion
from mathutils.bvhtree import BVHTree
import numpy as np
from pathlib import Path
from math import pi,sin,cos,sqrt,exp
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here))
root=here.parents[1]
runtime=root/'Assets/LL01H02'
textures=runtime/'Textures'
args=sys.argv[sys.argv.index('--')+1:]
src=Path(args[0]).resolve()
sex=args[1]; female=sex=='Female'
ev=root.parent/'LL01-H02-Evidence'
cache=Path(args[2]).resolve() if len(args)>2 and args[2]!='base' else ev/'source'
cache.mkdir(exist_ok=True,parents=True)
fbx_dir=cache/'Models' if cache!=ev/'source' else runtime/'Models'
random.seed(219 if female else 113)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene=bpy.context.scene
def append(file,name):
    with bpy.data.libraries.load(str(src/file))as(_,to):to.objects=[name]
    obj=to.objects[0]
    scene.collection.objects.link(obj)
    return obj
body=append('char.blend','cm_vitruvian')
body.name='Body_LOD0'
m=body.data
rig=append('rigs.blend','mixamo_vitruvian')
rig.name=sex+'Rig'
def array(obj):
    v=np.empty((len(obj.data.vertices),3),'f')
    obj.data.vertices.foreach_get('co',v.ravel())
    return v
def coords(o,v):
    o.data.vertices.foreach_set('co',np.asarray(v,dtype='f').ravel())
    o.data.update()
def groups(file):
    f=np.load(src/file);start=0
    for name,n in zip(f['names'].item().decode().split('\0'),f['cnt']):
        stop=start+int(n)
        yield name, f['idx'][start:stop],f['weights'][start:stop]
        start=stop
def morph(name,layer='L2'):
    v=np.zeros_like(base)
    path=src/'morphs'/layer/name
    if path.with_suffix('.npz').is_file():
        data=np.load(path.with_suffix('.npz'))
        v[data['idx']]=data['delta']
    elif path.with_suffix('.npy').is_file():
        v=np.load(path.with_suffix('.npy'))
        assert np.abs(v).max()<.38,name
    else:raise FileNotFoundError(path)
    return v
base=np.load(src/'morphs/L1/Default.npy').astype('f')
# Adult proportions. Independent faces, musculature, leg proportions and wardrobe blocks.
recipe=({'Gender_Female':.94,'BodyType_EctoMorph':.32,'BodyType_Lean':.11,'Chest_Breast_Size':.06,
    'Waist_Hips_Width':.18,'Waist_Width':-.12,'Waist_GluteSize':.12,'Legs_Quad_Size':.16,
    'Legs_Calves_Size':.16,'Legs_Thigh_Size':.08,'Neck_Length':.10,'Jaw_Width':-.16,
    'Cheeks_UpperCheek_Bone':.23,'Cheeks_BuccalFat':.19,'Nose_Potrusion':-.18,
    'Mouth_Lips_UpperLipArch':.16,'Eyes_EyelidsAngle2':.17,'Race_EastAsian':.36,
    'Chin_Width':-.10,'Hands_Size':-.08,'Legs_FeetSize':-.08}
    if female else {'Gender_Male':.99,'BodyType_MesoMorph':.43,'BodyType_Muscular':.18,
    'Shoulders_ShoulderWidth':.28,'Shoulders_ShoulderTrapeziusSize':.23,
    'Arms_Armpit_Loc_Z':.1,'Arms_BicepSize':.35,'Arms_TricepSize':.24,'Arms_Forearm_Girth':.28,
    'Cheeks_BoneDefinition':.11,'Legs_Calves_Size':.24,'Legs_Hamstring_Size':.23,
    'Legs_Quad_Size':.32,'Legs_Thigh_Size':.22,'Jaw_Mandible':.25,'Jaw_Width':.3,
    'Jaw_Definition':.18,'Nose_NasalBone':.15,'Chin_Portrusion':.17,'Chin_ChinCleft':.16,
    'Race_MiddleEastern':.22,'Hands_Girth':.22,'Waist_Width':.16,'Mouth_Lips_Length':.09})
V=base.copy()
for name,amt in recipe.items():V+=amt*morph(name)
def fall(v,center,width):return np.exp(-np.square((v-center)/width))
x,y,z=V.T
# Slight unequal eyebrow height and one-sided cheek fullness.
V[:,2]+=(.0012 if female else -.0014)*fall(x,.037,.026)*fall(z,1.656,.022)*fall(y,-.054,.048)
V[:,1]-=(.0015 if female else .002)*fall(x,-.044,.029)*fall(z,1.603,.032)*fall(y,-.048,.03)
# A standing base with feet roughly hip-width apart and a preferred knee plane.
def stance(verts):
    xx,yy,zz=verts.T.copy()
    xx-=np.sign(xx)*np.clip((.97-zz)/.86,0,1)*(.092 if female else .083)
    yy-=.025*fall(zz,.535,.235)
    zz+=np.minimum(zz,.96)*(.018 if female else -.01)
    return np.column_stack((xx,yy,zz))
def fit(verts):
    return (stance(verts)-floor)*scale
floor=np.array([0.,0.,float(stance(V)[:,2].min())])
height=1.65 if female else 1.76
scale=height/(stance(V)[:,2].max()-floor[2])
verts=fit(V)
coords(body,verts)
# Weighted fitting of original game skeleton: preserve authored joint offset from its anchors.
anchor={}
for key,idx,w in groups('joints/Mixamo.npz'):
    anchor[key[6:]]=np.average(V[idx]-base[idx],axis=0,weights=w)
def bone_name(s):
    s=s.split(':')[-1]
    if s in ('Hips','Spine','Spine1','Spine2','Head','Neck'):
        return dict(Hips='pelvis',Spine='spine',Spine1='chest',Spine2='upper_chest',Head='head',Neck='neck')[s]
    side='.L' if s.startswith('Left') else '.R'
    part=s.removeprefix('Left').removeprefix('Right')
    return {'UpLeg':'thigh','Leg':'shin','Foot':'foot','ToeBase':'toe','Shoulder':'clavicle','Arm':'upper_arm','ForeArm':'forearm','Hand':'hand'}.get(part,part)+side
def activate(o):
    bpy.ops.object.select_all(action='DESELECT')
    o.select_set(True);bpy.context.view_layer.objects.active=o
activate(rig);bpy.ops.object.mode_set(mode='EDIT')
bones=rig.data.edit_bones
points={}
for b in bones:
    for end in ('head','tail'):
        co=np.array(getattr(b,end))
        diff=anchor.get(b.name+'_'+end)
        if diff is None:
            if end=='head' and b.parent:diff=anchor.get(b.parent.name+'_tail')
            if diff is None and b.children:diff=anchor.get(b.children[0].name+'_head')
        points[b.name,end]=fit((co+(0 if diff is None else diff))[None,:])[0]
mapping={}
for b in bones:b.use_connect=False
for b in bones:
    b.head=points[b.name,'head'];b.tail=points[b.name,'tail']
    mapping[b.name]=bone_name(b.name)
    b.name=bone_name(b.name)
for side in ('.L','.R'):
    a,b,c,d=[bones[n+side] for n in ('thigh','shin','foot','toe')]
    b.head.x=(a.head.x+c.head.x)*.5
    b.head.y=(a.head.y+c.head.y)*.5-.023
    a.tail=b.head;b.tail=c.head;c.tail=d.head
    for i in (b,c,d):i.use_connect=True
bpy.ops.object.mode_set(mode='OBJECT')
body.vertex_groups.clear()
wg=list(groups('weights/mixamo.npz'))
weights=np.zeros((len(V),len(wg)),dtype='f')
for i,(name,idx,w) in enumerate(wg):weights[idx,i]=w
weights/=np.maximum(1.e-8,weights.sum(axis=1))[:,None]
# Do not let shin influences or ankle bulges propagate through a planted sole.
for left in (True,False):
    side='.L' if left else '.R'
    footmask=((verts[:,0]>0)==left)&(verts[:,2]<.045)
    foot=[i for i,(name,_,_) in enumerate(wg) if bone_name(name) in ('foot'+side,'toe'+side)]
    assert len(foot)==2
    original_w=weights[footmask][:,foot]
    original_w[original_w.sum(axis=1)<.0001,0]=1
    weights[footmask]=0
    weights[np.ix_(footmask,foot)]=original_w/original_w.sum(axis=1)[:,None]
for i,(name,idx,w) in enumerate(wg):
    group=body.vertex_groups.new(name=bone_name(name))
    for k in idx:
        group.add([int(k)],float(weights[k,i]),'REPLACE')
def skin(obj):
    obj.parent=rig
    md=obj.modifiers.new('H02 · deformation','ARMATURE')
    md.object=rig;md.use_deform_preserve_volume=False
def rigid(obj,name='head'):
    g=obj.vertex_groups.new(name=name)
    g.add(list(range(len(obj.data.vertices))),1.,'REPLACE')
    skin(obj)
def material(name,color,rough=.55,sub=0):
    if name in bpy.data.materials:return bpy.data.materials[name]
    mat=bpy.data.materials.new(name)
    mat.diffuse_color=(*color,1)
    mat.roughness=rough
    mat.use_nodes=True
    nt=mat.node_tree; bs=nt.nodes.get('Principled BSDF')
    bs.inputs['Base Color'].default_value=(*color,1)
    bs.inputs['Roughness'].default_value=rough
    bs.inputs['Subsurface Weight'].default_value=sub
    bs.inputs['Subsurface Scale'].default_value=.003
    for token,socket in [('BaseColor','Base Color'),('Normal','Normal'),('Roughness','Roughness')]:
        f=textures/(name+'_'+token+'.png')
        if not f.exists():continue
        tex=nt.nodes.new('ShaderNodeTexImage')
        tex.image=bpy.data.images.load(str(f),check_existing=True)
        out=tex.outputs['Color']
        if token!='BaseColor':tex.image.colorspace_settings.name='Non-Color'
        if token=='Normal':
            bump=nt.nodes.new('ShaderNodeNormalMap')
            nt.links.new(out,bump.inputs[1]);out=bump.outputs[0]
        nt.links.new(out,bs.inputs[socket])
    return mat
# Preserve only the authored Vitruvian UV layout in the runtime mesh.
uv=m.uv_layers.active
for l in list(m.uv_layers):
    if l.name!=uv.name:m.uv_layers.remove(l)
uv=m.uv_layers[0];uv.active_render=True
m.materials.clear()
for mat in [material(sex+'Skin',(.52,.28,.16),.49,.09),material('Mouth',(.17,.038,.025),.51),material('Sclera',(.63,.62,.56),.23),
           material(sex+'Iris',(.092,.045,.014),.19),material('Tear',(.39,.146,.097),.17),material('Pupil',(.003,.002,.002),.18)]:
    m.materials.append(mat)
# Re-index from an untouched source; clearing slots resets face assignments.
with bpy.data.libraries.load(str(src/'char.blend')) as (_,to):to.objects=['cm_vitruvian']
original=to.objects[0]
orig=np.array([q.material_index for q in original.data.polygons])
for q in m.polygons:
    i=orig[q.index]
    q.use_smooth=True
    q.material_index={4:0,5:0,3:2,0:3,1:1,2:5,7:4}.get(i,0)
    if i in (4,5):
        tile=min(3,max(0,int(uv.data[q.loop_start].uv.x)))
        for k in q.loop_indices:
            u,v=uv.data[k].uv
            uv.data[k].uv=((u-tile+(tile%2))*.5,(v+tile//2)*.5)
    # Project a limbal ring and iris onto the cornea. The underlying iris/pupil remain editable.
    if i==3:
        x,y,z=base[list(q.vertices)].mean(axis=0)
        if y<-.054 and math.hypot(abs(x)-.03349,z-1.63458)<.0076:
            q.material_index=3
            for k in q.loop_indices:
                x,y,z=base[m.loops[k].vertex_index]
                uv.data[k].uv=(.5+(x-np.sign(x)*.03349)/.014,.5+(z-1.63458)/.014)
    # Some internal, flat-coloured mouth and eye polygons have a single UV point.
    # Use a local projection for a valid tangent frame on those faces.
    uvs=[uv.data[k].uv.copy() for k in q.loop_indices]
    if abs(sum(a.x*b.y-a.y*b.x for a,b in zip(uvs,uvs[1:]+uvs[:1])))<2e-12:
        axis=q.normal.orthogonal().normalized()
        other=q.normal.cross(axis)
        for k in q.loop_indices:
            pt=m.vertices[m.loops[k].vertex_index].co-q.center
            uv.data[k].uv=(.5+pt.dot(axis)*2,.5+pt.dot(other)*2)
bpy.data.objects.remove(original,do_unlink=True)
skin(body)
def shapekey(o,name,delta):
    if not o.data.shape_keys:o.shape_key_add(name='Basis').value=0
    k=o.shape_key_add(name=name,from_mix=False)
    k.value=0
    k.data.foreach_set('co',(array(o)+delta).astype('f').ravel())
    return k
expressions={'Blink.L':'Eyes_Closed_Left','Blink.R':'Eyes_Closed_Right','Smile':'Smile_Lips_Closed',
 'JawOpen':'Jaw_Lower','BrowUp.L':'Eyebrows_Raised_Left','BrowUp.R':'Eyebrows_Raised_Right',
 'Frown.L':'Frown_Left','Frown.R':'Frown_Right','Cheeks':'Cheeks_Puffed','Squint':'Eyes_Squint','Sad':'Sad','Happy':'Happy'}
for key,srcname in expressions.items():shapekey(body,key,morph(srcname,'L3')*scale)
def corrective(o):
    v=array(o)
    for side,s in [('.L',1),('.R',-1)]:
        for key,bn,rad,push in [('KneeFlex','shin',.074,.012),('HipFlex','thigh',.131,.013),('AnkleFlex','foot',.05,.005)]:
            c=np.array(rig.data.bones[bn+side].head_local)
            offset=v-c
            d=np.linalg.norm(offset,axis=1)
            if key=='KneeFlex' and o.name.startswith('Shorts'):
                # Cuff rides up over the hamstrings when the calf approaches the thigh.
                fold=np.clip(s*v[:,0]/.053,0,1)*np.clip((offset[:,1]+.008)/.063,0,1)
                fold*=np.clip((.36*scale-offset[:,2])/(.175*scale),0,1)
                shapekey(o,key+side,np.column_stack((fold*0,.007*fold,(.032 if female else .042)*fold)))
                continue
            if key=='HipFlex' and o.name.startswith('Shirt'):
                # Wrinkle the front hem above the hip crease during seated flexion.
                bend=np.clip(.5+s*v[:,0]/.08,0,1)*np.clip((1.25*scale-v[:,2])/(.175*scale),0,1)
                fold=bend*np.clip((.02-v[:,1])/.081,0,1)
                rear=bend*np.clip((v[:,1]-.02)/.063,0,1)
                shapekey(o,key+side,np.column_stack((.004*bend*np.tanh(v[:,0]*12),.009*rear-.003*fold,.015*fold)))
                continue
            if min(d)>.18:continue
            # Recover anterior patellar volume, posterior gluteal arc and heel under flexion.
            direction=-1 if key=='KneeFlex' else 1
            amp=push*fall(d,0,rad*1.14)*np.clip(.55+direction*offset[:,1]/rad,0,1)
            amp*=np.clip((v[:,2]-.045)/.04,0,1)
            shift=np.column_stack((amp*offset[:,0]/rad,.92*direction*amp,-.22*amp))
            shapekey(o,key+side,shift)
corrective(body)
def save(name):
    bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=str(cache/(sex+name+'.blend')),compress=True,relative_remap=False)
def data_json():
    record={'sex':sex,'metres':height,'recipe':recipe,'skeletonMap':mapping,'bones':{b.name:{'parent':b.parent.name if b.parent else None,'head':list(b.head_local),'tail':list(b.tail_local),'rest':[list(row) for row in b.matrix_local]} for b in rig.data.bones}}
    (cache/(sex+'.json')).write_text(json.dumps(record,indent=2),encoding='utf8')
data_json()
if 'base' in args:
    print('Calibrated',sex,verts.max(axis=0))
    for b in rig.data.bones:
        if b.name in ['head','pelvis','thigh.L','shin.L','foot.L','toe.L','neck']:print(b.name,b.head_local)
    save('_calibration')
else:
    exec((here/'tailor.py').read_text(encoding='utf8'))
    exec((here/'groom.py').read_text(encoding='utf8'))
    exec((here/'features.py').read_text(encoding='utf8'))
    exec((here/'publish.py').read_text(encoding='utf8'))
