"""Create local-only corrective source and transport test FBX from the Unity display mesh."""
import bpy,sys,struct,numpy as np
from pathlib import Path
art=Path(sys.argv[-1]);out=art/'ShapeKeys';out.mkdir(exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
for side in 'RL':
    for i in range(3):
        raw=(art/'Arm'/f'{side}-fit{i}.bin').read_bytes();n=struct.unpack_from('<i',raw)[0]
        p,delta=np.frombuffer(raw,'<f4',count=6*n,offset=4).reshape(2,n,3)
        tri=np.frombuffer(raw,'<i4',offset=4+24*n).reshape(-1,3)
        obj=bpy.data.objects.new(f'{side}Fit{i}',bpy.data.meshes.new('visual'))
        bpy.context.scene.collection.objects.link(obj)
        obj.data.from_pydata(p.tolist(),[],tri.tolist());obj.data.update()
        obj.shape_key_add(name='Basis');key=obj.shape_key_add(name='B39_Fit_'+str(i))
        # Smooth tapered correction in the local segment, leaving seam vertices pinned.
        key.data.foreach_set('co',np.ascontiguousarray(p+delta,dtype='f').ravel())
        key.value=0
        obj.location=(i*1.8,0,0 if side=='R' else 2)
        bpy.ops.object.select_all(action='DESELECT')
        obj.select_set(True);bpy.context.view_layer.objects.active=obj
        bpy.ops.export_scene.fbx(filepath=str(out/(obj.name+'.fbx')),use_selection=True,use_mesh_modifiers=False,bake_anim=False,add_leaf_bones=False)
        print('SHAPE',obj.name,len(key.data))
bpy.ops.wm.save_as_mainfile(filepath=str(out/'Correctives.blend'))
