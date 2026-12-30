"""Finalize packed texture names and save a front material preview in the editable file."""
import bpy
from mathutils import Vector

def prepare_source():
    for image in bpy.data.images:
        if image.packed_file:
            for file in image.packed_files:file.filepath=image.filepath
    for obj in bpy.context.scene.objects:
        if obj.type=='ARMATURE' and obj.data.library_weak_reference:
            # The source armature was appended locally. Drop even the weak import hint.
            obj.data=obj.data.copy()
    for screen in bpy.data.screens:
        for area in screen.areas:
            if area.type!='VIEW_3D':continue
            view=area.spaces.active
            view.overlay.show_overlays=False
            view.shading.type='MATERIAL'
            view.shading.studio_light='studio.exr'
            view.shading.studiolight_background_alpha=0
            region=view.region_3d
            region.view_distance=2.65
            region.view_location=(0,0,.87)
            region.view_perspective='ORTHO'
            region.view_rotation=Vector((-.31,1,-.06)).to_track_quat('-Z','Y')
    bpy.context.view_layer.update()

if __name__=='__main__':
    import sys
    from pathlib import Path
    args=sys.argv[sys.argv.index('--')+1:]
    path,target=[Path(v).resolve() for v in args]
    if target.exists():raise FileExistsError(target)
    bpy.ops.wm.open_mainfile(filepath=str(path))
    prepare_source()
    bpy.ops.wm.save_as_mainfile(filepath=str(target),compress=True,relative_remap=False)
