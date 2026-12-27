"""PyBullet matched shape comparison, fixed controller and unchanged scoring windows."""

import hashlib
import json
import random
import sys
from collections import Counter
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import numpy as np
from carriage import Traction, lift, scene_hash, p, aggregate
from trial import ROOT, dump, revision

PADS = ("flat", "twin", "compact")
MODES = ("pinch", "tripod", "wrap")
POLICY = dict(
    isolate_unused=True,
    pads=PADS,
    controller="Traction",
    seconds=264 / 240,
    hz=240,
    iterations=45,
    side_N=9.6,
    target_mm=64,
    transfer_mm=32,
    min_mm=25,
    residual_mm=8,
    radius_mm=6,
    separation_mm=20,
    compact_scale=0.72,
)
CONFIG = hashlib.sha256(json.dumps(POLICY, sort_keys=True).encode()).hexdigest()


def inputs(seed):
    r = random.Random(51100 + seed)
    return dict(
        width=r.uniform(0.039, 0.078),
        mass=r.uniform(0.05, 0.26),
        draw=r.uniform(0.45, 0.9),
        dx=r.uniform(-0.004, 0.004),
        dy=r.uniform(-0.004, 0.004),
    )


def seeds(split):
    if split == "light":
        return [
            k
            for k in range(113000, 116000)
            if inputs(k)["mass"] <= 2 * 9.6 * 0.8 * 0.04 / 9.81
        ][:60]
    return list({"dev": range(111000, 111020), "confirm": range(112000, 112300)}[split])


def verify(row):
    success = (
        not row["stop"]
        and not row["drop"]
        and row["stable"] >= 30
        and row["moved_mm"] >= 25
        and row["landing_mm"] <= 8
        and row["supported"] > 0
        and row["release"] >= 0
        and row["opened"] >= 8
        and max(row["lag_mm"], row["slip_mm"]) <= 8
    )
    if (
        success != row["strict"]
        or row["false_hold"]
        or row["inactive_hits"]
        or row["floor_hits"]
    ):
        raise ValueError(row)


def block(args):
    k, light, folder, sha = args
    rows = []
    p.connect(p.DIRECT)
    try:
        for mode in MODES:
            for cond in (("slick",) if light else ("reduced", "slick")):
                group = []
                for pad in PADS:
                    row = lift(
                        k,
                        mode,
                        cond,
                        Traction,
                        None,
                        pad_type=pad,
                        audit=True,
                        isolate_unused=True,
                    )
                    verify(row)
                    group.append(row)
                rows.append(group)
    finally:
        p.disconnect()
    dump(
        folder / f"{k}.json",
        dict(
            seed=k,
            sha=sha,
            config=CONFIG,
            inputs=inputs(k),
            input_hash=scene_hash(k),
            rows=rows,
        ),
    )
    return k


def describe(rows):
    good = [r for r in rows if r["strict"]]
    bad = [r for r in rows if not r["strict"]]

    def quant(key, selected):
        if selected:
            return np.percentile([r[key] for r in selected], [50, 95, 100]).tolist()

    def case(r):
        return [r["seed"], r["mode"], r["stop"] or r["outcome"]]

    return dict(
        n=len(rows),
        strict=len(good),
        accepted=sum(r["accepted"] for r in rows),
        by_mode={m: sum(r["mode"] == m for r in good) for m in MODES},
        failures=Counter(r["stop"] or r["outcome"] for r in bad),
        first=case(bad[0]) if bad else None,
        worst_slip=case(max(bad, key=lambda r: r["slip_mm"])) if bad else None,
        peak=case(max(rows, key=lambda r: r["peak_reaction"])),
        reaction_N=quant("peak_reaction", rows),
        penetration_mm=quant("peak_mm", rows),
        tilt_deg=quant("tilt_deg", good),
        slip_mm=quant("slip_mm", good),
        all_fingers=sum(r["all_frames"] >= 30 for r in good),
        tilt_over_5=sum(r["tilt_deg"] > 5 for r in good),
        depth_over_3=sum(r["peak_mm"] > 3 for r in good),
        timing_ms=quant("cpu_ms", rows),
        average_command_N=np.mean([r["mean_limit"] for r in rows]),
        **{key: sum(r[key] for r in rows) for key in ("refuse", "drop", "false_hold")},
    )


def audit(folder, split, sha):
    blocks = []
    seen = set()
    ids = seeds(split)
    if sorted(int(x.stem) for x in folder.glob("[0-9]*.json")) != ids:
        raise ValueError("incomplete manifest")
    conditions = ["slick"] if split == "light" else ["reduced", "slick"]
    for k in ids:
        d = json.loads((folder / f"{k}.json").read_text())
        if (
            d["seed"] != k
            or d["input_hash"] != scene_hash(k)
            or d["input_hash"] in seen
            or d["inputs"] != inputs(k)
            or d["config"] != CONFIG
            or d["sha"] != sha
        ):
            raise ValueError(k)
        seen.add(d["input_hash"])
        expected = {(m, c) for m in MODES for c in conditions}
        for group in d["rows"]:
            m, c = group[0]["mode"], group[0]["condition"]
            expected.remove((m, c))
            for pad, row in zip(PADS, group, strict=True):
                verify(row)
                if (
                    row["pad"],
                    row["mode"],
                    row["condition"],
                    row["seed"],
                    row["mass_g"],
                    row["mu"],
                    row["width_mm"],
                    row["shape"],
                ) != (
                    pad,
                    m,
                    c,
                    k,
                    round(d["inputs"]["mass"] * 1000, 3),
                    0.04 if c == "slick" else 0.18,
                    round(d["inputs"]["width"] * 1000, 3),
                    "box" if k % 2 else "cylinder",
                ):
                    raise ValueError(row)
        if expected:
            raise ValueError(expected)
        blocks.append(d["rows"])
    results = {}
    for c in conditions:
        for heavy in (False, True):
            rows = [
                g
                for b in blocks
                for g in b
                if g[0]["condition"] == c and (not heavy or g[0]["mass_g"] >= 200)
            ]
            if not rows:
                continue
            summary = {
                pad: describe([g[i] for g in rows]) for i, pad in enumerate(PADS)
            }
            for i, j in ((0, 1), (0, 2), (1, 2)):
                paired = [[[g[i], g[j]] for g in b] for b in blocks]
                v = aggregate(paired, c, heavy)
                summary[PADS[i] + "_to_" + PADS[j]] = dict(
                    cells=Counter(
                        str(int(g[i]["strict"])) + str(int(g[j]["strict"]))
                        for g in rows
                    ),
                    ci95_pp=v["ci95_pp"],
                    changed=v["changed"],
                )
            label = c + ("_heavy" if heavy else "")
            results[label] = summary
            print(label, len(rows), [summary[m]["strict"] for m in PADS], flush=True)
    return results


def replay(folder, k, mode, cond, dest):
    data = json.loads((folder / f"{k}.json").read_text())
    group = next(
        g for g in data["rows"] if g[0]["mode"] == mode and g[0]["condition"] == cond
    )
    traces = []
    p.connect(p.DIRECT)
    try:
        for row in group:
            trace = []
            new = lift(
                k,
                mode,
                cond,
                Traction,
                trace,
                pad_type=row["pad"],
                audit=True,
                isolate_unused=True,
            )
            if len(trace) != 264 or any(new[j] != row[j] for j in row if j != "cpu_ms"):
                raise ValueError("replay mismatch")
            traces.append(trace)
    finally:
        p.disconnect()
    dump(dest, dict(sha=revision(), config=CONFIG, rows=group, traces=traces))


def run(path, split):
    folder = Path(path).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external only")
    folder.mkdir(exist_ok=False)
    sha = revision()
    ids = seeds(split)
    hashes = {scene_hash(k) for k in ids}
    if len(hashes) != len(ids) or (
        split != "dev"
        and hashes.intersection(
            scene_hash(k)
            for k in range(62000, 112000 if split == "confirm" else 113000)
        )
    ):
        raise ValueError("reused input")
    meta = dict(
        sha=sha, cmd=sys.argv, split=split, seeds=ids, config=CONFIG, policy=POLICY
    )
    dump(folder / "manifest.json", meta)
    with ProcessPoolExecutor(3) as workers:
        for i, _ in enumerate(
            workers.map(block, [(k, split == "light", folder, sha) for k in ids]), 1
        ):
            if i % 20 == 0:
                print(i, flush=True)
    dump(folder / "summary.json", dict(meta, results=audit(folder, split, sha)))


if __name__ == "__main__":
    run(*sys.argv[1:])
