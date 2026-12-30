"""Offline check for stale or mismatched side-by-side renders.
Run from the LL01 H02 worktree with the evidence root as an argument.
"""
from pathlib import Path
import hashlib
import json
import struct
import argparse

VIEWS = ("front", "face", "angle", "left", "right", "back")
ANGLES = (0, 0, 45, -90, 90, 180)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def verify(evidence,review=None):
    legacy = Path(__file__).resolve().parents[3]/"ArtSource"/"UnifiedHuman"
    ara = evidence/"Ara"
    stage = ara/("comparison7" if review == 7 else "comparison")
    inputs_dir = evidence/("round"+str(review) if review else "source")
    lighting, framing = None, {}
    for group,old in (("Female","Iris"),("Male","Atlas")):
        inputs = [legacy/(old+".blend"), ara/f"Ara_{group[0]}1.glb",
                  ara/f"Ara_{group[0]}2.glb",inputs_dir/(group+".blend")]
        expected = [(p.name,digest(p)) for p in inputs]
        for view,yaw in zip(VIEWS,ANGLES):
            stem = group+"-"+view
            record = json.loads((stage/(stem+".json")).read_text(encoding="utf8"))
            png = stage/(stem+".png")
            assert digest(png) == record["pngSHA256"], (stem,"stale image")
            with png.open("rb") as image:
                header = image.read(24)
            assert header[:8] == b"\x89PNG\r\n\x1a\n"
            assert list(struct.unpack_from(">2I",header,16)) == record["resolution"]
            subjects = record["subjects"]
            assert [(p["file"],p["sha256"]) for p in subjects] == expected, (stem,"updated source")
            assert subjects[-1]["sourceHairSplines"] > 0
            if review == 7:
                assert record["sourceDirectory"] == "round7"
            assert record["view"] == view and all(p["yawDegrees"]==yaw for p in subjects)
            assert record["projection"] == "ORTHO" and record["neutralShapeKeys"]
            assert record["samples"] >= 24 and record["engine"] == "Cycles"
            style = [record[k] for k in ("lights","look","transform","blender","samples")]
            if lighting is None:
                lighting = style
            assert style == lighting, (stem,"light or color mismatch")
            camera = [record[k] for k in ("heightM","widthM","cameraWorld","resolution")]
            assert camera == framing.setdefault(view=="face", camera), (stem,"camera mismatch")
            print(stem,record["resolution"],record["pngSHA256"][:16])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("evidence",type=Path)
    parser.add_argument("--round",type=int,choices=(6,7))
    opts = parser.parse_args()
    verify(opts.evidence,opts.round)
