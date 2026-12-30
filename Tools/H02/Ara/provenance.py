"""Verify the local candidate bundle and trace each linked texture and mesh.
Usage: python provenance.py <Ara evidence folder> <.../cache/eb83ce99dc8f>
The first argument contains meshes.json and reimport.json.
"""
from pathlib import Path
import hashlib
import json
import struct
import sys

COMMIT = "860062a710b096785cf5077000e9c61dfe62ff05"
TOOL = "https://github.com/olatunde85/3d-gen/blob/" + COMMIT + "/LICENSE"
DATA = "https://github.com/olatunde85/3d-gen/releases/download/cli-data/ara3d-data-eb83ce99dc8f.zip"
TOOL_NOTICE = "eb7c553424755856c7003c126019fe05bb3647e8d09e4b53cadff40edfe5739b"
DATA_NOTICE = "be48c8a008d5e7c4e7d6a4a8c8155cbf65c417af4dc02c89014640bb1e975dc1"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def file_sha(path):
    return sha(path.read_bytes())


def read(obj):
    return json.loads(obj.read_text(encoding="utf-8"))


def inventory(folder, cache):
    assert file_sha(folder/"Data-License.txt") == file_sha(cache/"LICENSE.txt") == DATA_NOTICE
    assert file_sha(folder/"Generator-License.txt") == TOOL_NOTICE
    model_stats = {m["path"]: m for m in read(folder/"reimport.json")["models"]}
    entries = []
    for mesh in read(folder/"meshes.json"):
        name = mesh["id"]
        recipe = folder/"recipes"/(name+".json")
        prec = read(recipe)["params"]
        assert prec["name"] == name and not prec["animations"]
        data = (folder/(name+".glb")).read_bytes()
        size = struct.unpack_from("<I", data, 12)[0]
        doc = json.loads(data[20:20+size])
        assert not doc.get("animations")
        assets = {}
        for key in (name+".glb", "parts/"+name+".glb", "fbx/"+name+".fbx"):
            check = model_stats[key]
            assets[key] = file_sha(folder/key)
            assert assets[key] == check["sha256"]
            assert not (check["triangleDifference"] or check["weightSumOutsideTolerance"]
                        or check["missingShapesByName"] or check["missingRequiredBones"])
            assert max(int(x) for x in check["weightCountHistogram"]) <= 4
            assert check["armatures"] == 1 and check["bones"] == mesh["joints"]
        assert assets[name+".glb"] == mesh["originalSHA256"]
        assert assets["parts/"+name+".glb"] == mesh["splitSHA256"]

        def source(*paths):
            return {"source":"data", "files":{p:file_sha(cache/p) for p in paths}}

        pieces = {
            "Body":source("base.pack","targets.pack"),
            "Eyes":source(read(cache/"catalog.json")["eyeMesh"]),
            "Tongue":source("proxies/tongue_tongue01.pack"),
            "Top":{"source":"generated", "id":prec["top"]},
            "Shorts":{"source":"generated", "id":prec["bottom"]},
        }
        for part in ("Hair", "Eyebrows", "Eyelashes", "Teeth"):
            field = part.lower()
            pieces[part] = source(f"proxies/{field}_{prec[field]}.pack")
        assert set(pieces) == set(mesh["items"])
        for part, details in mesh["items"].items():
            pieces[part]["materials"] = details["materials"]

        textures = {}
        for i, item in enumerate(doc["images"]):
            view = doc["bufferViews"][item["bufferView"]]
            start = 28 + size + view.get("byteOffset", 0)
            digest = sha(data[start:start+view["byteLength"]])
            path = cache/"textures"/item["name"]
            if path.is_file():
                assert digest == file_sha(path)
                kind = "data"
            else:
                assert item["name"].startswith(("gen_", "skin_roughness", "look_"))
                kind = "generated"
            used = []
            for mat in doc["materials"]:
                for k,v in {**mat, **mat["pbrMetallicRoughness"]}.items():
                    if k.endswith("Texture") and doc["textures"][v["index"]]["source"] == i:
                        used.append([mat["name"],k])
            assert used
            textures[item["name"]] = {"sha256":digest,"source":kind,"usage":used}
        entries.append({"id":name,"artifacts":assets,
                        "recipe":{"file":"recipes/"+recipe.name,"sha256":file_sha(recipe),"params":prec},
                        "meshSources":pieces, "embeddedGLBImages":textures,
                        "imagesMissingByNameOnFBXImport":sorted(set(textures)
                            -set(model_stats["fbx/"+name+".fbx"]["imageNames"]))})
    assert len(entries) == 4
    return {
        "generator":{"name":"ara3d@0.34.0", "commit":COMMIT, "license":"MIT", "url":TOOL,
                     "notice":"Generator-License.txt", "noticeSHA256":TOOL_NOTICE,
                     "npmIntegrity":"sha512-yIatgg9PXUxPFhTkxszIYEMRnjq+paj7ed5Ukk9CqDDIeD19h9bkhgWrfUbwZ/YhIQAa0eYFBDB6HKIIHBeVRw=="},
        "sources":{
            "data":{"version":"eb83ce99dc8f","url":DATA,
                    "sha256ExpectedByGenerator":"eb83ce99dc8f047c1eeb746a1f032b01be6523aaf1a1b4790c9e70816197e213",
                    "license":"CC0-1.0 MakeHuman character assets. No animation data exported.",
                    "notice":"Data-License.txt","noticeSHA256":DATA_NOTICE,
                    "changes":"Character recipes drive shape, rig, materials and hair tint. Texture bytes verified unchanged."},
            "generated":{"version":"ara3d@0.34.0", "license":"Generator output permission per license footer",
                         "url":TOOL, "changes":"Recipe-driven clothing, patterns, normal maps, surface details. No external packs."}},
        "derivatives":{"glb":"Direct generator output. No animation clips.",
                       "parts":"Same binary buffer, grouped primitives on nine mesh nodes, empty shape sets removed.",
                       "fbx":"Independent export from same recipe. No animations. Not used for side-by-side renders."},
        "items":entries}


if __name__ == "__main__":
    output = Path(sys.argv[1])
    result = inventory(output,Path(sys.argv[2]))
    (output/"provenance.json").write_text(json.dumps(result,indent=2)+"\n",encoding="utf-8")
    for item in result["items"]:
        print(item["id"],len(item["meshSources"]),len(item["embeddedGLBImages"]),
              item["imagesMissingByNameOnFBXImport"])
