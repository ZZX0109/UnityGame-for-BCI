# Preserve the high-detail control cage, full weights, masks and face controls.
# The posed runtime copy leaves out hidden torso polygons rather than double rendering the skin.
from mathutils import Vector
pieces=[body,shirt,shorts,hair]
for obj in pieces:
    obj.data.name=obj.name
    if obj!=hair:
        sub=obj.modifiers.new('Detail · Catmull Clark','SUBSURF')
        sub.levels=1;sub.render_levels=2 if obj==body else 1
rig.show_in_front=True
scene.unit_settings.system='METRIC'
scene['Source']='CharMorph Vitruvian c252d1fc · CC0 | LL01-H02'
scene['Variant']=sex
scene['Fit parameters']=json.dumps(recipe)
activate(body)
# Pack the PBR maps so each source is independently portable.
for im in bpy.data.images:
    if im.source=='FILE' and im.filepath and (textures/Path(im.filepath).name).is_file():
        im.pack()
        im.filepath='//../../Assets/LL01H02/Textures/'+Path(im.filepath).name
raw_data=body.data
body.data=raw_data.copy()
bm=bmesh.new();bm.from_mesh(body.data)
bmesh.ops.remove_doubles(bm,verts=list(bm.verts),dist=.000005)
bmesh.ops.split_edges(bm,edges=[e for e in bm.edges if len(e.link_faces)>2])
bm.to_mesh(body.data);bm.free()
save('')
body.data=raw_data
for obj in pieces:
    for md in list(obj.modifiers):
        if md.type!='ARMATURE':obj.modifiers.remove(md)
bm=bmesh.new();bm.from_mesh(body.data)
bm.verts.ensure_lookup_table()
hidden_i=set(np.flatnonzero(coverage).tolist())
remove=[f for f in bm.faces if all(v.index in hidden_i for v in f.verts)]
bmesh.ops.delete(bm,geom=remove,context='FACES')
bmesh.ops.remove_doubles(bm,verts=list(bm.verts),dist=.000005)
bmesh.ops.split_edges(bm,edges=[e for e in bm.edges if len(e.link_faces)>2])
bm.to_mesh(body.data);bm.free()
body.vertex_groups.remove(body.vertex_groups.get('UnderCloth'))
for obj in pieces:
    activate(obj)
    bpy.ops.object.vertex_group_limit_total(group_select_mode='ALL',limit=4)
    bpy.ops.object.vertex_group_normalize_all(lock_active=False)
def tris(obj):return sum(len(f.vertices)-2 for f in obj.data.polygons)
def reduced(source,level,goal):
    # Bake a rest copy. Collapse results retain interpolated deform groups and UV islands.
    o=source.copy();o.data=source.data.copy();scene.collection.objects.link(o)
    o.name=source.name.replace('_LOD0','_LOD'+str(level))
    if o.data.shape_keys:o.shape_key_clear()
    o.modifiers.clear()
    dec=o.modifiers.new('Runtime reduction','DECIMATE')
    dec.ratio=min(.99,goal/tris(source))
    dec.use_collapse_triangulate=True
    if source==body:
        keep=o.vertex_groups.new(name='Joint priority')
        arr=array(o)
        centers=[np.array(v.head_local) for v in rig.data.bones if v.name.startswith(('shin.','foot.','toe.'))]
        mask=np.minimum.reduce([np.linalg.norm(arr-c,axis=1) for c in centers])<.095
        keep.add(np.where(mask | ((arr[:,2]>height-.21)&(arr[:,1]<0)))[0].tolist(),.49,'REPLACE')
        dec.vertex_group=keep.name;dec.vertex_group_factor=.52;dec.invert_vertex_group=True
    activate(o);bpy.ops.object.modifier_apply(modifier=dec.name)
    bm=bmesh.new();bm.from_mesh(o.data)
    bmesh.ops.delete(bm,geom=[f for f in bm.faces if f.calc_area()<1e-12],context='FACES')
    bm.to_mesh(o.data);bm.free()
    group=o.vertex_groups.get('Joint priority')
    if group:o.vertex_groups.remove(group)
    bpy.ops.object.vertex_group_limit_total(group_select_mode='ALL',limit=4)
    bpy.ops.object.vertex_group_normalize_all(lock_active=False)
    skin(o)
    if source in [body,shorts,shirt]:corrective(o)
    return o
levels=[pieces]
for lod,budgets in [(1,[30600,3500,2900,6200]),(2,[12900,1600,1300,2300])]:
    levels.append([reduced(o,lod,k) for o,k in zip(pieces,budgets)])
def check(obj):
    bm=bmesh.new();bm.from_mesh(obj.data)
    record=dict(name=obj.name,triangles=tris(obj),vertices=len(bm.verts),boundary=sum(e.is_boundary for e in bm.edges),
                multiFaceEdges=sum(len(e.link_faces)>2 for e in bm.edges),
                degenerate=sum(f.calc_area()<1.e-12 for f in bm.faces),discontiguous=sum(e.is_manifold and not e.is_contiguous for e in bm.edges),
                duplicateFaces=len(bm.faces)-len({tuple(sorted(v.index for v in f.verts)) for f in bm.faces}),
                noWeight=sum(not v.groups for v in obj.data.vertices),maxWeights=max(len(v.groups) for v in obj.data.vertices))
    if obj.data.uv_layers:
        uvv=np.array([l.uv[:] for l in obj.data.uv_layers.active.data])
        record['finiteUvs']=bool(np.isfinite(uvv).all())
    bm.free()
    return record
checks=[check(o) for lvl in levels for o in lvl]
(cache/(sex+'Mesh.json')).write_text(json.dumps(checks,indent=2),encoding='utf8')
print('meshes',[(o.name,tris(o)) for lvl in levels for o in lvl],flush=True)
activate(rig)
for lvl in levels:
    for obj in lvl:obj.select_set(True)
fbx_dir.mkdir(parents=True,exist_ok=True)
bpy.ops.export_scene.fbx(filepath=str(fbx_dir/(sex+'.fbx')),use_selection=True,object_types={'ARMATURE','MESH'},
    axis_forward='-Z',axis_up='Y',use_mesh_modifiers=False,add_leaf_bones=False,bake_anim=False,
    apply_scale_options='FBX_SCALE_UNITS',mesh_smooth_type='FACE',path_mode='STRIP',use_armature_deform_only=True)
print('Export complete',sex)
