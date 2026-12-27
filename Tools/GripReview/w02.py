"""Versioned, offline W02 diagnostics. Never write a log, Unity asset or device."""
import argparse
from collections import Counter
from itertools import combinations
import json
import math
from pathlib import Path
import re
import subprocess
import sys

from grip_review import parse, holders

HERE = Path(__file__).resolve().parent
DEFAULT = HERE / "w02.json"
ROOT = HERE.parents[1]
PAIR_MASKS = [(1 << i) | (1 << j) for i, j in combinations(range(5), 2)]


def number(x):
    return type(x) in (int, float) and math.isfinite(x)


def positive(x):
    return number(x) and x > 0


def ratio(n, total):
    return n / total if total else None


def p95(values):
    return sorted(values)[math.ceil(.95 * len(values)) - 1] if values else None


def config(path):
    baseline = json.loads(DEFAULT.read_text(encoding="utf-8"))
    cfg = json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(cfg, dict) or cfg.keys() != baseline.keys() or cfg["schema"] != "grip-review/1":
        raise ValueError("bad config version/keys")
    if not re.fullmatch("[a-f0-9]{40}", str(cfg["reference"])):
        raise ValueError("require full reference SHA")
    if not isinstance(cfg["scenes"], dict) or set(cfg["scenes"]) != {"cup", "training"}:
        raise ValueError("invalid scenes")
    for name, schema in (("cup", "cup-motion/1"), ("training", "tracked-training/1")):
        scene = cfg["scenes"][name]
        if (not isinstance(scene, dict) or scene.keys() != baseline["scenes"][name].keys()
                or scene.get("schema") != schema):
            raise ValueError(f"wrong scene schema: {name}")
        for key, value in scene.items():
            if key != "schema" and not (positive(value) or
                    (key == "penetrationToleranceMm" and number(value) and value == 0)):
                raise ValueError(f"invalid {key}")
    cup = cfg["scenes"]["cup"]
    if cup["enterMm"] >= cup["exitMm"] or type(cup["confirmationSamples"]) is not int:
        raise ValueError("invalid contact hysteresis or sample count")
    guards = cfg["guards"]
    if not isinstance(guards, dict) or guards.keys() != baseline["guards"].keys():
        raise ValueError("bad guard keys")
    for k, v in guards.items():
        if not number(v) or v < 0 or (k in ("minTrackedFraction", "targetRelativeReduction") and v > 1):
            raise ValueError(f"invalid guard: {k}")
        if k in ("negativeFalseAcquisitions", "releaseTimeouts") and type(v) is not int:
            raise ValueError(f"noninteger guard: {k}")
    return cfg


def manifest(root=ROOT):
    def read(name):
        path = root / name
        return path.read_text(encoding="utf-8-sig") if path.is_file() else ""
    try:
        sha = subprocess.check_output(["git", "rev-parse", "--verify", "HEAD"], cwd=root,
                                      stderr=subprocess.DEVNULL, text=True).strip()
    except (OSError, subprocess.CalledProcessError):
        sha = None
    packages = json.loads(read("Packages/manifest.json") or "{}").get("dependencies", {})
    # No transport URLs, local packages or repository credentials in the report.
    versions = {k: v if re.fullmatch(r"[\w.\-]+", v) else "pinned/external"
                for k, v in packages.items() if k.startswith("com.unity.")}
    scenes = re.findall(r"enabled:\s*1\s+path:\s*(.+?\.unity)",
                        read("ProjectSettings/EditorBuildSettings.asset"))
    folder = "Assets/VirtualHand/Experiments/BareHandFreedom/"
    emitters = {}
    for file in ("TrackedDesk.cs", "BareHandContactCheck.cs", "BareHandDualArmRig.cs"):
        code = read(folder + file)
        emitters[file] = sorted(set(re.findall(r'schema\s*=\s*"([^"]+)"', code))) if code else None
    version = re.search(r"m_EditorVersion:\s*(\S+)", read("ProjectSettings/ProjectVersion.txt"))
    return dict(checkoutHead=sha, unity=version.group(1) if version else None,
                packages=versions, enabledScenes=scenes, schemaLiterals=emitters,
                testEntry="python3 -B -m unittest discover -s Tools/GripReview -v",
                installedBuild=None, picoFirmware=None, realDeviceTested=False)


def contiguous(prev, row):
    return prev is not None and prev["step"] + 1 == row["step"] and prev["epoch"] == row["epoch"]


def by_hand(rows, side, rules):
    seq = side.lower() + "Sequence"
    prev = None
    counts = Counter()
    ages = []
    valid_ms = total_ms = outage = longest = 0
    timed = True
    flags = {}
    for row in rows:
        alerts = []
        if not contiguous(prev, row):
            outage = 0
            if prev is not None:
                if row["epoch"] != prev["epoch"]:
                    alerts.append("epochChanged")
                if row["step"] != prev["step"] + 1:
                    alerts.append("missingSteps")
        else:
            a, b = prev.get(seq), row.get(seq)
            if number(a) and number(b) and min(a, b) >= 0:
                counts["sequencePairs"] += 1
                if a == b:
                    alerts.append("repeatedSequence")
                elif a > b:
                    alerts.append("sequenceBackwards")
            for key in ("observedAt", "dynamicAt"):
                a, b = prev.get(key), row.get(key)
                if number(a) and number(b) and 0 <= b < a:
                    alerts.append(key + "Backwards")
        observed, dynamic = row.get("observedAt"), row.get("dynamicAt")
        if number(observed) and number(dynamic) and min(observed, dynamic) >= 0:
            age = (observed - dynamic) * 1000
            if age < 0:
                alerts.append("futureDynamic")
            else:
                ages.append(age)
                if observed >= dynamic + rules["staleMs"] / 1000:
                    alerts.append("oldDynamic")
        if row["stale"]:
            alerts.append("stale")
        if not row["tracked" + side]:
            alerts.append("untracked")
        # Reusing one callback for several FixedUpdates is legitimate within its age limit.
        valid = not set(alerts).difference({"repeatedSequence", "missingSteps"})
        dt = row.get("physicsDt")
        if not positive(dt):
            timed = False
        else:
            total_ms += dt * 1000
            valid_ms += dt * 1000 if valid else 0
            outage = 0 if valid else outage + dt * 1000
            longest = max(longest, outage)
        counts["validSteps"] += valid
        for warning in alerts:
            flags.setdefault(warning, row["step"])
        counts.update(alerts)
        prev = row
    return dict(steps=len(rows), validSteps=counts["validSteps"], measuredMs=total_ms if timed else None,
                validTimeFraction=ratio(valid_ms, total_ms) if timed else None,
                longestObservedOutageMs=longest if timed else None,
                repeatedSequenceFraction=ratio(counts["repeatedSequence"], counts["sequencePairs"]),
                sequencePairs=counts["sequencePairs"], callbackAgeP95Ms=p95(ages),
                callbackAgeSamples=len(ages), firstWarningStep=flags, counts=dict(counts))


def depth(samples, tolerance):
    """step, epoch, signed proxy gap in mm or None, physical dt in seconds or None."""
    measured = 0
    depths = []
    duration = longest = 0
    previous = None
    timed = True
    first = None
    for step, epoch, gap, dt in samples:
        if previous != (step-1, epoch):
            duration = 0
        previous = step, epoch
        if not number(gap):
            duration = 0
            continue
        measured += 1
        if not positive(dt):
            timed = False
        if gap < -tolerance:
            depths.append(-gap)
            if first is None:
                first = step
            if positive(dt):
                duration += dt * 1000
                longest = max(duration, longest)
        else:
            duration = 0
    return dict(measured=measured, penetrating=len(depths), fraction=ratio(len(depths), measured),
                firstStep=first, depthP95Mm=p95(depths),
                longestObservedMs=longest if measured and timed else None)


def acquisition(row, h):
    side = ("Left", "Right")[h]
    if row["stale"] or not row["tracked" + side]:
        return "invalid_tracking"
    if row.get("cross" + side):
        return "crossed_solid"
    pairs = row.get(side.lower() + "Pairs")
    if pairs is None:
        return "missing_pair_bits"
    # W02 PairBits uses *pair* indices 01,02,...,34. Support uses individual fingers.
    if not 0 < pairs < 1024:
        return "no_confirmed_pair"
    if h == row["owner"]:
        support = row.get("support")
        if support is None:
            return "missing_support"
        if not 0 <= support < 32 or not any((pairs >> b) & 1 and support & mask == mask
                                             for b, mask in enumerate(PAIR_MASKS)):
            return "pair_not_supported"
    return "confirmed_pair"


def group_report(key, rows, rules):
    source, attempt, mode, object_id = key
    prev = None
    events = []
    max_drift = []
    depths = {}
    for row in rows:
        step = row["step"]
        now = holders(row)
        if contiguous(prev, row):
            old = holders(prev)
            if old and not now:
                events.append(dict(step=step, event="release", reason=row.get("releaseReason") or None))
            elif old - now:
                events.append(dict(step=step, event="holder_removed_or_handoff"))
            for h in sorted(now - old):
                events.append(dict(step=step, event="holder_added", hand=h, evidence=acquisition(row, h)))
        if row.get("anchorDriftMm") is not None and (now or row.get("releaseReason") == "spring_drift"):
            max_drift.append(row["anchorDriftMm"])
        if row.get("grip") == "Recovering" and (not contiguous(prev, row) or prev.get("grip") != "Recovering"):
            events.append(dict(step=step, event="recovering", kind=row.get("recoveryKind") or None))
        prev = row
    for side in ("Left", "Right"):
        def gaps():
            for r in rows:
                gap = r.get(side.lower() + "GapMm")
                if r["stale"] or not r["tracked" + side] or gap == 9999 or r.get("fresh") is False:
                    gap = None
                yield r["step"], r["epoch"], gap, r.get("physicsDt")
        depths[side] = depth(gaps(), rules["penetrationToleranceMm"])
    policies = sorted({r.get("gripPolicy") or "unspecified" for r in rows})
    return dict(source=source, attempt=attempt, mode=mode, id=object_id, events=events, policies=policies,
                maxRecordedDriftMm=max(max_drift, default=None), handPropProxy=depths,
                hands={s: by_hand(rows, s, rules) for s in ("Left", "Right")})


def cup_state(owner, lift_m, travel_m, rules):
    if owner < 0:
        return "free"
    if lift_m * 1000 < rules["liftMm"]:
        return "held"
    return "lifted" if travel_m * 1000 < rules["travelMm"] else "transported"


def cup_candidate(thumb, index, rules):
    """Geometric entry screen for two synthetic probes (local x,y,z,gap in mm).

    Only tests eligibility to enter, not handover, blocking or the live contact FSM.
    """
    for probe in (thumb, index):
        if probe is None:
            return False
        x, y, z, gap = probe
        if not (abs(y) < 50 and x*x + z*z > 37.5**2 and -3 <= gap <= rules["enterMm"]):
            return False
    return thumb[0]*index[0] + thumb[2]*index[2] < 0


def cup_report(records, rules):
    result = []
    for r in records:
        if r.get("schema") != rules["schema"]:
            continue
        if (type(r.get("step")) is not int or type(r.get("owner")) is not int
                or r["owner"] not in (-1, 0, 1) or not number(r.get("lift")) or not number(r.get("travel"))
                or r["travel"] < 0 or r.get("state") not in ("free", "held", "lifted", "transported")):
            raise ValueError("invalid cup-motion/1")
        expected = cup_state(r["owner"], r["lift"], r["travel"], rules)
        mask = r.get(("left", "right")[r["owner"]]) if r["owner"] >= 0 else None
        result.append(dict(step=r["step"], expected=expected, matches=expected == r["state"],
                           ownerPinchMask=(mask & 3) == 3 if type(mask) is int else None))
    if not result:
        raise ValueError("no cup-motion/1 rows")
    return result

def geometry(records, tolerance):
    # The two hands probe the same pair of proxies. Keep a single worst gap per step.
    paired, table = {}, {}
    for row in records:
        if row.get("schema") == "bare-check/2" and row.get("phase") == "FixedUpdate":
            if row.get("valid") is not True:
                continue
            gap = row.get("crossGap")
            if not number(gap) or gap == -1:  # other hand not fresh
                continue
            if type(row.get("step")) is not int or type(row.get("epoch")) is not int:
                raise ValueError("invalid bare-check step/epoch")
            key = row["step"], row["epoch"]
            paired[key] = min(paired.get(key, math.inf), 1000 * gap)
        if row.get("schema") == "grip-table-probe/1":
            # Optional, independently supplied signed distances. Never derive from hand gap or object centre.
            if not all(type(row.get(k)) is int for k in ("attempt", "mode", "id", "step", "epoch")):
                raise ValueError("invalid table probe key")
            if type(row.get("valid")) is not bool or (row["valid"] and not number(row.get("gapMm"))):
                raise ValueError("invalid table probe gap")
            key = row["attempt"], row["mode"], row["id"]
            series = table.setdefault(key, [])
            if series and row["step"] <= series[-1][0]:
                raise ValueError("out-of-order table probe")
            series.append((row["step"], row["epoch"], row["gapMm"] if row["valid"] else None,
                           row.get("physicsDt")))
    return dict(handHandTipProxy=depth(((step, epoch, gap, None)
                                       for (step, epoch), gap in paired.items()), tolerance),
                objectTableProbe=[dict(attempt=a, mode=m, id=i, **depth(rows, tolerance))
                                  for (a, m, i), rows in table.items()] or None)


def rows_from(path):
    with path.open(encoding="utf-8-sig") as stream:
        for i, line in enumerate(stream, 1):
            if line.strip():
                row = json.loads(line)
                if not isinstance(row, dict):
                    raise ValueError(f"line {i} is not a JSON object")
                yield row


def audit(path, scene, cfg):
    rules = cfg["scenes"][scene]
    summary = dict(schema="grip-audit/1", scene=scene, rules=rules, reference=cfg["reference"],
                   guardTargets=cfg["guards"], installedBuild=None, assistance=None)
    if scene == "cup":
        summary["motion"] = cup_report(rows_from(path), rules)
    else:
        groups, counts = parse(path)
        if len({key[0] for key in groups}) > 1:
            raise ValueError("separate input sources to audit geometry")
        summary["inputCounts"] = dict(counts)
        summary["objects"] = [group_report(key, [r for _, r in rows], rules)
                              for key, rows in groups.items()]
        summary.update(geometry(rows_from(path), rules["penetrationToleranceMm"]))
    return summary


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("scene", choices=["manifest", "training", "cup"])
    cli.add_argument("path", type=Path, nargs="?")
    cli.add_argument("--config", type=Path, default=DEFAULT)
    cli.add_argument("--output", type=Path)
    args = cli.parse_args()
    if (args.scene == "manifest") != (args.path is None):
        cli.error("pass one file for training/cup, no file for manifest")
    try:
        cfg = config(args.config)
        result = manifest() if args.scene == "manifest" else audit(args.path, args.scene, cfg)
        data = json.dumps(result, indent=2, allow_nan=False) + "\n"
        if args.output:
            with args.output.open("x", encoding="utf-8") as output:
                output.write(data)
        else:
            sys.stdout.write(data)
    except (ValueError, OSError) as exc:
        cli.error(str(exc))


if __name__ == "__main__":
    main()
