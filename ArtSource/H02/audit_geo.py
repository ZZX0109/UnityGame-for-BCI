"""Read-only Blender source and Unity LOD0 triangle diagnostics for LL01-H02.

blender -b --factory-startup --disable-autoexec --python-exit-code 1 \
  -P ArtSource/H02/audit_geo.py -- --source <blend-folder> --out <new-output>
The optional --surface directory holds H02Build.ExportSurface samples. Both
inputs can also be checked separately. No pose is synthesized by this program.
Use --sightlines to screen selected baked poses for exposed crossing midpoints.
"""
import argparse
import csv
from collections import Counter
from hashlib import sha256
import json
from pathlib import Path
import struct
import sys
import time

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree
import numpy as np


PARTS = ("Body", "Shirt", "Shorts", "Hair")
ROLES = ("Female", "Male")
TRIALS = ("stand", "sit", "sitToStand", "singleLift", "hipFlexExtend",
          "hipAbductAdduct", "hipRotate", "kneeFlexExtend", "ankleFlexExtend",
          "ankleInvertEvert", "squat", "walk", "cross", "limits")
FRAMES = (0, 15, 30, 45, 60)
CHECKS = (
    ("Body", "Body"), ("Body", "Shirt"), ("Body", "Shorts"), ("Body", "Hair"),
    ("Shirt", "Shirt"), ("Shorts", "Shorts"), ("Shirt", "Shorts"),
    ("Shirt", "Hair"), ("Shorts", "Hair"),
)
# Intersections must cross both triangle interiors. Coincident surfaces, mere
# tangencies and intersections along a shared edge are intentionally excluded.
PLANE_EPS = 1e-6
SEGMENT_EPS = 1e-5
SIGHT_EPS = 5e-5
SIGHT_FRAMES = {("stand", 0), ("squat", 30), ("kneeFlexExtend", 30),
                ("hipAbductAdduct", 30), ("cross", 15), ("sit", 0)}


def array(elements, field, n, dtype=np.float32):
    data = np.empty((len(elements), n), dtype=dtype)
    elements.foreach_get(field, data.ravel())
    return data


def transformed(mesh, matrix):
    points = array(mesh.vertices, "co", 3).astype(np.float64)
    affine = np.asarray(matrix)
    return points @ affine[:3, :3].T + affine[:3, 3]


def triangles(mesh):
    mesh.calc_loop_triangles()
    return array(mesh.loop_triangles, "vertices", 3, np.int32)


def topology(mesh, role, part, scope):
    """Audit original polygons, normal winding and actual UV discontinuities."""
    bm = bmesh.new()
    try:
        bm.from_mesh(mesh)
        bm.verts.index_update()
        bm.normal_update()
        polygons = [tuple(sorted(v.index for v in face.verts)) for face in bm.faces]
        open_edges = sum(e.is_boundary for e in bm.edges)
        wires = [e for e in bm.edges if e.is_wire]
        wire_z = [round(1000*v.co.z, 2) for e in wires for v in e.verts]
        multiple = sum(len(e.link_faces) > 2 for e in bm.edges)
        uv = bm.loops.layers.uv.active
        splits = 0
        collapsed_uv = Counter()
        if uv is not None:
            for e in bm.edges:
                if not e.is_manifold:
                    continue
                a, b = e.link_loops
                def corner(loop, vertex):
                    if loop.vert != vertex:
                        loop = loop.link_loop_next
                    return loop[uv].uv
                if any((corner(a, v) - corner(b, v)).length > 1e-6 for v in e.verts):
                    splits += 1
            for f in bm.faces:
                poly = [loop[uv].uv for loop in f.loops]
                area2 = sum(x.x * y.y - y.x * x.y for x, y in zip(poly, poly[1:] + poly[:1]))
                if abs(area2) <= 2e-12:
                    collapsed_uv[f.material_index] += 1
        uv_finite = bool(uv is not None and np.isfinite(array(mesh.uv_layers.active.data, "uv", 2)).all())
        degenerate = [f for f in bm.faces if f.calc_area() < 1e-12]
        degenerate_materials = Counter(f.material_index for f in degenerate)
        degenerate_z = [round(1000*f.calc_center_median().z, 2) for f in degenerate]
        return {
            "role": role, "part": part, "scope": scope, "vertices": len(bm.verts),
            "faces": len(bm.faces), "triangles": len(triangles(mesh)),
            "boundaryEdges": open_edges, "wireEdges": len(wires), "overTwoFaces": multiple,
            "nonManifoldEdges": sum(not e.is_manifold for e in bm.edges),
            "looseVertices": sum(not v.link_faces for v in bm.verts),
            "inconsistentWindingEdges": sum(e.is_manifold and not e.is_contiguous for e in bm.edges),
            "duplicateIndexFaces": len(polygons) - len(set(polygons)),
            "degenerateFaces": len(degenerate),
            "invalidNormals": sum(not np.isfinite(f.normal.length) or f.normal.length < .5 for f in bm.faces),
            "uvFinite": uv_finite, "uvSplitEdges": splits, "seamFlags": sum(e.seam for e in bm.edges),
            "collapsedUVFaces": sum(collapsed_uv.values()),
            "degenerateByMaterialIndex": json.dumps(degenerate_materials, sort_keys=True),
            "degenerateLocalZ_mm": json.dumps([min(degenerate_z), max(degenerate_z)] if degenerate_z else []),
            "collapsedUVByMaterialIndex": json.dumps(collapsed_uv, sort_keys=True),
            "wireLocalZ_mm": json.dumps([min(wire_z), max(wire_z)] if wire_z else []),
        }
    finally:
        bm.free()


class Surface:
    def __init__(self, vertices, faces, standing=None):
        if not len(vertices) or not len(faces) or not np.isfinite(vertices).all():
            raise ValueError("Empty or non-finite geometry")
        if faces.min() < 0 or faces.max() >= len(vertices):
            raise ValueError("Triangle index out of range")
        if standing is not None and (len(standing.vertices) != len(vertices)
                                     or not np.array_equal(standing.faces, faces)):
            raise ValueError("Topology or vertex order changed between sampled poses")
        self.vertices = vertices
        self.faces = faces
        self.bvh = BVHTree.FromPolygons(vertices.tolist(), faces.tolist(), all_triangles=True)
        if standing is None:
            # Keep the original positions and triangles. Only the adjacency filter
            # welds IDs to avoid calling a split UV/normal seam a self-collision.
            _, ids = np.unique(np.rint(vertices * 1e6).astype(np.int64), axis=0, return_inverse=True)
            self.adj = ids.ravel()[faces]
            self.centers = vertices[faces].mean(axis=1)
        else:
            self.adj = standing.adj
            self.centers = standing.centers


def unit(v):
    return v / np.maximum(np.linalg.norm(v, axis=1)[:, None], 1e-20)


def dot(a, b):
    return np.einsum("...k,...k->...", a, b)


def normal(points):
    return unit(np.cross(points[:, 1]-points[:, 0], points[:, 2]-points[:, 0]))


def cut_line(tris, distances, axis):
    """Endpoints of a plane section, projected onto the common line."""
    next_d = np.roll(distances, -1, axis=1)
    valid = (distances * next_d <= 0) & (np.abs(distances-next_d) > 1e-14)
    param = np.divide(distances, distances-next_d, out=np.zeros_like(distances), where=valid)
    points = tris + param[:, :, None] * (np.roll(tris, -1, axis=1)-tris)
    projected = dot(points, axis[:, None, :])
    lo = np.where(valid, projected, np.inf).min(axis=1)
    hi = np.where(valid, projected, -np.inf).max(axis=1)
    return lo, hi


def intersect(a, b, midpoints=False):
    raw = np.asarray(a.bvh.overlap(b.bvh), dtype=np.int32).reshape(-1, 2)
    if a is b and len(raw):
        raw = raw[raw[:, 0] < raw[:, 1]]
        x, y = a.adj[raw[:, 0]], a.adj[raw[:, 1]]
        raw = raw[~(x[:, :, None] == y[:, None, :]).any(axis=(1, 2))]
    if not len(raw):
        return raw, np.zeros(0), None
    ta = a.vertices[a.faces[raw[:, 0]]]
    tb = b.vertices[b.faces[raw[:, 1]]]
    na, nb = normal(ta), normal(tb)
    da = dot(ta - tb[:, 0:1], nb[:, None, :])
    db = dot(tb - ta[:, 0:1], na[:, None, :])
    valid = ((da.min(axis=1) < -PLANE_EPS) & (da.max(axis=1) > PLANE_EPS)
             & (db.min(axis=1) < -PLANE_EPS) & (db.max(axis=1) > PLANE_EPS))
    if not valid.any():
        return raw[:0], np.zeros(0), None
    axis = unit(np.cross(na[valid], nb[valid]))
    a0, a1 = cut_line(ta[valid], da[valid], axis)
    b0, b1 = cut_line(tb[valid], db[valid], axis)
    low, high = np.maximum(a0, b0), np.minimum(a1, b1)
    length = high - low
    keep = length > SEGMENT_EPS
    points = None
    if midpoints and keep.any():
        # From one point on A, slide in A's plane perpendicular to the common
        # line until we also lie in B, then move along the line to its midpoint.
        along = axis[keep]
        base = ta[valid][keep, 0]
        across = np.cross(along, na[valid][keep])
        offset = -da[valid][keep, 0] / dot(across, nb[valid][keep])
        middle = .5*(low[keep]+high[keep])
        points = base + across*offset[:, None] + along*(middle-dot(along, base))[:, None]
        if not np.isfinite(points).all():
            raise ValueError("Invalid crossing midpoint")
    return raw[valid][keep], length[keep] * 1000, points


def opaque_tree(parts):
    """Two-sided geometric proxy for skin and garments. Hair card alpha is unknown."""
    n = 0
    verts, faces = [], []
    for part in parts:
        verts.append(part.vertices)
        faces.append(part.faces+n)
        n += len(part.vertices)
    return BVHTree.FromPolygons(np.vstack(verts).tolist(), np.vstack(faces).tolist(), all_triangles=True)


def sightlines(tree, points):
    # Orthographic rays from a plane 3 m away. Count a direction only if the
    # first hit lies on the crossing to within 50 micrometres along the ray.
    vecs = [Vector((np.sin(a), 0., np.cos(a))) for a in np.arange(8)*np.pi/4]
    hits = np.zeros((0 if points is None else len(points), 8), dtype=bool)
    for k, ray in enumerate(vecs):
        origin_offset = ray*3.
        back = -ray
        for i, p in enumerate(() if points is None else points):
            d = tree.ray_cast(Vector(p)+origin_offset, back, 3.+SIGHT_EPS)[3]
            hits[i, k] = d is not None and abs(d-3.) <= SIGHT_EPS
    return hits


def selftest():
    def one(vertices):
        return Surface(np.array(vertices, dtype=np.float64), np.array([[0, 1, 2]], dtype=np.int32))
    x = one([(0, 0, 0), (2, 0, 0), (0, 2, 0)])
    y = one([(.5, 0, -1), (.5, 0, 1), (.5, 2, 1)])
    z = one([(.5, 0, 0), (.5, 0, 1), (.5, 2, 1)])
    hit, lengths, points = intersect(x, y, True)
    if len(hit) != 1 or abs(lengths[0]-1000) > .001 or len(intersect(x, z)[0]):
        raise RuntimeError("BVH crossing or tangent control failed")
    blocker = one([(0, 0, .7), (2, 0, .7), (0, 2, .7)])
    if (not np.allclose(points, [[.5, .5, 0.]])
            or not sightlines(opaque_tree([x]), points)[0, 0]
            or sightlines(opaque_tree([x, blocker]), points)[0, 0]):
        raise RuntimeError("Midpoint or occlusion control failed")
    merged = Surface(np.vstack([x.vertices, y.vertices]), np.array([[0, 1, 2], [3, 4, 5]]))
    if len(intersect(merged, merged)[0]) != 1:
        raise RuntimeError("Self-intersection positive control failed")


def zone(h):
    # Vertical bands in calibrated rest pose. A band is a locator, not a
    # diagnostic segmentation. Fingers may share a band with the pelvis.
    cuts = (.14, .37, .65, .84)
    return ("foot_band", "lower_leg_band", "hip_thigh_band", "torso_arm_band",
            "head_neck_band")[sum(h >= v for v in cuts)]


def audit_frame(parts, role, scope, trial, frame, stream, hair_self=False, sight_rows=None):
    body = parts["Body"]
    vertical = 1 if scope == "unity-lod0" else 2
    height = float(body.centers[:, vertical].max())
    screen = (sight_rows is not None and (trial, frame) in SIGHT_FRAMES and scope == "unity-lod0")
    tree = opaque_tree([body, parts["Shirt"], parts["Shorts"]]) if screen else None
    for p, q in CHECKS + ((("Hair", "Hair"),) if hair_self else ()):
        a, b = parts[p], parts[q]
        probe = screen and "Hair" not in (p, q)
        pairs, lens, points = intersect(a, b, probe)
        if probe:
            hits = sightlines(tree, points)
            exposed = hits.any(axis=1)
            if exposed.any():
                ia, ib = pairs[np.where(exposed, lens, -1).argmax()]
                ref_a, ref_b = [json.dumps(np.round(1000*c, 2).tolist()) for c in (a.centers[ia], b.centers[ib])]
            else:
                ref_a = ref_b = ""
            sight_rows.append(dict(role=role, trial=trial, frame=frame, partA=p, partB=q, pairs=len(pairs),
                                   anySightline=int(exposed.sum()), byAzimuth=json.dumps(hits.sum(axis=0).tolist()),
                                   centroidA_rest_mm=ref_a, centroidB_rest_mm=ref_b))
        bands = Counter()
        for i, j in pairs:
            bands[zone(a.centers[i, vertical]/height) + "+" + zone(b.centers[j, vertical]/height)] += 1
        if len(pairs):
            u, v = pairs[lens.argmax()]
            top = bands.most_common(1)[0][0]
            rest_a, rest_b, current_a = [json.dumps(np.round(1000*c, 2).tolist())
                                          for c in (a.centers[u], b.centers[v],
                                                    a.vertices[a.faces[u]].mean(axis=0))]
        else:
            top = u = v = ""
            rest_a = rest_b = current_a = ""
        row = dict(role=role, scope=scope, trial=trial, frame=frame, partA=p, partB=q,
                   pairs=len(pairs), segmentTotal_mm=round(float(lens.sum()), 4),
                   maxSegment_mm=round(float(lens.max(initial=0)), 4),
                   longestTriA=u, longestTriB=v, dominantRestBand=top, byRestBand=json.dumps(bands, sort_keys=True),
                   centroidA_rest_mm=rest_a, centroidB_rest_mm=rest_b, centroidA_current_mm=current_a)
        stream.writerow(row)


def inspect_blend(folder, role, out, stream, stats, digests):
    path = folder / (role + ".blend")
    digests[path.name] = sha256(path.read_bytes()).hexdigest()
    bpy.ops.wm.open_mainfile(filepath=str(path.resolve()), load_ui=False, use_scripts=False)
    objects = {part: bpy.data.objects[part+"_LOD0"] for part in PARTS}
    raw = {}
    for part, obj in objects.items():
        for mod in obj.modifiers:
            if mod.type == "SUBSURF":
                mod.show_viewport = False
        if obj.find_armature():
            obj.find_armature().data.pose_position = "REST"
        stats.append(topology(obj.data, role, part, "source-cage"))
        raw[part] = Surface(transformed(obj.data, obj.matrix_world), triangles(obj.data))
    audit_frame(raw, role, "source-cage", "bind", 0, stream, hair_self=True)
    bpy.context.view_layer.update()
    deps = bpy.context.evaluated_depsgraph_get()
    visible = {}
    for part, obj in objects.items():
        evaluated = obj.evaluated_get(deps)
        mesh = evaluated.to_mesh()
        try:
            stats.append(topology(mesh, role, part, "source-mask"))
            visible[part] = Surface(transformed(mesh, evaluated.matrix_world), triangles(mesh))
        finally:
            evaluated.to_mesh_clear()
    audit_frame(visible, role, "source-mask", "bind", 0, stream, hair_self=True)


def read_surface(path, reference, digests):
    content = path.read_bytes()
    digests[path.name] = sha256(content).hexdigest()
    n, m = struct.unpack_from("<ii", content)
    if n < 3 or m <= 0 or len(content) != 8+12*(n+m):
        raise ValueError("Invalid Unity sample "+str(path))
    points = np.frombuffer(content, "<f4", 3*n, 8).reshape(n, 3).astype(np.float64)
    faces = np.frombuffer(content, "<i4", 3*m, 8+12*n).reshape(m, 3)
    return Surface(points, faces, reference)


COLUMNS = ["role", "scope", "trial", "frame", "partA", "partB", "pairs", "segmentTotal_mm",
           "maxSegment_mm", "longestTriA", "longestTriB", "dominantRestBand", "byRestBand",
           "centroidA_rest_mm", "centroidB_rest_mm", "centroidA_current_mm"]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path)
    parser.add_argument("--surface", type=Path)
    parser.add_argument("--sightlines", action="store_true")
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args(sys.argv[sys.argv.index("--")+1:])
    if not args.source and not args.surface:
        parser.error("Provide --source and/or --surface")
    if args.sightlines and not args.surface:
        parser.error("--sightlines requires --surface")
    selftest()
    out = args.out.resolve()
    out.mkdir(parents=True, exist_ok=False)
    start = time.monotonic()
    stats, digests = [], {}
    sight_rows = [] if args.sightlines else None
    with (out / "intersections.csv").open("x", newline="", encoding="utf-8") as report:
        stream = csv.DictWriter(report, fieldnames=COLUMNS)
        stream.writeheader()
        if args.source:
            for role in ROLES:
                inspect_blend(args.source, role, out, stream, stats, digests)
                print("Source", role, round(time.monotonic()-start, 2), flush=True)
                report.flush()
            with (out / "topology.csv").open("x", newline="", encoding="utf-8") as f:
                writer = csv.DictWriter(f, fieldnames=list(stats[0]))
                writer.writeheader()
                writer.writerows(stats)
        if args.surface:
            for role in ROLES:
                rest = {}
                for motion, trial in enumerate(TRIALS):
                    for frame in FRAMES:
                        parts = {part: read_surface(
                            args.surface/f"{role}.{motion}.{frame}.{part}.bin", rest.get(part), digests
                        ) for part in PARTS}
                        if not rest:
                            rest = parts
                        audit_frame(parts, role, "unity-lod0", trial, frame, stream,
                                    hair_self=(motion == 0 and frame == 0), sight_rows=sight_rows)
                    print("Unity", role, trial, round(time.monotonic()-start, 2), flush=True)
                    report.flush()
    with (out / "intersections.csv").open(encoding="utf8") as f:
        rows = list(csv.DictReader(f))
    summary = []
    for scope in sorted(set(r["scope"] for r in rows)):
        for role in ROLES:
            for p, q in CHECKS + (("Hair", "Hair"),):
                data = [r for r in rows if (r["scope"], r["role"], r["partA"], r["partB"]) == (scope, role, p, q)]
                if not data:
                    continue
                worst = max(data, key=lambda r: float(r["segmentTotal_mm"]))
                summary.append(dict(scope=scope, role=role, partA=p, partB=q, sampled=len(data),
                                    framesWithCrossings=sum(int(r["pairs"]) > 0 for r in data),
                                    maxPairs=max(int(r["pairs"]) for r in data),
                                    peakTrace_mm=worst["segmentTotal_mm"], peakTrial=worst["trial"],
                                    peakFrame=worst["frame"], peakBand=worst["dominantRestBand"]))
    with (out / "summary.csv").open("x", newline="", encoding="utf8") as f:
        writer = csv.DictWriter(f, fieldnames=list(summary[0]))
        writer.writeheader()
        writer.writerows(summary)
    if sight_rows:
        with (out / "sightlines.csv").open("x", newline="", encoding="utf8") as f:
            writer = csv.DictWriter(f, fieldnames=list(sight_rows[0]))
            writer.writeheader()
            writer.writerows(sight_rows)
    manifest = dict(blender=bpy.app.version_string, planeTolerance_m=PLANE_EPS, segmentTolerance_m=SEGMENT_EPS,
                    sourceMode="rest cage and visible mask, subdivision disabled",
                    unityMode="baked LOD0, left side of asymmetric actions, frames 0/15/30/45/60",
                    centroids="triangles of longest segment, world XYZ in mm, Blender Z up, Unity Y up",
                    exclusions=["shared vertices on self-tests", "tangent or coplanar triangles",
                                "hair-to-hair after standing sample"],
                    metric="summed crossing line lengths, not penetration depth, volume, visibility or clinical quality",
                    sha256=digests, seconds=round(time.monotonic()-start, 3))
    if sight_rows:
        manifest["sightlines"] = dict(
            scope="Unity selected poses, 8 level orthographic views from +Z toward +X at 45 degree intervals",
            metric="crossing segment midpoints that are the first hit from one or more views",
            exclusions="hair and alpha ignored, skin and clothing two-sided, no rasterization, no perceptual threshold",
            tolerance_m=SIGHT_EPS,
            caveat="A hit is a review cue only. Zero hits cannot rule out visible intersections.")
    (out / "inputs.json").write_text(json.dumps(manifest, indent=2)+"\n", encoding="utf8")
    print("Done", len(rows), "rows", out, flush=True)


if __name__ == "__main__":
    main()
