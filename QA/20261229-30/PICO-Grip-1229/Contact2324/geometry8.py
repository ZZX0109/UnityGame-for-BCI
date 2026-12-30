"""Audit only the V7Palm synthetic Unity study. Run after batch completion.

python -B -X utf8 geometry7.py p7Stage 3 [--check-only]
python -B -X utf8 geometry7.py p7Ten 10 [--check-only]

Side means left cup 1 or right bottle 2. Only BottleReturn has a right probe.
Frame counts are sampled poses, not distinct physics ticks. Distinct observed
physics steps and executor-consumed source revisions are reported separately.
A step may span two phases. Its phase counts must not be summed.

inWall[0:5] refers to distal vertex labels. inWall[5] mixes palm, web and other
non-distal vertices, not a palm-only mask. wallMm is maximum box penetration
over all labelled vertices. No per-finger depths, triangle or swept collisions
can be recovered. minimumMm is a cylindrical envelope proxy even on the bottle.
A 100 mm sentinel denotes no candidate, not a measured gap or absence of grip.
Nothing here asserts human intent, device operation, or functional acceptance.
"""
import argparse
import csv
import hashlib
import json
import math
import re
import statistics as st
import sys
from collections import defaultdict
from pathlib import Path
from xml.etree import ElementTree

ROOT = Path(__file__).resolve().parent.parent
CASES = ("Lift", "Rotate", "ReverseOpen", "TiltedRelease", "BottleReturn")
LABELS = ("thumb", "index", "middle", "ring", "little", "nonDistal")
SIDES = {1: ("Left", "cup", "bound", "owner", "generation", "released",
             "bodyPenetrationMm", "skin.ndjson"),
         2: ("Right", "bottle", "other", "secondOwner", "secondGeneration",
             "secondReleased", "secondDepthMm", "right-skin.ndjson")}


def require(valid, context):
    if not valid:
        raise ValueError(context)


def read(file):
    with file.open(encoding="utf-8-sig") as stream:
        return [json.loads(line) for line in stream if line.strip()]


def sha(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def valid_gap(value):
    return value if value < 100 else None


def track(folder, candidate):
    result = (folder / "result.txt").read_text(encoding="utf-8-sig").strip()
    opening = int(re.search(r"\bopen=(\d+)", result)[1])
    require("source=SYNTHETIC_REPLAY task=Pour" in result, folder)
    t = read(folder / "trace.ndjson")
    require(len(t) == opening + 65, (folder, "incomplete sample count"))
    require(all(x["revision"] == x["frame"] == i and x["protection"]
                and x["palmOption"] and x["distalMask"]==(MASK if candidate else 0) and not x["releaseOption"]
                and x["linearSpring"] == 1200 and abs(x["fixedDelta"] - .02) < 1e-7
                for i, x in enumerate(t, 1)), (folder, "revision, timestep or mode"))
    steps = []
    for x, y in zip(t, t[1:]):
        n = y["physicsStep"] - x["physicsStep"]
        require(n in (0, 1) and abs(y["fixedTime"] - x["fixedTime"] - .02*n) < 1e-7,
                (folder, x["frame"], "fixed step discontinuity"))
        steps.append(str(n))
    require("".join(steps) == (folder / "cadence.txt").read_text(encoding="utf-8-sig"),
            (folder, "cadence"))
    events = read(folder / "executor.ndjson")
    require(all(x["source"] == "UNITY_SIMULATION" for x in events), folder)
    return {x["revision"]: x for x in t}, events, opening, result.split("result=")[-1]


def probe(file):
    samples = read(file)
    rows = {(x["revision"], x["display"]): x for x in samples}
    require(rows and len(rows) == len(samples), (file, "empty or duplicate skin key"))
    for x in samples:
        hits, gaps = x["inWall"], x["minimumMm"]
        require(0 < x["visible"] <= x["vertices"] and x["boneErrorMm"] < .02
                and len(hits) == len(gaps) == 6 and all(h >= 0 for h in hits)
                and sum(hits) == x["inside"] <= x["visible"]
                and (x["wallMm"] > 0) == (x["inside"] > 0)
                and all(math.isfinite(v) for v in gaps + [x["tableMm"], x["wallMm"]]),
                (file, x["revision"], "invalid skin readback"))
    return rows


def measure(group, t, rows, consumed, table, flag):
    ids = [x["revision"] for x in rows]
    hits = [x for x in rows if x["inside"]]
    tip = [sum(x["inWall"][:5]) for x in rows]
    worst = max(hits, key=lambda x: x["wallMm"], default={})
    steps = {t[i]["physicsStep"] for i in ids}
    rec = dict(group, first=ids[0], last=ids[-1], frames=len(rows),
               heldFrames=sum(t[i][flag] for i in ids), observedSteps=len(steps),
               consumedSteps=sum(consumed.get(i, 0) for i in ids),
               fixedSpanMs=(t[ids[-1]]["fixedTime"]-t[ids[0]]["fixedTime"])*1000,
               wallFrames=len(hits), wallObservedSteps=len({t[x["revision"]]["physicsStep"] for x in hits}),
               firstWall=hits[0]["revision"] if hits else None, worstWall=worst.get("revision"),
               wallMaxMm=worst.get("wallMm", 0), wallBone=worst.get("deepestBone"),
               wallVertex=worst.get("deepest"), maxVertices=max(x["inside"] for x in rows),
               distalFrames=sum(v > 0 for v in tip), distalVerticesMax=max(tip),
               cavityMax=max(x["cavity"] for x in rows), tableSkinMaxMm=max(x["tableMm"] for x in rows),
               tableBodyMaxMm=max(t[i][table] for i in ids))
    for i, name in enumerate(LABELS):
        vals = [x["minimumMm"][i] for x in rows if x["minimumMm"][i] < 100]
        rec[name+"Frames"] = sum(x["inWall"][i] > 0 for x in rows)
        rec[name+"MaxVertices"] = max(x["inWall"][i] for x in rows)
        rec[name+"Missing"] = len(rows) - len(vals)
        rec[name+"MinMm"] = min(vals, default=None)
        rec[name+"MedianMm"] = st.median(vals) if vals else None
        rec[name+"MaxMm"] = max(vals, default=None)
        rec[name+"AtLeast4mm"] = sum(v >= 4 for v in vals)
    return rec


def inspect(folder, tag, data, item, out):
    t, events, opening, verdict = data
    side, name, flag, owner, gen, released, table, file = SIDES[item]
    meta = dict(tag, side=side, item=item, vessel=name)
    skin = probe(folder / file)
    e = [x for x in events if x["object_id"] == item]
    physics = [x for x in e if x["event_type"] == "physics_step"]
    consumed = defaultdict(int)
    for x in physics:
        consumed[x["source_revision"]] += 1
    held = [k for k, x in t.items() if x[flag]]
    start = held[0] if held else None
    stop = next((k for k in t if start and k > start and not t[k][flag]), None)
    terminal = next((x for x in e if x["terminal"] != "None"), {})
    uninterrupted = bool(start) and all(t[k][gen] == t[start][gen] and t[k][owner] == side
                                        for k in held)
    natural = bool(stop and t[stop][released] and terminal.get("terminal") == "Released"
                   and terminal.get("hand") == side and terminal.get("accepted")
                   and terminal.get("source_revision") == stop and stop > opening)
    rebound = bool(stop and held[-1] > stop)
    early = bool(stop and stop <= opening)
    require(set(skin) == {(k, d) for k in t if k >= 25 for d in (False, True)},
            (folder, side, "missing or unexpected skin revision"))
    require(not start or start >= 25, (folder, side, "acquired before skin capture"))
    info = dict(meta, result=verdict, start=start, open=opening, firstMotion=opening+1,
                release=stop, normal=natural, early=early, rebound=rebound,
                oneOwnerGeneration=uninterrupted, terminal=terminal.get("terminal"),
                terminalRevision=terminal.get("source_revision"),
                heldFrames=len(held), heldObservedSteps=len({t[i]["physicsStep"] for i in held}),
                executorSteps=len(physics), uniqueConsumedRevisions=len(consumed),
                objectScoreError=any(x["success"] for x in t.values()),
                fault=any(x["fault"] for x in t.values()),
                commandLagMs=(stop-opening)*1000/72 if natural else None,
                motionLagMs=(stop-opening-1)*1000/72 if natural else None,
                releaseStep=t[stop]["physicsStep"] if stop else None,
                indexedVertices=skin[25, True]["visible"], rawVertices=skin[25, True]["vertices"],
                boneErrorMaxMm=max(x["boneErrorMm"] for x in skin.values()),
                skinFile=str(file), skinSha=sha(folder/file))
    out["trials"].append(info)
    # Count actual contact poses. Do not derive the opening revision from an
    # expected release lag. Keep the command boundary and first motion separate.
    for display in (False, True):
        phases = defaultdict(list)
        for k in t:
            if k < 25:
                continue
            x = skin[k, display]
            phase = ("unacquired" if not start or k < start else
                     "reacquired" if stop and k > stop and t[k][flag] else
                     "free" if stop and k > stop else
                     "earlyLoss" if early and k == stop else
                     "hold" if k < opening else "opening")
            phases[phase].append(x)
            if stop and abs(k-stop) <= 36:
                out["window"].append(dict(meta, display=display, phase=phase, revision=k,
                    relativeMs=(k-stop)*1000/72, step=t[k]["physicsStep"],
                    fixedMs=(t[k]["fixedTime"]-t[stop]["fixedTime"])*1000,
                    held=t[k][flag], owner=t[k][owner], generation=t[k][gen], released=t[k][released],
                    consumed=consumed.get(k, 0), wallMm=x["wallMm"], inside=x["inside"],
                    distal=sum(x["inWall"][:5]), nonDistal=x["inWall"][5], cavity=x["cavity"],
                    vertex=x["deepest"], bone=x["deepestBone"], tableBodyMm=t[k][table],
                    tableSkinMm=x["tableMm"], **{n+"Mm": valid_gap(x["minimumMm"][i])
                                               for i,n in enumerate(LABELS)}))
        for phase, rows in phases.items():
            out["phases"].append(measure(dict(meta, display=display, phase=phase),
                                         t, rows, consumed, table, flag))
    return info, skin, [(x["host_physics_step"], x["source_revision"]) for x in physics]


def summarize(out):
    groups = defaultdict(list)
    for row in out["phases"]:
        for case in (row["case"], "ALL"):
            groups[case, row["side"], row["vessel"], row["arm"], row["phase"], row["display"]].append(row)
    for key, rows in sorted(groups.items()):
        rec = dict(zip(("case", "side", "vessel", "arm", "phase", "display"), key))
        rec["trials"] = len(rows)
        for field in ("frames", "heldFrames", "observedSteps", "consumedSteps", "wallFrames",
                      "wallObservedSteps", "distalFrames", *(n+"Frames" for n in LABELS),
                      *(n+"Missing" for n in LABELS), *(n+"AtLeast4mm" for n in LABELS)):
            rec[field] = sum(x[field] for x in rows)
        for field in ("wallMaxMm", "maxVertices", "distalVerticesMax", "cavityMax",
                      "tableSkinMaxMm", "tableBodyMaxMm", *(n+"MaxVertices" for n in LABELS)):
            rec[field] = max(x[field] for x in rows)
        for name in LABELS:
            v = [x[name+"MedianMm"] for x in rows if x[name+"MedianMm"] is not None]
            rec[name+"MedianOfMediansMm"] = st.median(v) if v else None
        out["summary"].append(rec)
        if rec["display"] and rec["case"] == "ALL" and rec["phase"] in ("hold","opening","free"):
            print(*key[:5], "wall/distal/nonDistal/frames", rec["wallFrames"], rec["distalFrames"],
                  rec["nonDistalFrames"], rec["frames"], "max mm", round(rec["wallMaxMm"], 6))


def audit(batch, runs):
    source_sha = (batch / "base.txt").read_text(encoding="utf-8-sig").strip()
    require(re.fullmatch("[0-9a-f]{40}", source_sha) and not (batch / "tracked.patch").read_bytes(),
            "Missing SHA or tracked source changes")
    report = ElementTree.parse(batch / "tests.xml").getroot()
    tests = {x.get("name"): x.get("result") for x in report.iter("test-case")}
    global MASK
    study=next((batch/'daily').glob('Probe*')).name[5:]
    MASK={'P8Tip':31,'P8Edge':18}[study]
    require(all(study+c in tests for c in CASES), "Missing one of the five V7Palm tests")
    root = batch / "daily" / ("Probe"+study)
    expected = {f"{case}-{n}" for case in CASES for n in range(1, runs+1)}
    for folder in (root / "PicoGrip", root / "Reference/PicoGrip"):
        require({f.name for f in folder.iterdir() if f.is_dir()} == expected, (folder, "incomplete run set"))
    out = defaultdict(list)
    for case in CASES:
        original = sha(ROOT / "visualV6/daily/PicoGrip" / (case+"-1") / "synthetic-pair.jsonl")
        for n in range(1, runs+1):
            tag = dict(batch=batch.name, sha=source_sha, case=case, n=n, nunit=tests[study+case])
            paths = [root / arm / "PicoGrip" / f"{case}-{n}" for arm in ("Reference", "")]
            a, b = paths
            order = "AB" if (a/"result.txt").stat().st_mtime_ns < (b/"result.txt").stat().st_mtime_ns else "BA"
            require(order == ("AB" if n % 2 else "BA"), (tag, "non-alternating order or copied mtimes"))
            require(sha(a/"synthetic-pair.jsonl") == sha(b/"synthetic-pair.jsonl") == original,
                    (tag, "different replay input"))
            require(sha(a/"cadence.txt") == sha(b/"cadence.txt"), (tag, "cadence mismatch"))
            data = [track(path, i == 1) for i, path in enumerate(paths)]
            x, y = [g[0] for g in data]
            require(data[0][2] == data[1][2] and list(x) == list(y), (tag, "different opening or length"))
            for item in ((1, 2) if case == "BottleReturn" else (1,)):
                side, name, flag, owner, gen, released, _, _ = SIDES[item]
                left, right = [inspect(path, dict(tag, arm=arm, order=order), stream, item, out)
                               for arm, path, stream in zip(("A", "B"), paths, data)]
                old, sa, qa = left
                new, sb, qb = right
                fields = (flag, owner, gen, released)
                same_decision = all(x[k][f] == y[k][f] for k in x for f in fields)
                same_score = all(x[k]["success"] == y[k]["success"] and
                                 x[k]["scoredRevision"] == y[k]["scoredRevision"] for k in x)
                # trace.mask is specifically the left hand. There is no corresponding right mask.
                same_mask = all(x[k]["mask"] == y[k]["mask"] for k in x) if item == 1 else None
                same_step = all(x[k]["physicsStep"] == y[k]["physicsStep"] for k in x)
                same_trial = same_decision and same_score and same_step and qa == qb and same_mask is not False
                out["pairs"].append(dict(tag, side=side, item=item, vessel=name, order=order,
                    inputSha=original, cadenceSha=sha(a/"cadence.txt"), sameBinding=same_decision,
                    sameLeftMask=same_mask, sameScoring=same_score, sameStep=same_step,
                    sameConsumption=qa == qb, sameDecisions=same_trial, originalRelease=old["release"],
                    candidateRelease=new["release"], rawEnvelopeDeltaMm=max(
                        abs(sa[k]["minEnvelopeMm"] - sb[k]["minEnvelopeMm"]) for k in sa if not k[1])))
    summarize(out)
    bad = [x for x in out["trials"] if not x["normal"] or x["early"] or x["rebound"]
           or not x["oneOwnerGeneration"] or x["fault"] or x["objectScoreError"]
           or x["nunit"] != "Passed" or x["result"] != "ok"]
    mismatch = [x for x in out["pairs"] if not x["sameDecisions"]]
    print(batch.name, source_sha, "trial sides", len(out["trials"]), "failed or interrupted", len(bad),
          "pair sides", len(out["pairs"]), "differences", len(mismatch))
    for arm in "AB":
        for side in ("Left", "Right"):
            selected = [x for x in out["trials"] if x["arm"] == arm and x["side"] == side]
            print(arm, side, "trial sides/normal/early/rebound/heldFrames/executorSteps", len(selected),
                  *(sum(x[k] for x in selected) for k in ("normal", "early", "rebound", "heldFrames", "executorSteps")))
    return out, bool(bad or mismatch)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("batch", type=str)
    parser.add_argument("runs", type=int, choices=(3, 10))
    parser.add_argument("--check-only", action="store_true")
    args = parser.parse_args()
    require(re.fullmatch(r"[A-Za-z0-9_-]+", args.batch), "Batch name only")
    batch = (ROOT / args.batch).resolve()
    require(batch.parent == ROOT, "Batch must be under PICO-Grip-1229")
    rows, failed = audit(batch, args.runs)
    if not args.check_only:
        files = {name: batch / f"geometry8-{name}.csv"
                 for name in ("trials", "phases", "pairs", "window", "summary")}
        require(not any(f.exists() for f in files.values()), "Evidence exists. Use --check-only.")
        require(all(rows[key] for key in files), "No reliable release windows")
        for name, path in files.items():
            with path.open("x", encoding="utf-8-sig", newline="") as f:
                writer = csv.DictWriter(f, fieldnames=rows[name][0])
                writer.writeheader()
                writer.writerows(rows[name])
    return 2 if failed else 0


if __name__ == "__main__":
    sys.exit(main())

