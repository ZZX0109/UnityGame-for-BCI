"""Offline, manually supplied ZRH300 dimensions. No SDK, bus, or device paths."""
import argparse
import hashlib
import json
import math
from pathlib import Path
import shutil
import sys

TEMPLATE = Path(__file__).with_name("ZRH300.measurements.json")
DIGITS = ("thumb", "index", "middle", "ring", "little")


def distinct(pairs):
    obj = dict(pairs)
    if len(obj) != len(pairs):
        raise ValueError("duplicate key")
    return obj


def check_fields(data, template, path="profile"):
    if isinstance(template, dict):
        if not isinstance(data, dict) or data.keys() != template.keys():
            raise ValueError(f"{path}: unexpected or missing fields")
        for key, example in template.items():
            check_fields(data[key], example, f"{path}.{key}")
    elif isinstance(template, list):
        if not isinstance(data, list) or len(data) != len(template):
            raise ValueError(f"{path}: expected xyz")
        for v in data:
            check_fields(v, None, path)
    elif path == "profile.kind":
        if data not in ("manual_dimensions", "synthetic_fixture"):
            raise ValueError("unknown input kind")
    elif path == "profile.side":
        if data not in ("left", "right"):
            raise ValueError("side must be left or right")
    elif template is not None:
        if data != template:
            raise ValueError(f"{path}: expected {template}")
    elif path.endswith(("_ref", ".size")):
        if not isinstance(data, str) or not data.strip():
            raise ValueError(f"{path}: missing identifier")
    elif (type(data) not in (int, float) or not math.isfinite(data) or
          (data <= 0 and not path.endswith(("edge_y_mm", "xyz_mm")))):
        raise ValueError(f"{path}: invalid dimension or scale")


def calibrate(data):
    check_fields(data, json.loads(TEMPLATE.read_text(encoding="utf-8")))
    views = data["views"]
    if len({v["view_ref"].strip() for v in views.values()}) != len(views):
        raise ValueError("distinct dorsal, palmar, and side views required")
    scales = {k: v["ruler_mm"]/v["ruler_px"] for k, v in views.items()}
    fingers = [data["digits"][key] for key in DIGITS]
    # The upstream 'palmWidth' controls the housing, not the palm skeleton.
    fit = dict(palmWidth=data["housing_width_mm"],
               fingerWidth=[f["rail_width_mm"] for f in fingers],
               railHeights=[f["rail_thickness_mm"] for f in fingers],
               cuffWidth=data["cuff"]["width_mm"],
               cuffDistalY=data["cuff"]["distal_edge_y_mm"],
               hoseDiameter=data["hose"]["diameter_mm"],
               hoseOutlet=data["hose"]["outlet_xyz_mm"])
    return fit, scales


def prepare(source, output, surface=None):
    raw = source.read_bytes()
    data = json.loads(raw.decode("utf-8-sig"), object_pairs_hook=distinct)
    fit, scales = calibrate(data)
    record = dict(dimensions=data, mm_per_pixel=scales,
                  dimensions_sha256=hashlib.sha256(raw).hexdigest(),
                  generator_sha256=hashlib.sha256(Path(__file__).with_name("fabric.py").read_bytes()).hexdigest(),
                  requires_review=["palm_width_mm", "digits.*.length_mm", "hose_route", "skin_clearance"],
                  geometry_status="candidate", approval_verified=False, hardware_authorized=False)
    if surface:
        record["surface_sha256"] = hashlib.sha256(surface.read_bytes()).hexdigest()
    contents = [json.dumps(o, ensure_ascii=False, indent=2, allow_nan=False) + "\n" for o in (record, fit)]
    output.mkdir(parents=True, exist_ok=False)
    if surface:
        shutil.copyfile(surface, output / "right.fit")
    for name, text in zip(("calibration.json", "fit.json"), contents):
        (output / name).write_text(text, encoding="utf-8")
    return data["kind"]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dimensions", type=Path)
    parser.add_argument("new_directory", type=Path)
    parser.add_argument("--surface", type=Path, help="Elena right.fit exported by GloveLoom")
    args = parser.parse_args()
    try:
        kind = prepare(args.dimensions, args.new_directory, args.surface)
    except (ValueError, OSError, OverflowError) as exc:
        print(f"Rejected: {exc}", file=sys.stderr)
        raise SystemExit(2)
    print(f"{kind}: candidate created, geometry review required, no hardware authorization")
