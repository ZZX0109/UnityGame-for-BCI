"""Reimport exported geometry; verify world elbow positions and animated wrist fidelity."""

import bpy
import json
import sys
from pathlib import Path
from mathutils import Vector

src, path = map(Path, sys.argv[sys.argv.index("--") + 1 :])
tr = [json.loads(line) for line in src.read_text().splitlines()]
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.fps = 25
bpy.ops.import_scene.gltf(filepath=str(path))
assert all(
    key in bpy.data.objects
    for key in [
        "Bearing",
        "Elbow axis",
        "Mount",
        "elbow sleeve",
        "shoulder sleeve",
        "R wrist",
    ]
)
positions = []
for i in range(len(tr)):
    scene.frame_set(i)
    wrist = bpy.data.objects["R wrist"].matrix_world.translation
    positions.append(tuple(wrist))
    x, y, z = tr[i]["state"]["wrist"]
    error = (Vector((x, -z, y)) - wrist).length
    print(i, error)
    for part in ["elbow", "wrist"]:
        joint = bpy.data.objects["R " + part].matrix_world.translation
        a, b, c = tr[i]["state"][part]
        assert (Vector((a, -c, b)) - joint).length < 0.001
    assert error < 0.001
assert len(set(positions)) >= 4
print("rig reimport ok")
