"""Blender 5.2, from project root: blender -b --factory-startup -P ArtSource/UnifiedHuman/build.py -- <avatar-resources>"""
import bpy, bmesh, sys, runpy, tempfile, math
from pathlib import Path
from mathutils import Vector

here = Path(__file__).resolve().parent
source = Path(sys.argv[sys.argv.index('--')+1])
original = here.parent/'Avatar/generated/neutral_adult_rev2_20261120'
helper = runpy.run_path(str(original/'build_mpfb_avatar_rev2.py'))
human, target = helper['bootstrap_mpfb'](source/'mpfb2_v2.0.18/mpfb2-2.0.18/src', Path(tempfile.mkdtemp()))
out = here.parents[1]/'Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/Models'
out.mkdir(exist_ok=True)

def make(name, gender):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    macro=target.get_default_macro_info_dict()
    macro.update(gender=gender, age=.47, weight=.48, muscle=.58, height=.5, cupsize=.32)
    body=human.create_human(scale=.1,feet_on_ground=True,macro_detail_dict=macro)
    rig=human.add_builtin_rig(body,'game_engine',import_weights=True)
    eyes=human.add_mhclo_asset(str(source/'system-assets-cc0-fresh-20261120/eyes/low-poly/low-poly.mhclo'),body,
        asset_type='Eyes',subdiv_levels=0,material_type='NONE',set_up_rigging=True,interpolate_weights=True)
    bpy.context.view_layer.update()
    for o in (body, eyes):
        deps=bpy.context.evaluated_depsgraph_get()
        mesh=bpy.data.meshes.new_from_object(o.evaluated_get(deps),depsgraph=deps,preserve_all_data_layers=True)
        o.modifiers.clear()
        o.data=mesh
        o.modifiers.new('LL01 skin','ARMATURE').object=rig
        mesh.materials.clear()
    finish(name,rig,body,eyes)

def finish(name,rig,body,eyes):
    def paint(o, key, rgb):
        m=bpy.data.materials.new(key)
        m.diffuse_color=tuple((x/255)**2.2 for x in rgb)+(1,)
        m.roughness=.72
        o.data.materials.append(m)
    for key,c in [('Skin',(206,151,119)), ('Jersey',(20,131,143)),('Compression',(33,51,75)),
                  ('Trim',(80,220,197)),('Crop',(50,38,35)),('Panel',(18,97,115))]:paint(body,key,c)
    paint(eyes,'Sclera',(217,209,193));paint(eyes,'Iris',(52,42,36))
    mesh=body.data
    head=lambda key: rig.matrix_world@rig.data.bones[key].head_local
    top=max(v.co.z for v in mesh.vertices)
    neck=head('neck_01').z
    elbow=head('lowerarm_l').x
    shoulder=head('upperarm_l').x
    knee=head('calf_l').z
    hip=head('thigh_l').z
    hem=hip*.32+knee*.68
    belt=hip+.075*top
    eyeZ=sum(v.co.z for v in eyes.data.vertices)/len(eyes.data.vertices)
    eyeX=sum(abs(v.co.x) for v in eyes.data.vertices)/len(eyes.data.vertices)
    for f in eyes.data.polygons:
        f.use_smooth=True
        x,y,z=f.center
        f.material_index=int(math.hypot(abs(x)-eyeX,z-eyeZ)<.007)
    # One watertight surface across fabric/skin boundaries. Smooth the compression
    # layer over body details; never leave a second, intersecting skin underneath.
    neighbors=[[] for v in mesh.vertices]
    for a,b in (e.vertices for e in mesh.edges):
        neighbors[a].append(b);neighbors[b].append(a)
    for _ in range(8):
        before=[v.co.copy() for v in mesh.vertices]
        for v in mesh.vertices:
            x,y,z=v.co
            if abs(x)<shoulder and (hip-.035*top<z<belt or belt<z<neck-.05 and y<-.02):
                v.co=v.co.lerp(sum((before[i] for i in neighbors[v.index]),Vector())/len(neighbors[v.index]),.51)
    # Bisecting preserves shared vertices, UVs and the interpolated deform layer.
    bm=bmesh.new();bm.from_mesh(mesh)
    def cut(point,normal,select):
        faces=[f for f in bm.faces if select(f.calc_center_median())]
        edges={edge for face in faces for edge in face.edges}
        bmesh.ops.bisect_plane(bm,geom=faces+list(edges),plane_co=point,plane_no=normal,dist=.00001)
    for level in (hem,hem+.018,belt,belt+.009,neck-.012,neck):
        cut((0,0,level),(0,0,1),lambda p:abs(p.z-level)<.10)
    sx=shoulder*.48+elbow*.52
    sz=head('upperarm_l').z*.48+head('lowerarm_l').z*.52
    for side in (1,-1):
        cut((side*sx,0,sz),(side,0,-1),lambda p:side*p.x>shoulder*.88 and abs(p.z-sz)<.16)
    cut((0,-.115,eyeZ+.045),(0,.48,1),lambda p:p.z>eyeZ-.095)
    bm.to_mesh(mesh);bm.free()
    mesh.update()
    for f in mesh.polygons:
        f.use_smooth=True
        x,y,z=f.center;x=abs(x)
        if hem<z<belt and x<shoulder*1.57:f.material_index=3 if z<hem+.018 else 2
        if belt<z<neck and (x<shoulder*.99 or x-sx<z-sz):
            f.material_index=5 if z>neck-.012 or z<belt+.009 else 1
        if z>eyeZ-.086 and z>eyeZ+.045-.48*(y+.115):f.material_index=4
    for v in mesh.vertices:
        x,y,z=v.co
        if hem<z<neck and abs(x)<shoulder*.9:v.co+=v.normal*.003
        if z>eyeZ+.04:v.co+=v.normal*.004
    mesh.update()
    body.name='Performance';eyes.name='Gaze'
    root=helper['parent_avatar_under_root']();root.name=name+'Origin'
    root.scale=(1.76/top,)*3 if name=='Atlas' else (1.65/top,)*3
    bpy.context.view_layer.update()
    bpy.ops.object.select_all(action='SELECT')
    bpy.context.view_layer.objects.active=rig
    bpy.context.preferences.filepaths.save_version=0
    bpy.ops.wm.save_as_mainfile(filepath=str(here/(name+'.blend')),compress=True)
    bpy.ops.export_scene.fbx(filepath=str(out/(name+'.fbx')),use_selection=True,
        object_types={'ARMATURE','MESH','EMPTY'},use_armature_deform_only=True,add_leaf_bones=False,bake_anim=False)

for name, gender in [('Atlas',.94),('Iris',.06)]:
    make(name,gender)
