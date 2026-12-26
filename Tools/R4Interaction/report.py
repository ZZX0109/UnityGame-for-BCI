"""Audit a single NL-OTH trial from disk. No recovery by reordering an individual stream."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path

EVENTS = {
    "O": set("touch push grab lift release placed slip lost reset rejected".split()),
    "T": set("tool_grab tool_open tip_contact clamp tool_lift unclamp tool_release lost reset rejected".split()),
    "H": set("observation request simulated driver_ack unsupported driver_refused cooldown refused".split()),
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def rows(path, feedback):
    previous = 0
    for line_no, text in enumerate(path.read_text(encoding="utf-8-sig").splitlines(), 1):
        where = f"{path.name} line {line_no}"
        row = json.loads(text, parse_constant=lambda x: require(False, f"{where} {x}"))
        require(row["schema"] == "nl-lab/1" and row["module"] in EVENTS, where)
        require((row["module"] == "H") == feedback, where + " wrong stream")
        require(row["event"] in EVENTS[row["module"]], where + " unknown event")
        for key in ("seq", "step", "t_us", "object_id", "tool_id"):
            require(type(row[key]) is int and row[key] >= 0, f"{where} {key}")
        require(row["seq"] > previous, where + " duplicate / reordered")
        previous = row["seq"]
        require(row["side"] in {"left", "right", "none"}, where + " side")
        require(type(row["valid"]) is bool and type(row["assisted"]) is bool, where + " flags")
        yield row


def finite(value):
    return type(value) in (int, float) and math.isfinite(value)


class FeedbackAudit:
    def __init__(self, start):
        self.condition = start["condition"]
        self.dt = start["fixed_dt_s"]
        self.strict = "feedback_v" in start
        if self.strict:
            require(type(start["feedback_v"]) is int and start["feedback_v"] == 1, "unknown feedback format")
        self.requests = {}
        self.received = set()
        self.expected = set()
        self.recent = {}
        self.outputs = Counter()

    def decision(self, row):
        reason, gap = row["reason"], row["gap_m"]
        require(row.get("algorithm") == "gap-v1" and type(row.get("held")) is bool,
                "invalid contact model")
        require(reason in ("first","stable","slip","release","drop","invalid"), "unknown cue")
        if not row["valid"]:
            require(reason in ("drop","invalid") and (gap is None or finite(gap) and gap <= -.002),
                    "missing contact marked as measured")
            return "no_data"
        require(reason != "invalid" and finite(gap) and gap >= -.002000001, "invalid gap")
        proxy = max(0, min(1, (.002-gap)/.004 + (.18 if row["held"] else 0)))
        require(abs(row["proxy"]-proxy) <= .000002, "proxy disagrees with gap and hold")
        if reason == "release":
            return "silent"
        if self.condition == "Visual":
            return "visual"
        key = (row["side"],row["object_id"],reason)
        if key in self.recent and (row["step"]-self.recent[key])*self.dt < .18:
            return "cooldown"
        self.recent[key] = row["step"]
        self.expected.add(row["seq"])
        return "request"

    def observe(self, row, seen):
        event = row["event"]
        require(row["measurement"] is None and row["latency_us"] is None,
                "unverified force or latency")
        if self.strict:
            require(row["side"] in ("left","right") and row["object_id"] > 0
                    and type(row.get("zone")) is int and 0 <= row["zone"] <= 7
                    and row.get("latency_basis") == "no_sensor_clock", "invalid feedback target or clock")
        if event == "observation":
            proxy = row["proxy"]
            require((row["valid"] and finite(proxy) and 0 <= proxy <= 1)
                    or (not row["valid"] and proxy is None), "proxy validity")
            if self.strict:
                output = self.decision(row)
                require(row.get("output") == output, "cue output disagrees with observation")
                self.outputs[output] += 1
            return
        ref = row["source_seq"]
        require(type(ref) is int, "invalid observation reference")
        anchor = seen.get(ref)
        require(anchor and anchor["event"] == "observation" and anchor["valid"] and
                all(anchor[k] == row[k] for k in ("step","object_id","tool_id","side","zone","reason")),
                "orphan feedback")
        amplitude = row["amplitude"]
        require(finite(amplitude) and 0 <= amplitude <= .450001, "intensity")
        if event == "request":
            require(self.condition in ("Fake","Unsupported","Controller") and row["valid"],
                    "request in a silent condition or invalid request")
            if self.strict:
                require(ref in self.expected and abs(amplitude-min(.45,.08+.37*anchor["proxy"])) <= .000002,
                        "unexpected request or intensity")
            require(ref not in self.requests, "duplicate request")
            self.requests[ref] = amplitude
            return
        require(ref in self.requests and ref not in self.received, "missing request or repeated receipt")
        require(amplitude == self.requests[ref], "receipt differs from request")
        require(row["valid"] == (event in {"simulated","driver_ack"}), "receipt validity")
        require(event == "refused" or self.condition == "Fake" and event == "simulated"
                or self.condition == "Unsupported" and event == "unsupported"
                or self.condition == "Controller" and event != "simulated", "receipt contradicts condition")
        self.received.add(ref)


class ToolAudit:
    def __init__(self):
        self.tool = self.target = self.holder = 0
        self.released = set()

    def observe(self, row):
        obj, event, tool = row["object_id"], row["event"], row["tool_id"]
        require(tool > 0 and self.tool in (0, tool) and finite(row["gap_mm"]) and row["gap_mm"] >= 0,
                "tool metadata")
        self.tool = tool
        owner = row["handle_owner"]
        if event in {"clamp","tool_lift","unclamp"}:
            require(type(owner) is int and owner in (1,2) and row["side"] == ("left" if owner==1 else "right"),
                    "handle owner and side disagree")
        if event == "clamp":
            require(not self.target and obj > 0 and obj == row["left_tip"] == row["right_tip"]
                    and row["clamp_owner"] == obj, "invalid clamp")
            self.target, self.holder = obj, owner
            self.released.discard(obj)
        elif event == "tool_lift":
            require(obj == self.target > 0 and owner == self.holder and row["clamp_owner"] == obj,
                    "lift without an active clamp")
        elif event in {"unclamp","lost"}:
            require(obj == self.target > 0 and row["clamp_owner"] == 0, "unmatched detachment")
            if event == "unclamp":
                require(owner == self.holder, "handle changed during release")
                self.released.add(obj)
            else:
                require(not row["valid"], "loss marked successful")
            self.target = self.holder = 0
        elif event in {"tool_release","tool_grab","reset"}:
            # The runtime may log the handle change immediately before T.lost.
            # Any outstanding placement must be disqualified on either edge.
            self.released.clear()
            self.holder = 0
            if event == "reset":
                self.target = 0


class JawAudit:
    """Keep the clamp's original side through handle release, reassignment and loss."""
    def __init__(self, start):
        require(type(start["jaw_v"]) is int and start["jaw_v"] == 1
                and type(start.get("jaw_tool")) is int and start["jaw_tool"] > 0, "jaw metadata")
        self.tool = start["jaw_tool"]
        self.grip = self.holder = "none"
        self.change_step = self.invalidated = self.loss = self.pending = None

    def observe(self, row):
        module, event, step = row["module"], row["event"], row["step"]
        obj, side = row["object_id"], row["side"]
        if self.pending:
            require(self.pending[0] == step, "tool loss without same-step object loss")
        if self.invalidated is not None:
            require(step == self.invalidated, "handle changed without releasing target")
        if module == "O":
            if self.pending and obj == self.pending[1] and event in ("slip","lost"):
                require((step,obj,side) == self.pending and row["tool_id"] == self.tool, "wrong loss actor")
                self.pending = None
            return
        if module == "H":
            if event != "observation" or row["zone"] < 6:
                return
            require(row["tool_id"] == self.tool, "foreign jaw")
            if row["reason"] == "drop":
                require(self.loss == (step,obj,side) and self.pending is None, "orphan jaw drop")
            if row["valid"]:
                require(side == self.grip and side != "none" and self.change_step != step,
                        "jaw contact without a continuous grip")
            return
        require(row["tool_id"] == self.tool, "wrong tool")
        if event == "tool_grab":
            require(self.grip == "none" and side in ("left","right") and
                    row["handle_owner"] == (1 if side=="left" else 2), "invalid handle acquisition")
            self.grip = side
            self.change_step = step
        elif event == "tool_release":
            require(self.grip == side != "none", "handle released by wrong hand")
            self.grip = "none"
            self.change_step = step
            if self.holder != "none":
                self.invalidated = step
        elif event in ("clamp","tool_lift","unclamp"):
            require(side == self.grip != "none" and self.invalidated is None, "stale grip")
            if event == "clamp":
                self.holder = side
            elif event == "unclamp":
                self.holder = "none"
        elif event == "lost":
            require(side == self.holder != "none", "tool loss credited to wrong hand")
            self.pending = self.loss = (step,obj,side)
            self.holder = "none"
            self.invalidated = None
        elif event == "reset":
            self.grip = self.holder = "none"

    def finish(self):
        require(self.invalidated is None and self.pending is None, "missing loss evidence")


class ObjectAudit:
    """Check hand ownership without changing the scoring policy of legacy logs."""
    def __init__(self, strict):
        self.strict = strict
        self.grabbed = {}
        self.lifted = set()
        self.released = {}
        self.placed = set()
        self.handoffs = 0
        self.expected = None
        self.acquisitions = []
        self.totals = dict(wrong=None, extra=None, switches=None)
        self.summaries = {}
        self.depths = {}

    def metrics(self, row):
        obj = row["object_id"]
        for key, previous in self.totals.items():
            if key not in row:
                continue
            value = row[key]
            require(type(value) is int and value >= (previous or 0), f"invalid cumulative {key}")
            self.totals[key] = value
        if obj == 0 or "peak_m" not in row:
            return
        peak, steps = row["peak_m"], row.get("penetration_steps")
        old_peak, old_steps = self.depths.get(obj, (None, 0))
        require((peak is None and old_peak is None or finite(peak) and peak >= (old_peak or 0))
                and type(steps) is int and steps >= old_steps
                and (steps == 0 or peak is not None and peak > 0), "inconsistent penetration history")
        self.depths[obj] = (peak, steps)
        if row["event"] == "reset":
            self.summaries[obj] = dict(object_id=obj, placed=row.get("placed"), drops=row.get("drops"),
                    peak_m=peak, penetration_steps=steps if peak is not None else None)

    def observe(self, row, tools):
        obj, event, side = row["object_id"], row["event"], row["side"]
        self.metrics(row)
        person = {"left":1, "right":2, "none":0}[side]
        receiving = self.expected is not None
        if receiving:
            require(event == "grab" and (row["step"],obj,person) == self.expected,
                    "missing same-step handoff or wrong recipient")
            self.expected = None
            self.handoffs += 1
        if event == "reset":
            self.grabbed.pop(obj,None)
            return
        if event == "lost" and obj == 0:
            return
        if event not in {"grab","lift","release","lost","slip","placed"}:
            return
        if self.strict:
            require(person != 0, "missing hand attribution")
            owner = (3 if tools.target == obj else person) if event in {"grab","lift"} else 0
            require(type(row.get("owner")) is int and row["owner"] == owner, "owner disagrees with event")
            if owner == 3:
                require(person == tools.holder, "tool target credited to wrong hand")
            require(type(row.get("handoff_to")) is int and
                    (row["handoff_to"] == 0 or event == "release" and row["handoff_to"] == 3-person),
                    "invalid handoff destination")
        if event == "grab":
            require(obj > 0 and obj not in self.grabbed, "duplicate drive")
            if self.strict and obj in self.released and self.released[obj][1] == row["step"]:
                require(receiving, "unmarked same-step exchange")
            self.acquisitions.append(dict(step=row["step"], object_id=obj, side=side,
                                          owner=row.get("owner"), tool_id=row["tool_id"]))
            self.grabbed[obj] = person
            self.released.pop(obj,None)
            self.lifted.discard(obj)
        elif event == "placed":
            require(obj in self.released and obj in self.lifted and obj not in self.placed and
                    obj != tools.target, "invalid score")
            require(row["tool_id"] == tools.tool and (tools.tool == 0 or obj in tools.released),
                    "placement requires an intentional release by the original tool")
            if self.strict:
                require(person == self.released[obj][0] and self.released[obj][2] is True
                        and row.get("transported") is True,
                        "invalid placement provenance")
            self.placed.add(obj)
        else:
            require(obj in self.grabbed, "unowned motion")
            if self.strict:
                require(self.grabbed[obj] == person, "activity on the wrong hand")
            if event == "lift":
                self.lifted.add(obj)
                return
            del self.grabbed[obj]
            if event == "release":
                self.released[obj] = (person,row["step"],row.get("transported"))
                if self.strict and row["handoff_to"]:
                    self.expected = (row["step"],obj,row["handoff_to"])


def archive_status(main, feedback, objects, tools):
    start, end = main[0], main[-1]
    if "archive_v" not in start:
        require(not any(r.get("reason") == "archive" for r in main), "missing archive version")
        return "unspecified", None
    require(type(start["archive_v"]) is int and start["archive_v"] == 1 and "ownership_v" in start,
            "unsupported archive format")
    require(type(start.get("object_count")) is int and start["object_count"] > 0, "object count")
    require(end["module"] == "O" and end["event"] == "reset" and end.get("reason") == "archive"
            and end["object_id"] == end["tool_id"] == 0 and end["side"] == "none" and end["valid"]
            and end["seq"] == len(main)+len(feedback), "missing final record")
    for name, stream in (("event_count",main), ("feedback_count",feedback)):
        require(type(end.get(name)) is int and end[name] == len(stream), f"incorrect {name}")
    status, reason = end.get("status"), end.get("stop_reason")
    resets = [r for r in main[1:-1] if r["module"] == "O" and r["event"] == "reset"]
    stops = [r for r in main if r["module"] == "O" and r["event"] == "lost" and r["object_id"] == 0]
    if status == "snapshot":
        require("stop_reason" in end and reason is None and not resets and not stops, "invalid snapshot")
        return status, reason
    if status == "ended":
        require(reason in ("Manual","Restart") and not stops, "unreported interruption")
    else:
        require(status == "interrupted" and reason in ("HostStop","Disabled","FocusLost","Paused","Timeout",
                "ContactDisabled","TimestepChanged","TimeStopped","SetupFailed"), "unrecognized stop")
        require(len(stops) == 1 and stops[0].get("reason") == reason and not stops[0]["valid"]
                and stops[0]["side"] == "none", "missing or contradictory interruption")
    require(not tools.target and not objects.grabbed, "unclosed ownership")
    ids = {r["object_id"] for r in resets}
    require(len(ids) == len(resets) == start["object_count"] and 0 not in ids, "missing or duplicate object summary")
    require(all(r["object_id"] == 0 or r["object_id"] in ids for r in main+feedback), "unknown object")
    losses = Counter(r["object_id"] for r in main if r["module"] == "O" and r["event"] in ("slip","lost"))
    for r in resets:
        obj = r["object_id"]
        require(r["valid"] and r["side"] == "none" and r.get("placed") is (obj in objects.placed)
                and type(r.get("drops")) is int and r["drops"] == losses[obj], "inconsistent object summary")
        require(type(r.get("penetration_steps")) is int and r["penetration_steps"] >= 0
                and "peak_m" in r and (r["peak_m"] is None or finite(r["peak_m"]) and r["peak_m"] >= 0),
                "invalid penetration summary")
    for offset, r in enumerate(reversed(resets + stops), 1):
        require(r["seq"] == end["seq"]-offset and r["step"] == end["step"], "non-terminal summary")
    return status, reason


def audit(folder):
    main = list(rows(folder/"events.jsonl", False))
    feedback = list(rows(folder/"feedback.jsonl", True))
    require(bool(main), "empty trial")
    start = main[0]
    require(start["event"] == "reset" and start["reason"] == "start" and start["step"] == 0, "missing start")
    require(start["trial_id"] and start["layout"] and start["condition"] and type(start["seed"]) is int,
            "incomplete trial metadata")
    dt = start["fixed_dt_s"]
    require(0 < dt < 1 and start["source"] in ("synthetic", "live", "replay"), "clock/source")
    require(start["input"] != "simulated" or start["source"] == "synthetic", "simulated provenance")
    require(start.get("ownership_v", 1) == 1, "unknown ownership format")
    objects = ObjectAudit("ownership_v" in start)
    seen = {}
    hints, tools = FeedbackAudit(start), ToolAudit()
    require(("jaw_v" in start) == ("jaw_tool" in start), "missing jaw metadata")
    jaws = JawAudit(start) if "jaw_v" in start else None
    last_step = -1
    counts = Counter()
    for row in sorted(main+feedback, key=lambda r:r["seq"]):
        seq, step, obj, event = row["seq"], row["step"], row["object_id"], row["event"]
        require(seq == len(seen)+1 and step >= last_step, f"gap or reversal at {seq}")
        require(all(row[k] == start[k] for k in ("trial_id","clock","source")), "mixed trial")
        require(abs(row["t_us"]-round(dt*step*1e6)) <= 1, f"time mismatch at {seq}")
        last_step = step
        seen[seq] = row
        counts[row["module"]+"."+event] += 1
        if event in {"grab","lift","release","placed","clamp","tool_lift","unclamp"}:
            require(row["valid"], f"invalid success event at {seq}")
        if row["module"] == "H":
            hints.observe(row, seen)
        elif row["module"] == "T":
            tools.observe(row)
        else:
            objects.observe(row, tools)
        if jaws:
            jaws.observe(row)
    if jaws:
        jaws.finish()
    require(objects.expected is None, "incomplete exchange")
    require(not hints.strict or hints.expected == hints.requests.keys(), "missing cue request")
    require(len(hints.requests) == len(hints.received), "unmatched requests")
    require(start["condition"] != "Off" or not feedback, "silent mode generated feedback")
    status, stop_reason = archive_status(main, feedback, objects, tools)
    return dict(status=status, stop_reason=stop_reason, last_step=last_step,
                trial_id=start["trial_id"], build=start.get("build"), source=start["source"],
                acquisitions=objects.acquisitions, last_totals=objects.totals,
                object_summaries=list(objects.summaries.values()) if objects.summaries else None,
                condition=start["condition"], layout=start["layout"], seed=start["seed"], clock=start["clock"],
                cue_decisions=dict(hints.outputs) if hints.strict else None,
                placed=sorted(objects.placed), handoffs=objects.handoffs, active_clamp=tools.target, events=dict(counts),
                rejected=[(r["step"],r.get("reason")) for r in main if not r["valid"]])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    args = parser.parse_args()
    print(json.dumps(audit(args.folder), ensure_ascii=False, indent=2))
