"""Reimport Ara references in Blender. Reports interchange losses, not Unity acceptance."""
import bpy
import sys
from pathlib import Path
import hashlib
from collections import Counter
import json

folder = Path(sys.argv[sys.argv.index("--")+1]).resolve()
data = json.loads((folder/"meshes.json").read_text(encoding="utf8"))
report = []
for source in data:
    stem = source['id']
    for path in (folder/(stem+".glb"), folder/"parts"/(stem+".glb"), folder/"fbx"/(stem+".fbx")):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        if path.suffix == ".glb":
            bpy.ops.import_scene.gltf(filepath=str(path),import_pack_images=True)
        else:
            bpy.ops.wm.fbx_import(filepath=str(path),use_anim=False,validate_meshes=True)
        bpy.context.view_layer.update()
        meshes = [o for o in bpy.context.scene.objects if o.type=="MESH" and not o.name.startswith("Icosphere")]
        rigs = [o for o in bpy.context.scene.objects if o.type=="ARMATURE"]
        all_bones = {b.name for o in rigs for b in o.data.bones}
        needed = {side+name for side in ("Left","Right") for name in ("UpLeg","Leg","Foot","ToeBase","Eye")}
        needed.update(("Head","Hips","Jaw"))
        weights = Counter()
        deviations = 0
        shape_keys = set()
        for m in meshes:
            if m.data.shape_keys:
                shape_keys.update(k.name for k in m.data.shape_keys.key_blocks[1:])
            groups = {g.index for g in m.vertex_groups if g.name in all_bones}
            for v in m.data.vertices:
                w = [g.weight for g in v.groups if g.group in groups and g.weight>1.e-7]
                weights[len(w)] += 1
                if abs(sum(w)-1.)>1.e-4:
                    deviations += 1
        faces = sum(sum(len(p.vertices)-2 for p in o.data.polygons) for o in meshes)
        info = dict(path=path.relative_to(folder).as_posix(),
                    sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                    armatures=len(rigs),bones=len(all_bones),missingRequiredBones=sorted(needed-all_bones),
                    meshes=len(meshes),triangles=faces,triangleDifference=faces-source["triangleCount"],
                    weightCountHistogram=dict(weights),weightSumOutsideTolerance=deviations,
                    shapeKeyCount=len(shape_keys),
                    missingShapesByName=sorted(set(source['faceControls'])-shape_keys),
                    materials=len(bpy.data.materials),images=len(bpy.data.images),
                    imageNames=sorted(i.name for i in bpy.data.images))
        print("ARA_REIMPORT",info['path'],info['bones'],info['meshes'],info['triangleDifference'],
              info['weightSumOutsideTolerance'],info['shapeKeyCount'],info['missingRequiredBones'],flush=True)
        report.append(info)
(folder/"reimport.json").write_text(json.dumps({"blender":bpy.app.version_string,
                      "tolerance":.0001,"models":report},indent=2)+"\n",encoding="utf8")
