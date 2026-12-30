"""Create local-only corrective source and transport test FBX from the Unity display mesh."""
import bpy,sys,struct,numpy as np
from pathlib import Path
art=Path(sys.argv[-1]);out=art/'ShapeKeys';out.mkdir(exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
for side in 'RL':
    for i in range(3):
        raw=(art/'Socket'/f'{side}-fit{i}.bin').read_bytes();n=struct.unpack_from('<i',raw)[0]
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

# Pass the actual FBX through the importer before packing the sparse shape keys.
with (out/'H39Fit.bytes').open('wb') as file:
    file.write(struct.pack('<i',3903))
    for side in 'RL':
        for i in range(3):
            bpy.ops.wm.read_factory_settings(use_empty=True)
            bpy.ops.import_scene.fbx(filepath=str(out/f'{side}Fit{i}.fbx'))
            mesh=next(x.data for x in bpy.context.scene.objects if x.type=='MESH')
            base,key=mesh.shape_keys.key_blocks
            raw=(art/'Socket'/f'{side}-fit{i}.bin').read_bytes();n=struct.unpack_from('<i',raw)[0]
            p,delta=np.frombuffer(raw,'<f4',count=6*n,offset=4).reshape(2,n,3)
            a=np.zeros(3*n,dtype='f');b=a.copy()
            base.data.foreach_get('co',a);key.data.foreach_get('co',b)
            result=(b-a).reshape(n,3)
            error=float(np.max(abs(result-delta)))
            print('ROUNDTRIP',side,i,n,error)
            assert error<1e-5 and np.allclose(a.reshape(n,3),p,atol=1e-5)
            use=np.flatnonzero(np.max(abs(result),axis=1)>1e-7)
            file.write(struct.pack('<ii',n,len(use)))
            file.write(p[::137].tobytes())
            for j in use:file.write(struct.pack('<i3f',j,*result[j]))
