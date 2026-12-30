"""EX02 thumb skin audit. Requires numpy and python-fcl. Distances and coordinate outputs in mm."""
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path
import argparse
import csv
import itertools
import struct
import fcl
import numpy as np


def read(path):
    with path.open("rb") as file:
        magic, frames, digit = struct.unpack("<iii", file.read(12))
        if (magic, frames) != (1702, 201) or digit not in (0, 1, 3):
            raise ValueError("unexpected EX02 patch")
        parts = []
        for _ in range(2):
            n, nf = struct.unpack("<ii", file.read(8))
            if not (3 <= n < 100000 and 1 <= nf < 200000):
                raise ValueError("invalid triangle buffer")
            tri = np.fromfile(file, "<i4", 3 * nf).reshape(nf, 3)
            label = np.fromfile(file, "u1", nf)
            ids = np.fromfile(file, "<i4", n)
            if tri.min() < 0 or tri.max() >= n or not (label == 3).any():
                raise ValueError("invalid topology")
            parts.append((tri, label, ids))
        size = sum(len(p[2]) for p in parts)
        buf = np.fromfile(file, "<f4").reshape(frames, size * 3 + 105)
    if not np.isfinite(buf).all() or not np.array_equal(buf[0], buf[-1]):
        raise ValueError("invalid or open cycle")
    skin = buf[:, :size*3].reshape(frames, size, 3)
    wires = buf[:, size*3:].reshape(frames, 3, 5, 7)
    return parts, skin, wires


def mesh(vertices, triangles):
    model = fcl.BVHModel()
    model.beginModel(len(triangles), len(vertices))
    model.addSubModel(vertices, triangles)
    model.endModel()
    return fcl.CollisionObject(model)


def inspect(a, b):
    contacts = fcl.CollisionResult()
    touched = fcl.collide(a, b, fcl.CollisionRequest(num_max_contacts=1, enable_contact=True), contacts)
    if touched:
        hit = contacts.contacts[0]
        return (0., 1, hit.b1, hit.b2, *hit.pos, *hit.pos)
    res = fcl.DistanceResult()
    d = fcl.distance(a, b, fcl.DistanceRequest(enable_nearest_points=True), res)
    if d < 0 or not np.isfinite(d) or res.b1 < 0 or res.b2 < 0:
        raise ValueError("undefined surface query")
    return (d, 0, res.b1, res.b2, *res.nearest_points[0], *res.nearest_points[1])


def gap(a, b):
    """Minimum finite segment separation minus both radii. Negative means capsule overlap."""
    dot = lambda u, v: np.einsum("...i,...i->...", u, v)
    p, q = a[..., :3], b[..., :3]
    u, v, w = a[..., 3:6] - p, b[..., 3:6] - q, p - q
    aa, ab, bb = dot(u, u), dot(u, v), dot(v, v)
    if not (np.all(aa > 0) and np.all(bb > 0)):
        raise ValueError("degenerate segment")

    def line(r, x, length2):
        delta = r - np.clip(dot(r, x) / length2, 0, 1)[..., None] * x
        return dot(delta, delta)

    ends = np.minimum.reduce([line(w, v, bb), line(w + u, v, bb),
                              line(-w, u, aa), line(v - w, u, aa)])
    det = aa * bb - ab * ab
    keep = det > 1e-14 * aa * bb
    divisor = np.where(keep, det, 1.)
    t = (ab * dot(v, w) - bb * dot(u, w)) / divisor
    s = (aa * dot(v, w) - ab * dot(u, w)) / divisor
    inside = keep & (t >= 0) & (t <= 1) & (s >= 0) & (s <= 1)
    crossing = w + t[..., None] * u - s[..., None] * v
    return np.sqrt(np.minimum(ends, np.where(inside, dot(crossing, crossing), np.inf))) - a[..., 6] - b[..., 6]


def test():
    # Parallel, orthogonal in-plane, skew, shared endpoint, separated collinear.
    a = np.array([0., 0, 0, 2, 0, 0, .2])
    b = np.array([[0., 1, 0, 2, 1, 0, .3], [1., 1, 0, 1, -1, 0, .3],
                  [1., 1, 2, 1, -1, 2, .3], [2., 0, 0, 2, 1, 0, .3], [3., 0, 0, 5, 0, 0, .3]])
    np.testing.assert_allclose(gap(a, b), [.5, -.5, 1.5, -.5, .5])
    np.testing.assert_allclose(gap(a, b), gap(b, a))
    tri = np.array([[0, 1, 2]], dtype=np.int32)
    x = np.array([[0., 0., 0.], [2., 0., 0.], [0., 2., 0.]])
    assert abs(inspect(mesh(x, tri), mesh(x + [0., 0., 2.], tri))[0] - 2) < 1e-12
    assert inspect(mesh(x, tri), mesh(x + [[.1, .1, -1], [0., 0., 1], [0., 0., 1]], tri))[1]


def evaluate(path):
    parts, skin, wires = read(path)
    n = len(parts[0][2])
    seen = {}
    samples = []
    names = (("finger", 1), ("distal", 3))
    for i, buf in enumerate(skin):
        key = buf.tobytes()
        if key not in seen:
            coords = buf.astype(float) * 1000
            pair = []
            for name, cut in names:
                chosen = [tri[label >= cut] for tri, label, ids in parts]
                result = inspect(mesh(coords[:n], chosen[0]), mesh(coords[n:], chosen[1]))
                detail = []
                for k, face in enumerate(result[2:4]):
                    detail.append("/".join(str(v) for v in parts[k][2][chosen[k][face]]))
                pair.append((name, *result[:2], *detail, *result[4:]))
            seen[key] = (i, pair)
        ref, pair = seen[key]
        samples.extend((path.stem, i, ref, *row) for row in pair)
    rails = wires.astype(float) * 1000
    routes = []
    for i, j in itertools.combinations(range(3), 2):
        for s, t in itertools.product(range(5), repeat=2):
            if min(s, t) >= 3:
                continue
            d = gap(rails[:, i, s], rails[:, j, t])
            k = d.argmin()
            labels = ["route", "exit", "end", "guide", "clamp"]
            routes.append([path.stem, i, labels[s], j, labels[t], k, d[k], int((d < 0).sum())])
    return samples, routes


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--jobs", type=int, default=3)
    args = parser.parse_args()
    test()
    files = sorted(args.folder.glob("*.pads"))
    if set(f.stem for f in files) != {f"{s}{z}-{p}" for s in "RL" for z in "SML" for p in range(6, 10)}:
        raise ValueError("incomplete sample matrix")
    with (args.folder / "skin-gaps.csv").open("x", newline="") as f, (args.folder / "wire-gaps.csv").open("x", newline="") as g:
        surface, route = csv.writer(f), csv.writer(g)
        surface.writerow("case,frame,sameAs,region,gapMm,intersection,thumbTriangle,otherTriangle,x1,y1,z1,x2,y2,z2".split(","))
        route.writerow("case,cableA,partA,cableB,partB,worstFrame,minCapsuleGapMm,overlapSamples".split(","))
        with ProcessPoolExecutor(max_workers=args.jobs) as pool:
            for samples, routes in pool.map(evaluate, files):
                surface.writerows(samples)
                route.writerows(routes)
                f.flush()
                g.flush()
    print(len(files), "cycles,", len(files) * 201, "samples")


if __name__ == "__main__":
    main()
