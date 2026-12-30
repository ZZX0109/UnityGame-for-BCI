"""Split Ara 0.34's GLB draw groups without resampling any vertex or skin data.

Strictly scoped to our four high-detail recipes. The original GLB binary buffer
is retained unchanged. A piece gets no shape keys only if all morph deltas for
that piece are empty. Python 3.10+, standard library only.
"""
import copy
import hashlib
import json
from pathlib import Path
import struct
import sys


def category(name):
    if name in {"Eyes", "Eyebrows", "Eyelashes", "Hair", "Teeth", "Tongue"}:
        return name
    if name in {"Skin", "Skin details", "Mouth"}:
        return "Body"
    if name.startswith("Loose shorts"):
        return "Shorts"
    if name.startswith(("Tank top", "Oversized tee", "Tee rib")):
        return "Top"
    raise ValueError(f"Unknown material {name!r}")


def split(source, destination):
    data = source.read_bytes()
    magic, version, size, meta_len, chunk = struct.unpack_from("<4sIII4s", data)
    assert (magic, version, size, chunk) == (b"glTF", 2, len(data), b"JSON")
    doc = json.loads(data[20:20+meta_len])
    assert not doc.get("animations") and len(doc["meshes"]) == len(doc["skins"]) == 1
    bin_chunk = data[20+meta_len:]
    assert bin_chunk[4:8] == b"BIN\0"
    binary = memoryview(bin_chunk)[8:]

    def read(index):
        view = doc["bufferViews"][index]
        assert view.get("buffer", 0) == 0 and "byteStride" not in view
        offset = view.get("byteOffset", 0)
        return binary[offset:offset+view["byteLength"]]

    def indexes(obj):
        fmt = {5121: "B", 5123: "H", 5125: "I"}[obj["componentType"]]
        assert obj.get("byteOffset", 0) == 0
        return read(obj["bufferView"]).cast(fmt)

    mesh, = doc["meshes"]
    node_id, = [i for i,x in enumerate(doc["nodes"]) if x.get("mesh") == 0]
    assert node_id in doc["scenes"][doc["scene"]]["nodes"]
    node = doc["nodes"][node_id]
    assert set(node) == {"name", "mesh", "skin"}
    primitives, verts, morph_changed = {}, {}, set()
    basis = mesh["primitives"][0]
    for target in basis["targets"]:
        assert set(target) == {"POSITION"}
        a = doc["accessors"][target["POSITION"]]
        assert "bufferView" not in a and "sparse" in a
        morph_changed.update(indexes(a["sparse"]["indices"]))
    for prim in mesh["primitives"]:
        assert prim["attributes"] == basis["attributes"] and prim["targets"] == basis["targets"]
        group = category(doc["materials"][prim["material"]]["name"])
        vertices = indexes(doc["accessors"][prim["indices"]])
        assert len(vertices) == doc["accessors"][prim["indices"]]["count"]
        verts.setdefault(group, set()).update(vertices)
        primitives.setdefault(group, []).append(copy.deepcopy(prim))
    assert set(primitives) == {"Body","Hair","Teeth","Tongue","Eyes","Eyelashes","Eyebrows","Shorts","Top"}
    assert not (verts["Top"] & verts["Body"] or verts["Shorts"] & verts["Body"])
    assert not (verts["Hair"] & verts["Body"] or verts["Shorts"] & verts["Top"])
    doc["meshes"] = []
    items = {}
    for i,(group, pieces) in enumerate(primitives.items()):
        name = f"{source.stem}_{group}"
        m = {**mesh, "name":name, "primitives":pieces}
        if not verts[group].intersection(morph_changed):
            for p in pieces:
                del p["targets"]
            m.pop("weights", None)
            m.pop("extras", None)
        doc["meshes"].append(m)
        info = {"name": name, "mesh": i, "skin": node["skin"]}
        if i == 0:
            doc["nodes"][node_id] = info
        else:
            doc["scenes"][doc["scene"]]["nodes"].append(len(doc["nodes"]))
            doc["nodes"].append(info)
        items[group] = dict(vertices=len(verts[group]),
                            triangles=sum(doc["accessors"][p["indices"]]["count"]//3 for p in pieces),
                            morphs=len(m.get("weights",[])),
                            materials=[doc["materials"][p["material"]]["name"] for p in pieces])
    j = json.dumps(doc, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    j += b" " * (-len(j) % 4)
    result = struct.pack("<4sIII4s", magic, version, 20+len(j)+len(bin_chunk),len(j),chunk) + j + bin_chunk
    destination.write_bytes(result)
    return dict(id=source.stem, originalSHA256=hashlib.sha256(data).hexdigest(),
                splitSHA256=hashlib.sha256(result).hexdigest(),
                binaryBufferSHA256=hashlib.sha256(bin_chunk).hexdigest(),
                joints=len(doc["skins"][0]["joints"]),
                faceControls=mesh['extras']['targetNames'],
                embeddedTextures=[d['name'] for d in doc["images"]],
                triangleCount=sum(d["triangles"] for d in items.values()),
                items=items)


if __name__ == "__main__":
    src = Path(sys.argv[1])
    dst = src/"parts"
    dst.mkdir(parents=True, exist_ok=True)
    summary = [split(src / (n + ".glb"),dst / (n + ".glb")) for n in ("Ara_F1","Ara_M1","Ara_F2","Ara_M2")]
    (src / "meshes.json").write_text(json.dumps(summary, indent=2)+"\n",encoding="utf-8")
    for d in summary:
        print(d['id'], d['triangleCount'], {n:info['morphs'] for n,info in d['items'].items()})
