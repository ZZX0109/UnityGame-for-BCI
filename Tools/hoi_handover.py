"""Audit a single two-hand exchange in a HoiRecorder trace, without inferring success from Attach."""
import argparse
import csv
import math
import json
from pathlib import Path


def audit(rows):
    transitions = []
    samples = {}
    clearance = {}
    states = {}
    last_step = -1
    for r in rows:
        if r.get("RecordKind") == "grasp_transition":
            if r["FixedStepIndex"] < last_step:
                raise ValueError("out-of-order decision")
            last_step = r["FixedStepIndex"]
            if r["GraspTransition"] == "GraspMaintained":
                # A closing hand can progress Pinch -> Tripod -> Power in
                # one tick. These updates may never change ownership.
                if not transitions or transitions[-1]["GraspTransition"] == "GraspReleased":
                    raise ValueError("update outside grip")
                previous = transitions[-1]
                if (not r["HasOwner"] or r["PreviewCommand"] != "Update" or
                        any(r[k] != previous[k] for k in ("ObjectId", "OwnerHand", "Hand"))):
                    raise ValueError("ownership changed during grip update")
            else:
                transitions.append(r)
        elif r.get("kind") == "skin" and r["digit"] == 0:
            # held and mask are per-hand fields repeated on every digit.
            key = (r["id"], r["step"], r["hand"])
            if key in samples:
                raise ValueError("duplicate hand sample")
            samples[key] = (r["held"], r["mask"])
            states[key] = r.get("state")
            if "minimumFullSkinM" in r:
                gap = r["minimumFullSkinM"]
                if not math.isfinite(gap):
                    raise ValueError("non-finite skin distance")
                clearance[key] = gap

    expected = ["GraspAcquired", "HandoverPending", "HandoverCompleted", "GraspReleased"]
    if [r["GraspTransition"] for r in transitions] != expected:
        raise ValueError("expected a single uninterrupted transfer")
    if [r["PreviewCommand"] for r in transitions] != ["Attach", "", "Transfer", "Release"]:
        raise ValueError("unexpected command order")
    start, pending, transfer, release = [r["FixedStepIndex"] for r in transitions]
    if not start <= pending < transfer < release:
        raise ValueError("invalid transfer clock")
    prop = transitions[0]["ObjectId"]
    giver = transitions[0]["Hand"]
    if giver not in (0, 1):
        raise ValueError("unknown giver")
    receiver = 1 - giver
    for i, r in enumerate(transitions):
        side = giver if i < 2 else receiver
        if (r["ObjectId"] != prop or r["Hand"] != side or r["HasOwner"] != (i < 3)
                or (r["HasOwner"] and r["OwnerHand"] != ("Left", "Right")[side])):
            raise ValueError("inconsistent owner or object")
    missing = mismatches = overlap = 0
    weak = []
    # The Host may still own the prop while exit confirmation is pending.
    # A UI state alone does not measure the actual constraint force.
    separated = []
    unmarked = []
    unknown = []
    supported_on_transfer = False
    for step in range(start, release + 1):
        pair = [samples.get((prop, step, h)) for h in (0, 1)]
        if None in pair:
            missing += 1
            continue
        owner = giver if step < transfer else receiver if step < release else None
        mismatches += any(pair[h][0] != (h == owner) for h in (0, 1))
        supported = [(sample[1] & 31).bit_count() >= 2 for sample in pair]
        if step == transfer:
            supported_on_transfer = supported[receiver]
        overlap += pending <= step < transfer and all(supported)
        if owner is not None and not supported[owner]:
            weak.append(step)
            if pair[owner][1] == 0:
                key = (prop, step, owner)
                if key not in clearance or not states[key]:
                    unknown.append(step)
                elif clearance[key] > .001:
                    (separated if states[key] == "Separating" else unmarked).append(step)
    # A valid ownership transition says nothing about the free body's path.
    # Keep the fixed-step offsets, not screenshot times or per-finger gaps.
    after = [(gap, step-release, hand) for (obj, step, hand), gap in clearance.items()
             if obj == prop and step >= release]
    worst = min(after) if after else None
    paired = {k for _, k, h in after if h == 0} & {k for _, k, h in after if h == 1}
    last = max((step-release for obj, step, _ in samples if obj == prop), default=-1)
    post_release = dict(paired_steps=len(paired), missing_steps=last+1-len(paired),
                        first_negative=min((k for gap,k,_ in after if gap < 0), default=None),
                        negative_steps=len({k for gap,k,_ in after if gap < 0}),
                        min_mm=round(1000*worst[0],5), worst_offset=worst[1],
                        worst_hand=worst[2]) if worst else None
    return dict(object_id=prop, giver=giver, acquire=start, pending=pending, transfer=transfer,
                release=release, missing_steps=missing, ownership_mismatches=mismatches,
                overlap_steps=overlap, held_below_two_digits=len(weak),
                weak_steps=weak, post_release=post_release,
                zero_mask=dict(separating=separated, unmarked_air_gap=unmarked, unknown=unknown),
                supported_on_transfer=supported_on_transfer,
                continuous_exchange=not missing and not mismatches and overlap > 0 and supported_on_transfer)


def solve_depths(rows,trial,observed):
    """Giver skin, measured against the live poses before and after PhysX and the command anchor."""
    phases=('beforeMm','afterMm','anchorMm')
    samples={}
    previous=-1
    for row in rows:
        step=int(row['step'])
        if step<=previous or step not in observed or not trial['acquire']<=step<trial['transfer']:
            raise ValueError('unpaired or duplicate solve step')
        previous=step
        values=[float(row[key]) for key in phases]
        if not all(map(math.isfinite,values)) or abs(values[0]-observed[step])>.01:
            raise ValueError('inconsistent solve distances')
        samples[step]=values
    if not samples: raise ValueError('empty solve trace')
    result=dict(paired_steps=len(samples),missing_steps=len(observed.keys()-samples.keys()))
    for i,phase in enumerate(phases):
        worst=min(samples,key=lambda k:samples[k][i])
        result[phase]=dict(minimum=samples[worst][i],step=worst,
                           below_minus_035=sum(x[i]<-.35 for x in samples.values()))
    return result


def read_file(path):
    extra = path.with_name("solve.csv")
    include_solve = extra.is_file()
    held = {}

    def records(stream):
        for line in stream:
            if not line.strip():
                continue
            row = json.loads(line)
            if (include_solve and row.get("kind") == "skin" and row["digit"] == 0
                    and row["held"] and row["valid"] and row["state"] != "Separating"):
                held.setdefault((row["id"], row["hand"]), {})[row["step"]] = 1000 * row["minimumFullSkinM"]
            yield row

    with path.open(encoding="utf8") as f:
        result = audit(records(f))
    if include_solve:
        observed = held.get((result["object_id"], result["giver"]), {})
        with extra.open(encoding="utf-8-sig", newline="") as f:
            result["solve"] = solve_depths(csv.DictReader(f), result, observed)
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("traces", type=Path, nargs="+")
    args = parser.parse_args()
    results = []
    for trace in args.traces:
        try:
            results.append(dict(trial=trace.parent.name, **read_file(trace)))
        except (KeyError, TypeError, ValueError) as exc:
            results.append(dict(trial=trace.parent.name, error=str(exc), continuous_exchange=False))
    print(json.dumps(results, indent=2))
    if not all(r["continuous_exchange"] for r in results):
        raise SystemExit(2)
