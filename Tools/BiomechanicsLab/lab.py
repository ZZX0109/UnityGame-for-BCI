"""Command line entry point. Run from this folder, no network or GUI needed."""
import argparse
import hashlib
import json
import math
from dataclasses import asdict, replace
from itertools import product
from pathlib import Path

from comparison import compare
from elbow import VERSION, PATHS, Arm, balance, scenario
from motion import analyze


def sweep(arm, mass, force):
    """One fixed posture at a time. Perturb parameters coherently across support choices."""
    rows = []
    for fraction in (None, .4, .8):
        support = 0 if fraction is None else force
        pos = 0 if fraction is None else fraction * arm.length_m
        for deg in range(0, 146, 5):
            q = math.radians(deg)
            loads = scenario(arm, q, mass, pos, support)
            result = arm.demand(q, loads)
            rows.append(dict(elbow_rad=q, wrist_xy_m=arm.fk(q), forces=loads,
                             support_fraction=fraction, excluded=[], **result,
                             allocation=balance(q, result["required_nm"])))

    # Model sensitivity at fixed 90 degrees, no likelihood assigned to the corners.
    cases = []
    for scale_mass, scale_com, scale_arm, scale_capacity, d_near, d_far in product(
            (.9, 1.1), (.95, 1.05), (.9, 1.1), (.8, 1.2), (-.01, .01), (-.01, .01)):
        a = replace(arm, forearm_kg=arm.forearm_kg*scale_mass,
                    hand_kg=arm.hand_kg*scale_mass,
                    forearm_com_fraction=arm.forearm_com_fraction*scale_com)
        paths = [replace(p, radius_m=p.radius_m*scale_arm,
                         modulation_m=p.modulation_m*scale_arm,
                         capacity_n=p.capacity_n*scale_capacity) for p in PATHS]
        values, efforts = [], []
        for frac, d_support in ((.4, d_near), (.8, d_far)):
            q = math.pi/2
            pos = frac*a.length_m + d_support
            loads = scenario(a, q, mass, pos, force)
            demand = a.demand(q, loads)["required_nm"]
            values.append(demand)
            alloc = balance(q, demand, paths)
            efforts.append(max(p["fraction"] for p in alloc["paths"]) if alloc["balanced"] else None)
        cases.append(dict(mass_scale=scale_mass, com_scale=scale_com,
                          moment_arm_scale=scale_arm, capacity_scale=scale_capacity,
                          support_delta_m=[d_near, d_far], required_near_far_nm=values,
                          max_fraction_near_far=efforts,
                          abs_torque_far_minus_near_nm=abs(values[1])-abs(values[0])))
    delta = [r["abs_torque_far_minus_near_nm"] for r in cases]
    state = "near" if min(delta) > 0 else "far" if max(delta) < 0 else "unstable_or_tied"
    if any(None in r["max_fraction_near_far"] for r in cases):
        state = "unbalanced"
    return dict(rows=rows, cases=cases, delta_range_nm=[min(delta), max(delta)],
                lower_absolute_demand=state, payload_kg=mass, support_n=force)


def json_text(result):
    return json.dumps(result, ensure_ascii=False, allow_nan=False, separators=(",", ":"))


def write_report(folder, result):
    template = Path(__file__).with_name("report.html").read_text(encoding="utf-8")
    # Omit source identifiers and biosignal values from the visualization.
    allowed = ("elbow_rad", "wrist_xy_m", "excluded", "gravity_nm", "external_nm",
               "required_nm", "allocation", "side", "timestamp_s", "support_fraction",
               "forces", "load_origin", "assisted")
    summary = {k: v for k, v in result.items() if k not in ("rows", "cases", "simulation")}
    summary["rows"] = [{k: r.get(k) for k in allowed} for r in result["rows"]]
    if "simulation" in result:
        sim = result["simulation"]
        summary["simulation"] = {
            "version": sim["mujoco_version"], "pd": sim["pd"],
            "error": max(r["torque_error_nm"] for r in sim["static"]),
            "pinch": [{k: v for k, v in r.items() if k not in ("samples", "contacts")}
                      for r in sim["pinch"]]}
    inline = json_text(summary).replace("<", "\\u003c")
    (folder / "index.html").write_text(template.replace("__LAB_DATA__", inline), encoding="utf-8")


def main(args=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", required=True, type=Path, help="new output directory")
    parser.add_argument("--arm", type=Path, help="JSON object containing Arm parameters")
    sub = parser.add_subparsers(dest="action", required=True)
    demo = sub.add_parser("demo")
    demo.add_argument("--kg", type=float, default=.5, help="payload at fixed hand COM")
    demo.add_argument("--support-n", type=float, default=10)
    demo.add_argument("--physics", action="store_true", help="run MuJoCo and save XML")
    trace = sub.add_parser("trace")
    trace.add_argument("motion", type=Path)
    trace.add_argument("--loads", type=Path)
    pair = sub.add_parser("compare")
    pair.add_argument("simulation", type=Path)
    pair.add_argument("unity", type=Path)
    opt = parser.parse_args(args)
    dest = opt.out
    if dest.exists():
        parser.error("choose a new --out directory")
    try:
        arm = Arm(**json.loads(opt.arm.read_text(encoding="utf-8"))) if opt.arm else Arm()
        result = dict(model=VERSION, arm=asdict(arm), path_parameters=[asdict(p) for p in PATHS],
                      origin=opt.action)
        if opt.action == "compare":
            raw_mj, raw_unity = opt.simulation.read_bytes(), opt.unity.read_bytes()
            reference = json.loads(raw_mj.decode("utf-8"))
            other = json.loads(raw_unity.decode("utf-8-sig"))
            result = dict(
                paired=compare(reference, other, require_exports=True),
                mujoco_sha256=hashlib.sha256(raw_mj).hexdigest(),
                unity_sha256=hashlib.sha256(raw_unity).hexdigest(),
                mujoco_version=reference.get("mujoco_version"),
                unity_version=other.get("version"),
                drive_sha256=reference.get("drive_sha256"),
            )
        elif opt.action == "trace":
            result.update(analyze(opt.motion, opt.loads, arm))
        else:
            result.update(sweep(arm, opt.kg, opt.support_n))
        dest.mkdir(parents=True)
        if opt.action == "demo" and opt.physics:
            from physics import run
            result["simulation"] = run(arm, dest)
            (dest / "simulation.json").write_text(json_text(result["simulation"]), encoding="utf-8")
        if opt.action != "compare":
            write_report(dest, result)
        brief = {k: v for k, v in result.items() if k != "simulation"}
        (dest / "results.json").write_text(json_text(brief), encoding="utf-8")
    except (ValueError, KeyError, TypeError, ImportError, OSError, OverflowError) as exc:
        parser.error(str(exc))
    if opt.action == "compare":
        print(json.dumps(result, ensure_ascii=False, indent=2))
        if any("excluded" in row for row in result["paired"]):
            raise SystemExit(2)
    else:
        valid = sum(r["required_nm"] is not None for r in result["rows"])
        print(f"{valid}/{len(result['rows'])} modelled rows → {dest / 'index.html'}")


if __name__ == "__main__":
    main()
