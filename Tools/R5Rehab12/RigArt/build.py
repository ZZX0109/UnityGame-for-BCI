"""Run with blender -b -t 2 --python-exit-code 1 -P build.py -- OUTPUT_DIR."""

import argparse
import json
from pathlib import Path
import sys

sys.dont_write_bytecode = True
sys.path.insert(0, str(Path(__file__).resolve().parent))
from hands import hand, gripper
from studio import scene_setup, hand_display, save_scene, render

parser = argparse.ArgumentParser()
parser.add_argument("out", type=Path)
parser.add_argument("--quick", action="store_true")
parser.add_argument("--no-render", action="store_true")
parser.add_argument("--only", choices=["hands", "room"])
args = parser.parse_args(sys.argv[sys.argv.index("--") + 1 :])
out = args.out.resolve()
out.mkdir(parents=True, exist_ok=True)


def publish(m):
    m.finish()
    m.export(out / (m.name + ".glb"))
    print("EXPORTED", m.name, len(m.verts), len(m.bones))
    summary = {
        "name": m.name,
        "vertices": len(m.verts),
        "bones": m.bones,
        "proxyRadiusMm": dict(m.proxies),
    }
    (out / (m.name + ".json")).write_text(json.dumps(summary, indent=2) + "\n")
    return m


if args.only != "room":
    # Keep active actions isolated. Blender's multi-rig export may bake a neighbour's rest pose.
    for asset in (hand(-1), hand(1), hand(1, True), gripper()):
        scene_setup()
        publish(asset)
    sc = scene_setup()
    left = hand(-1)
    left.finish()
    left.rig.hide_render = left.mesh.hide_render = True
    left.rig.hide_set(True)
    left.mesh.hide_set(True)
    left.rig.location.x = -0.51
    assets = [hand(1), hand(1, True), gripper()]
    for asset in assets:
        asset.finish()
    hand_display(assets)
    sc.frame_set(4)
    save_scene(out / "Hands.blend")
    if not args.no_render:
        render(out / "Hands.png", args.quick)
        sc = scene_setup()
        poses = []
        for t in (1, 13, 25):
            m = hand(1)
            m.finish()
            sc.frame_set(t)
            m.rig.animation_data_clear()
            poses.append(m)
        hand_display(poses, True)
        render(out / "Flex.png", args.quick)

if args.only != "hands":
    from seated import person, wheelchair
    from room import interior, shelf, desk, mug, layout

    sc = scene_setup()
    pieces = [publish(f()) for f in (person, wheelchair, interior, shelf, desk, mug)]
    layout(*pieces)
    sc.frame_set(6)
    sc.render.resolution_x = 1330
    sc.render.resolution_y = 1120
    sc.cycles.samples = 14
    save_scene(out / "SeatedRoom.blend")
    if not args.no_render:
        render(out / "SeatedRoom.png", args.quick)
