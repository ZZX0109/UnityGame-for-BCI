"""Explicit, independent event adjudication and blinded A/B & retest summaries."""
from collections import defaultdict, Counter

from w02 import p95


def require(value, message):
    if not value:
        raise ValueError(message)


def quality(frames, labels, rules, verified):
    q = dict(carry=0, broken=0, unexpected=0, avoid=0, falseGrab=0, open=0, late=0,
             neverReleased=0, openP95Ms=None, unknown=0, conflicts=0, confirmedGrips=0,
             correctReject=0, verified=verified)
    events = {f["step"]: f for f in frames}
    delays, seen = [], set()
    if not verified:
        q["unknown"] = max(1, len(labels))
        return q
    for label in labels:
        first, last, task = label["first"], label["last"], label["task"]
        require(type(first) is int and type(last) is int and first in events and last in events and
                first <= last and task in ("carry", "avoid", "open"), "invalid annotation range")
        require(not any((task, s) in seen for s in range(first, last+1)), "overlapping labels")
        seen.update((task, s) for s in range(first, last+1))
        segment = [events.get(s) for s in range(first, last+1)]
        agreed = []
        observed = set()
        for e in label["events"]:
            step, a, b = e["step"], e["reader1"], e["reader2"]
            allowed = ("grasp", "place", "accident", "lost", "unknown", "avoid", "carry")
            require(type(step) is int and step in events and first <= step <= last and
                    step not in observed and a in allowed and b in allowed, "label mismatch")
            observed.add(step)
            q["conflicts"] += int(a != b)
            result = a if a == b else "unknown"
            agreed.append((step, result))
            events[step]["labels"].append(result)
        if (not agreed or any(a in ("lost", "unknown") for _, a in agreed)
                or any(not f or not f["valid"] for f in segment)):
            q["unknown"] += 1
            continue
        first_actions = {a for s, a in agreed if s == first}
        if task == "avoid" and "avoid" in first_actions:
            q["avoid"] += 1
            grabbed = any(f["held"] for f in segment)
            q["falseGrab"] += int(grabbed)
            q["correctReject"] += int(not grabbed)
        elif task == "open" and "place" in first_actions:
            prev = events.get(first-1)
            if (not prev or not prev["held"] or not prev["valid"] or any(f["handoff"] for f in segment)
                    or segment[-1]["ms"] - segment[0]["ms"] < rules["lateMs"]):
                q["unknown"] += 1
                continue
            q["open"] += 1
            released = next((f for f in segment if not f["held"]), None)
            if not released:
                q["neverReleased"] += 1
                q["late"] += 1
            else:
                delay = round(released["ms"]-segment[0]["ms"], 3)
                delays.append(delay)
                q["late"] += int(delay > rules["lateMs"])
        elif task == "carry" and first_actions.intersection(("grasp", "carry")):
            # Require actual elevated movement plus complete attribution of all
            # observed interruptions. A handoff and a gap are not evidence.
            releases = {f["step"] for f in segment if f["release"]}
            accidents = {s for s, a in agreed if a == "accident"}
            transport = any(f["elevated"] and f["supported"] and f["travelMm"] is not None
                            and f["travelMm"] >= rules["travelMm"] for f in segment)
            if (not segment[0]["held"] or not transport or releases != accidents or
                    any(f["handoff"] for f in segment) or any(a=="place" for _, a in agreed)):
                q["unknown"] += 1
                continue
            q["carry"] += 1
            q["broken"] += int(bool(accidents))
            q["unexpected"] += len(accidents)
            q["confirmedGrips"] += sum(a=="grasp" and events[s]["held"] for s, a in agreed)
        else:
            q["unknown"] += 1
    q["openP95Ms"] = p95(delays)
    if not labels:
        q["unknown"] = 1
    return q


def summary(trials):
    groups = defaultdict(list)
    for t in trials:
        groups[t["policy"], t["mode"], t["assistance"], t["hand"]].append(t)
    out = []
    for (policy, mode, help_type, hand), group in sorted(groups.items()):
        counts = Counter()
        for t in group:
            counts.update({k:v for k, v in t["quality"].items() if type(v) is int})
        out.append(dict(policy=policy, mode=mode, assistance=help_type, hand=hand, n=len(group),
                        complete=sum(t["complete"] for t in group), counts=dict(counts)))
    return out


def pair_summary(plan, reports):
    # Never discard a scheduled but unmeasured run. The setup code binds all
    # immutable headset, task, placement and input conditions outside the policy.
    paired, daily = defaultdict(list), defaultdict(list)
    by_run = {r["run"]:r for r in reports}
    for t in plan:
        r = by_run.get(t["run"])
        key = (t["operator"], t["day"], t["pair"])
        paired[key].append((t,r))
        k = tuple(t[key] for key in ("operator", "task", "hand", "setup", "policy", "mode", "repeat"))
        daily[k].append((t,r))

    pairs = []
    for group in paired.values():
        require(1 <= len(group) <= 2 and len({t["policy"] for t,_ in group})==len(group), "duplicate policy")
        group.sort(key=lambda p:p[0]["policy"])
        a, ar = group[0]
        row = dict(runs=[t["run"] for t,_ in group], order=None, status="untested", outcomes={})
        pairs.append(row)
        if len(group) < 2:
            row["reason"] = "no_partner"
            continue
        b, br = group[1]
        require({a["order"], b["order"]} == {1, 2}, "invalid A/B order")
        row["order"] = "AB" if a["order"] == 1 else "BA"
        if ar is None or br is None:
            row["reason"] = next(t["missing"] for t, r in group if r is None)
            continue
        for key in ("task", "hand", "setup", "device", "mode", "repeat", "build", "calibration"):
            if a[key] != b[key]:
                row.update(status="unknown", reason=key)
                break
        else:
            if ar["assistance"]!=br["assistance"] or ar["assistance"]=="mixed":
                row.update(status="unknown", reason="assistance")
                continue
            aq, bq = ar["quality"], br["quality"]
            if aq["unknown"] or bq["unknown"]:
                row.update(status="unknown", reason="unscorable")
                continue
            directions = set()
            for denom, key in (("avoid","falseGrab"), ("open","late"), ("carry","broken")):
                if aq[denom]!=bq[denom]:
                    row.update(status="unknown", reason="different_windows")
                    break
                if aq[denom]:
                    change = bq[key]-aq[key]
                    row["outcomes"][key] = dict(before=aq[key], after=bq[key], n=aq[denom])
                    if change:
                        directions.add("better" if change<0 else "worse")
            else:
                if not row["outcomes"]:
                    row.update(status="unknown", reason="no_matching_window")
                elif len(directions)>1:
                    row.update(status="unknown", reason="tradeoff")
                else:
                    row["status"]=next(iter(directions), "same")

    retests = []
    for group in daily.values():
        group.sort(key=lambda p:p[0]["day"])
        for (a, ar), (b, br) in zip(group, group[1:]):
            require(a["day"] < b["day"], "duplicate operator day and repeat")
            row = dict(runs=[a["run"], b["run"]], days=[a["day"],b["day"]],
                       order=[a["order"],b["order"]], restS=[a["restS"],b["restS"]],
                       recalibrated=a["calibration"] != b["calibration"],
                       deviceChanged=a["device"] != b["device"], comparable=False)
            retests.append(row)
            if not ar or not br:
                row["reason"] = (a if not ar else b)["missing"]
            elif row["deviceChanged"] or a["build"]!=b["build"]:
                row["reason"] = "device_or_build"
            elif ar["assistance"]!=br["assistance"] or ar["assistance"]=="mixed":
                row["reason"] = "assistance"
            elif not ar["complete"] or not br["complete"]:
                row["reason"] = "incomplete"
            else:
                row.update(comparable=True, assistance=ar["assistance"],
                           activeMs=[ar["activeMs"],br["activeMs"]],
                           deltaMs=round(br["activeMs"]-ar["activeMs"],3))
                x, y = (r["hold"]["slipP95Mm"] for r in (ar, br))
                row["slipDeltaMm"] = None if None in (x, y) else round(y-x, 4)
    return pairs, retests
