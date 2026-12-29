"""Silent synthetic finger-key replay. Feedback is an output-only stream."""
import argparse
from collections import defaultdict
import json
from pathlib import Path


def fixture():
    cues, events = [], []
    for side in ("Left", "Right"):
        for finger in range(5):
            key = finger + (5 if side == "Right" else 0)
            for i, (offset, duration, held) in enumerate(((0, 250, 0), (300, 550, 300),
                                                         (920, 90, 0), (1020, 90, 0))):
                start = finger * 1200 + offset
                cues.append(dict(hand=side, finger=finger, key=key, start=start,
                                 end=start + duration, hold=held))
                # Inject an adjacent press, a short hold, one repeated touch and a missing tap.
                if (side, finger, i) == ("Right", 4, 3):
                    continue
                if (side, finger, i) == ("Left", 1, 0):
                    events.extend(dict(hand=side, finger=finger, key=key+1, ms=start+t, event=e)
                                  for t, e in ((4, "down"), (11, "up")))
                length = 50 if (side, finger, i) == ("Left", 2, 1) else held + 19
                events.extend(dict(hand=side, finger=finger, key=key, ms=start+t, event=e)
                              for t, e in ((15, "down"), (15+length, "up")))
                if (side, finger, i) == ("Right", 0, 0):
                    events.extend(dict(hand=side, finger=finger, key=key, ms=start+t, event=e)
                                  for t, e in ((60, "down"), (75, "up")))
    return dict(schema="finger-keys/1", source="synthetic", duration_ms=6000, cues=cues,
                events=sorted(events, key=lambda e: e["ms"]))


def integer(value, lo, hi):
    if type(value) is not int or not lo <= value <= hi:
        raise ValueError("Invalid integer or time range")
    return value


def channel(row):
    if row["hand"] not in ("Left", "Right"):
        raise ValueError("Unknown hand")
    integer(row["key"], 0, 9)
    return row["hand"], integer(row["finger"], 0, 4)


def score(data):
    if data["schema"] != "finger-keys/1" or data["source"] != "synthetic":
        raise ValueError("Only synthetic finger-keys/1 fixtures are supported")
    total = integer(data["duration_ms"], 1, 3600000)
    channels = defaultdict(list)
    outcomes = []
    for cue in data["cues"]:
        k = channel(cue)
        timeline = channels[k]
        integer(cue["start"], timeline[-1]["end"] if timeline else 0, total-1)
        integer(cue["end"], cue["start"]+1, total)
        integer(cue["hold"], 0, cue["end"]-cue["start"])
        result = dict(hand=cue["hand"], finger=cue["finger"], key=cue["key"], start=cue["start"],
                      end=cue["end"], hold=cue["hold"], latency_ms=None, repeats=0, adjacent=0,
                      wrong=0, short=0, outcome="miss")
        timeline.append(result)
        outcomes.append(result)

    active, unexpected, actions = {}, [], []
    previous = 0
    for e in data["events"]:
        k = channel(e)
        t = previous = integer(e["ms"], previous, total)
        key = e["key"]
        if e["event"] == "down":
            cue = next((c for c in channels[k] if c["start"] <= t < c["end"]), None)
            if k in active:
                if active[k][0] is not None:
                    active[k][0]["repeats"] += 1
                continue
            if cue is None:
                unexpected.append(dict(hand=k[0], finger=k[1], ms=t, key=key))
            elif key != cue["key"]:
                cue["adjacent" if abs(cue["key"]-key)==1 else "wrong"] += 1
                cue = None
            elif cue["outcome"] == "hit":
                cue["repeats"] += 1
                cue = None
            active[k] = (cue, t, key)
            actions.append(dict(hand=k[0], finger=k[1], key=key, ms=t))
        elif e["event"] in ("up", "cancel"):
            if k not in active or active[k][2] != key:
                raise ValueError("Release without matching down")
            cue, start, _ = active.pop(k)
            if cue is None:
                continue
            if e["event"] == "cancel":
                cue["outcome"] = "unknown"
            elif min(t, cue["end"])-start < cue["hold"]:
                cue["short"] += 1
            else:
                cue["outcome"] = "hit"
                cue["latency_ms"] = start-cue["start"]
        else:
            raise ValueError("Unknown event")
    for cue, _, _ in active.values():
        if cue is not None:
            cue["outcome"] = "unknown"
    summary = []
    for (hand, finger), rows in sorted(channels.items()):
        if not rows:
            continue
        latency = [r["latency_ms"] for r in rows if r["outcome"] == "hit"]
        summary.append(dict(hand=hand, finger=finger, cues=len(rows), hits=len(latency),
                            latency_ms=sum(latency)/len(latency) if latency else None,
                            misses=sum(r["outcome"]=="miss" for r in rows),
                            unknown=sum(r["outcome"]=="unknown" for r in rows),
                            **{k: sum(r[k] for r in rows) for k in ("repeats", "adjacent", "wrong", "short")}))
    return dict(summary=summary, cues=outcomes, unexpected=unexpected, accepted_down=actions)


def replay(data, visual=False, haptic=False):
    decision = score(data)
    feedback = [dict(**action, channel=kind) for action in decision["accepted_down"]
                for enabled, kind in ((visual, "visual"), (haptic, "haptic_request")) if enabled]
    return dict(schema="finger-feedback/1", decision=decision, feedback=feedback, hardware_sent=False)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", nargs="?", type=Path)
    parser.add_argument("--fixture", action="store_true")
    parser.add_argument("--visual", action="store_true")
    parser.add_argument("--haptic", action="store_true")
    args = parser.parse_args()
    data = json.loads(args.input.read_text(encoding="utf-8-sig")) if args.input else fixture()
    print(json.dumps(data if args.fixture else replay(data, args.visual, args.haptic), indent=2, allow_nan=False))
