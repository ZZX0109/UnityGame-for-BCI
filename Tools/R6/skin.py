"""Private Elena diagnostics from the local repository. Do not commit the viewer or vertex data."""

from pathlib import Path
import struct
import json
import sys
from functools import lru_cache
import numpy as np
from scipy.spatial.transform import Rotation
from trial import ROOT, dump


@lru_cache
def read_skin():
    b = (ROOT / "Assets/VirtualHand/Models/ElenaFF/ElenaHand_R.glb").read_bytes()
    magic, ver, total, n, tag = struct.unpack_from("<4sIII4s", b)
    if magic != b"glTF" or ver != 2 or len(b) != total or tag != b"JSON":
        raise ValueError("GLB")
    d = json.loads(b[20 : 20 + n])
    binary = 28 + n

    def read(i):
        a = d["accessors"][i]
        v = d["bufferViews"][a["bufferView"]]
        kind = {5126: "<f4", 5123: "<u2"}[a["componentType"]]
        count = {"VEC3": 3, "VEC4": 4, "MAT4": 16}[a["type"]]
        dt = np.dtype(kind)
        return np.ndarray(
            (a["count"], count),
            dtype=dt,
            buffer=b,
            offset=binary + v.get("byteOffset", 0) + a.get("byteOffset", 0),
            strides=(v.get("byteStride", dt.itemsize * count), dt.itemsize),
        )

    attr = d["meshes"][0]["primitives"][0]["attributes"]
    pos = read(attr["POSITION"])
    weights = read(attr["WEIGHTS_0"])
    indices = read(attr["JOINTS_0"])
    ibm = (
        read(d["skins"][0]["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1)
    )
    bind = np.linalg.inv(ibm)
    names = [d["nodes"][i].get("name", "") for i in d["skins"][0]["joints"]]
    if not np.allclose(weights.sum(1), 1, atol=1e-5):
        raise ValueError("weights")
    return pos, weights, indices, bind, ibm, names


def deform(flex=0.0, twist=0.0, scale=1.0, cross=False, fist=False):
    pos, w, ids, bind, inverse, names = read_skin()
    pulse = names.index("pulse.R_01")
    hand = names.index("hand.R_02")
    root = bind[pulse, :3, 3].astype(float)
    pivot = bind[hand, :3, 3].astype(float)
    axis = pivot - root
    axis /= np.linalg.norm(axis)
    normal = np.cross(axis, [1.0, 0, 0])
    normal /= np.linalg.norm(normal)
    spin = Rotation.from_rotvec(axis * np.deg2rad(twist)).as_matrix()
    bend = Rotation.from_rotvec(normal * np.deg2rad(flex)).as_matrix()
    target = bind.astype(float).copy()
    for j in range(1, len(target)):
        trans = np.eye(4)
        trans[:3, :3] = spin @ (bend if j != pulse else np.eye(3)) * scale
        trans[:3, 3] = pivot - trans[:3, :3] @ pivot
        if fist and j != pulse and j != hand:
            # Synthetic shared finger curl about metacarpal plane.
            curl = Rotation.from_rotvec(normal * 0.9).as_matrix()
            origin = pivot + 0.45 * (pivot - root)
            trans[:3, 3] += trans[:3, :3] @ (origin - curl @ origin)
            trans[:3, :3] = trans[:3, :3] @ curl
        target[j] = trans @ bind[j]
    x = np.c_[pos, np.ones(len(pos))]
    transforms = target @ inverse
    skinned = np.einsum("ij,ijab,ib->ia", w, transforms[ids], x)[:, :3]
    basis = np.stack([np.cross(normal, axis), axis, normal])
    if cross:
        basis = Rotation.from_euler("z", 38, degrees=True).as_matrix() @ basis
    pts = (skinned - pivot) @ basis.T
    bind_pts = (bind[:, :3, 3] - pivot) @ basis.T
    joints = (target[:, :3, 3] - pivot) @ basis.T
    mask = (abs((pos - pivot) @ axis) < 0.07) & (
        np.sum(w * (ids == pulse), axis=1) > 0.01
    )
    if not mask.any():
        raise ValueError("no cuff vertices")
    return dict(
        x=pts,
        bind=bind_pts,
        joints=joints,
        region=mask,
        p95=float(np.percentile(np.linalg.norm(skinned[mask] - pivot, axis=1), 95)),
        delta=float(np.max(abs(skinned - pos))),
    )


def build(out):
    path = Path(out).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("export outside repository")
    data = {}
    stats = []
    for label, flex, twist, cross in [
        ("中立", 0, 0, False),
        ("屈", 40, 0, False),
        ("伸", -40, 0, False),
        ("旋前", 0, 80, False),
        ("旋后", 0, -80, False),
        ("交叉", 0, 0, True),
    ]:
        data[label] = []
        for duplicate in (False, True):
            d = deform(flex, twist, 1.25 if duplicate else 1.0, cross)
            stats.append(
                dict(
                    pose=label,
                    extra_scale=duplicate,
                    p95_model=d["p95"],
                    wrist_vertices=int(sum(d["region"])),
                    max_delta=d["delta"],
                )
            )
            data[label].append(
                dict(
                    x=d["x"][::4].round(4).tolist(),
                    bind=d["bind"].round(4).tolist(),
                    bones=d["joints"].round(4).tolist(),
                    radius=d["p95"],
                )
            )
    path.write_text(
        Path(__file__)
        .with_name("skin.html")
        .read_text(encoding="utf8")
        .replace("PAYLOAD", json.dumps(data, ensure_ascii=False)),
        encoding="utf8",
    )
    dump(path.with_suffix(".json"), stats)


if __name__ == "__main__":
    build(sys.argv[1])
