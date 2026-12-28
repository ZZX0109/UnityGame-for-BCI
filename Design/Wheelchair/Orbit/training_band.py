"""Blender > export a reversible knitted wrist support for the Orbit seat."""
import bpy,sys
from math import cos,sin,pi
from pathlib import Path
bpy.ops.wm.read_factory_settings(use_empty=True)
mesh=bpy.data.meshes.new('TrainingBand')
obj=bpy.data.objects.new('TrainingBand',mesh)
bpy.context.collection.objects.link(obj)
for name in ['Panel','Trim','Compression']:
    mesh.materials.append(bpy.data.materials.new(name))
# Closed, rounded edge profile. Axial direction becomes Z in the chair frame.
profile=[(-1,.71,0),(-1,.95,0),(-.965,1,0),(-.86,1,2),(-.8,1.01,1),(-.71,1.01,2),(-.68,1,0),(.65,.97,0),(.71,.98,2),(.78,.98,1),(.91,.97,2),(.98,.94,0),(1,.88,0),(1,.66,0)]
verts=[];faces=[];n=64
for j,(z,r,_) in enumerate(profile):
    for i in range(n):
        a=i*2*pi/n
        verts.append((r*cos(a),-z,r*sin(a)))
        v=j*n+i;k=j*n+(i+1)%n
        faces.append((v,k,(k+n)%(len(profile)*n),(v+n)%(len(profile)*n)))
mesh.from_pydata(verts,[],faces);mesh.update()
for f in mesh.polygons:
    f.use_smooth=True;f.material_index=profile[f.index//n][2]
bpy.ops.export_scene.fbx(filepath=str(Path(sys.argv[-1])/'Assets/Neuralife/Wheelchair/Resources/Motion/TrainingBand.fbx'),bake_anim=False,apply_scale_options='FBX_SCALE_UNITS')
