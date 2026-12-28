"""Audit a single NL-OTH trial from disk. No recovery by reordering an individual stream."""
import argparse
from collections import Counter, deque
from contextlib import closing
from heapq import merge
from itertools import chain, groupby
import json
import math
import struct
import sys
from pathlib import Path

EVENTS = {
    "O": set("hold_gap opening_wait opening_cancelled motion touch push grab lift release placed slip lost reset rejected".split()),
    "T": set("tool_grab tool_open tip_contact clamp tool_lift slip_warning unclamp tool_release lost reset rejected".split()),
    "H": set("observation request simulated driver_ack unsupported driver_refused cooldown refused stop".split()),
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique_fields(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate JSON field {key!r}")
        result[key] = value
    return result


def finite_number(token):
    value = float(token)
    if not math.isfinite(value):
        raise ValueError("non-finite JSON number")
    return value


def rows(path, feedback):
    previous = 0
    with path.open(encoding="utf-8-sig") as source:
        for line_no, text in enumerate(source, 1):
            where = f"{path.name} line {line_no}"
            try:
                row = json.loads(text, object_pairs_hook=unique_fields, parse_float=finite_number,
                                 parse_constant=finite_number)
            except ValueError as exc:
                raise ValueError(f"{where}: {exc}") from exc
            require(isinstance(row,dict), where+" expected object")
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
        self.version = start.get("feedback_v")
        self.strict = "feedback_v" in start
        if self.strict:
            require(type(self.version) is int and self.version in (1,2,3,4), "unknown feedback format")
        self.stop = None
        self.lifecycle = "feedback_stop_v" in start
        if self.lifecycle:
            require(type(start["feedback_stop_v"]) is int and start["feedback_stop_v"]==1
                    and self.strict and "frame_v" in start and self.condition!="Off", "feedback stop metadata")
        self.observed = set()
        self.confirmed = set()
        self.region_tools = {}
        self.anchors = {}
        self.hand_gaps = {}
        self.drop_sources = {} if self.strict and "departure_v" in start else None
        self.interleaved = False
        self.requests = {}
        self.received = set()
        self.expected = set()
        self.recent = {}
        self.outputs = Counter()

    def in_cooldown(self, steps):
        if self.version == 1:
            return steps*self.dt < .18
        if steps <= 0:
            return True
        # Match the C# single-precision step at an exact boundary only.
        boundary = .18/steps
        single, = struct.unpack("f", struct.pack("f", boundary))
        return self.dt < boundary and self.dt != single

    def slip_support(self, row, witness):
        keys = ("slip_observed_mask","slip_memory_mask")
        if self.version!=4 or row["reason"]!="slip" or witness is None:
            require(all(k not in row for k in keys), "unexpected slip continuity masks")
            return
        observed, memory = (row.get(k) for k in keys)
        require(all(type(m) is int and 0 <= m < 256 for m in (observed,memory)),
                "invalid slip continuity masks")
        candidates = observed | memory
        require(candidates and not (observed & memory) and not (candidates & (1<<row["zone"])),
                "conflicting slip continuity masks")
        for zone in range(8):
            if candidates & (1<<zone):
                require((row["side"],row["object_id"],row["tool_id"],zone,"slip") in self.confirmed,
                        "unconfirmed supporting region")
        preferred = observed or memory
        require(witness == (preferred & -preferred).bit_length()-1 and
                ("prior_slip_missing" in row) == (observed==0), "incorrect slip continuity priority")

    def decision(self, row):
        reason, gap = row["reason"], row["gap_m"]
        require(row.get("algorithm") == "gap-v1" and type(row.get("held")) is bool,
                "invalid contact model")
        require(reason in ("first","stable","slip","release","drop","invalid"), "unknown cue")
        key = (row["side"],row["object_id"],row["zone"],reason)
        require(key not in self.observed, "duplicate zone cue")
        self.observed.add(key)
        witness = row.get("continued_from")
        if self.version in (3,4):
            require("continued_from" in row, "missing continuity evidence")
        if "prior_slip_missing" in row:
            require(row["prior_slip_missing"] is True and reason=="slip" and witness is not None,
                    "invalid slip memory")
        if witness is not None:
            require(self.version in (3,4) and type(witness) is int and 0 <= witness <= 7
                    and witness != row["zone"] and row["valid"] and reason in ("first","stable","slip")
                    and (row["side"],row["object_id"],row["tool_id"],witness,reason) in self.confirmed,
                    "unconfirmed supporting region")
            require(row["output"]=="continuing", "inconsistent continuity evidence")
        self.slip_support(row,witness)
        if not row["valid"]:
            require(reason in ("drop","invalid") and (gap is None or finite(gap) and gap <= -.002),
                    "missing contact marked as measured")
            return "no_data"
        require(reason != "invalid" and finite(gap) and gap >= -.002000001, "invalid gap")
        # Float conversions in the engine can shift the last decimal place.
        if reason=="first":
            require(gap<=.001000001, "first cue outside entry gap")
        if reason in ("slip","stable"):
            require(row["held"] and gap<=.002500001, "cue without a held contact")
        if reason=="slip":
            require(finite(row.get("slip_m")) and row["slip_m"]>=.001799999, "missing slip onset")
        proxy = max(0, min(1, (.002-gap)/.004 + (.18 if row["held"] else 0)))
        require(abs(row["proxy"]-proxy) <= .000002, "proxy disagrees with gap and hold")
        if reason == "release":
            return "silent"
        if self.condition == "Visual":
            return "visual"
        key = (row["side"],row["object_id"],reason)
        if key in self.recent and self.in_cooldown(row["step"]-self.recent[key]):
            return "cooldown"
        if witness is not None:
            require(key in self.recent, "continuation without initial request")
            return "continuing"
        self.recent[key] = row["step"]
        self.expected.add(row["seq"])
        return "request"

    def finish_step(self):
        # Every request and receipt references an observation in this physics step.
        # The cooldown table spans steps, the reference table does not.
        require(not self.strict or self.expected == self.requests.keys(), "missing cue request")
        require(len(self.requests) == len(self.received), "unmatched requests")
        # A hand may change on the recovery step. Any reported loss
        # belongs to the outgoing hand, with no measured contact at loss.
        if self.hand_gaps:
            for row in self.anchors.values():
                side = self.hand_gaps.get(row["object_id"])
                if side is None or row["reason"]!="drop" or row["zone"]>=6:
                    continue
                require(row["side"]==side and row["valid"] is False and row.get("held") is False
                        and all(k in row and row[k] is None for k in ("proxy","gap_m","slip_m","x","y","z")),
                        "hand gap drop has wrong side or measurements")
            self.hand_gaps.clear()
        if self.drop_sources is not None:
            # Multiple patches can describe one departure. Never require
            # a cue for an unobserved patch or after feedback has stopped.
            for row in self.anchors.values():
                if row["reason"]=="drop":
                    source = (row["object_id"],row["side"],row["tool_id"],row["zone"]>=6)
                    require(source in self.drop_sources and self.drop_sources[source]<row["seq"],
                            "drop without matching departure")
                    require(not row["held"], "departing patch still marked held")
            self.drop_sources.clear()
        require(not self.interleaved, "interleaved feedback transaction")
        # Commit observations together. A region read earlier in this same
        # step cannot establish or erase the preceding step's evidence.
        if self.version in (3,4):
            patches = {}
            for row in self.anchors.values():
                side, obj, zone, tool = row["side"], row["object_id"], row["zone"], row["tool_id"]
                region = (side,obj,zone)
                previous = self.region_tools.get(region)
                if previous is not None and previous[0]!=tool:
                    # One patch can produce multiple cues but only one
                    # tool binding per step. Retire the old binding after
                    # all continuations have read the previous step.
                    require(previous[1]!=row["step"], "conflicting region tools")
                    for cue in ("first","stable","slip"):
                        self.confirmed.discard((side,obj,previous[0],zone,cue))
                if self.version==4 and self.lifecycle:
                    # Observe consumes a patch once per step. Only a new touch
                    # or stable hold can be followed by slip on that same sample.
                    prior = patches.get(region)
                    if prior is not None:
                        require(prior["reason"] in ("first","stable") and row["reason"]=="slip",
                                "conflicting patch observations or cue order")
                        require(all(prior.get(k)==row.get(k) for k in
                                    ("valid","held","gap_m","slip_m","proxy","x","y","z")),
                                "patch observations disagree on one sample")
                    patches[region] = row
                self.region_tools[region] = (tool,row["step"])
                target = (side,obj,tool,zone)
                reason = row["reason"]
                if reason in ("invalid","release","drop","first"):
                    for cue in ("stable","slip"):
                        self.confirmed.discard((*target,cue))
                    if not row["valid"] or row["gap_m"] > .002500001:
                        self.confirmed.discard((*target,"first"))
                if reason in ("first","stable","slip"):
                    self.confirmed.add((*target,reason))
        self.observed.clear()
        self.anchors.clear()
        self.expected.clear()
        self.requests.clear()
        self.received.clear()

    def observe(self, row):
        event = row["event"]
        require(self.stop is None, "feedback after stop")
        if event=="stop":
            require(self.lifecycle and row["side"]=="none" and row["object_id"]==row["tool_id"]==0
                    and row["valid"] and row.get("reason") in ("TrackingLeft","TrackingRight","TrackingBoth",
                    "StaleFrame","User","Disconnected","TrialEnd"), "invalid feedback stop")
            require("measurement" in row and "latency_us" in row and
                    all(row.get(k) is None for k in (
                        "measurement","latency_us","source_seq","amplitude","proxy","zone","held",
                        "gap_m","slip_m","x","y","z","output","continued_from","prior_slip_missing",
                        "slip_observed_mask","slip_memory_mask")),
                    "stop must not carry feedback intensity or measurements")
            self.stop = dict(step=row["step"],seq=row["seq"],reason=row["reason"])
            return
        require(row["measurement"] is None and row["latency_us"] is None,
                "unverified force or latency")
        if self.strict:
            require(row["side"] in ("left","right") and row["object_id"] > 0
                    and type(row.get("zone")) is int and 0 <= row["zone"] <= 7
                    and row.get("latency_basis") == "no_sensor_clock", "invalid feedback target or clock")
        if event == "observation":
            self.anchors[row["seq"]] = row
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
        anchor = self.anchors.get(ref)
        require(anchor and anchor["event"] == "observation" and anchor["valid"] and
                all(anchor[k] == row[k] for k in ("step","object_id","tool_id","side","zone","reason")),
                "orphan feedback")
        # The v4 observer writes observation, request and synchronous
        # receipt together. Another region cannot intervene, even in cooldown.
        if self.lifecycle and self.version==4:
            self.interleaved |= row["seq"]!=ref+(1 if event=="request" else 2)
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
        if "tip_batch" in row:
            require(type(row["tip_batch"]) is bool and type(row.get("left_tip")) is int
                    and type(row.get("right_tip")) is int, "invalid tip sample")
            if not row["tip_batch"]:
                require(row["left_tip"] == row["right_tip"] == 0 and
                        event not in {"clamp","tool_lift","unclamp"}, "stale jaw contacts")
        owner = row["handle_owner"]
        if event in {"clamp","tool_lift","unclamp"}:
            require(type(owner) is int and owner in (1,2) and row["side"] == ("left" if owner==1 else "right"),
                    "handle owner and side disagree")
        if event == "clamp":
            require(not self.target and obj > 0 and obj == row["left_tip"] == row["right_tip"]
                    and row["clamp_owner"] == obj, "invalid clamp")
            self.target, self.holder = obj, owner
            self.released.discard(obj)
        elif event == "slip_warning":
            require(row["valid"] and row.get("reason")=="rising_slip" and row.get("tip_batch") is True
                    and row.get("handle_opening") is False and obj==self.target==row["clamp_owner"]>0
                    and obj==row["left_tip"]==row["right_tip"] and owner==self.holder
                    and row["side"]==("left" if owner==1 else "right") and finite(row.get("slip_m"))
                    and row["slip_m"]>=.0009, "invalid slip warning")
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
        self.change_step = self.invalidated = self.loss = self.pending = self.gap_step = None
        self.detachments = self.detached = None
        self.target = 0
        self.receiver = None
        self.clamp_step = self.last_cancel = None
        self.tip_changes = deque(maxlen=3)
        self.held_slip = start.get("jaw_slip_v")==2
        self.slip_targets = "jaw_slip_v" in start
        if self.slip_targets:
            require(type(start["jaw_slip_v"]) is int and start["jaw_slip_v"] in (1,2) and
                    "jaw_detach_v" in start, "jaw slip metadata")
        if self.held_slip:
            require("feedback_v" in start, "missing jaw feedback version")
        self.claims = "jaw_claim_v" in start
        # The tweezers layout uses miniature erasers. Unlike the fruit in
        # the tongs layout these remain tool-only after the release step.
        self.miniatures = {r["id"] for r in start.get("settle_rules",[])
                           if self.claims and self.tool==302 and r["form"]=="Eraser"}
        if self.claims:
            require(type(start["jaw_claim_v"]) is int and start["jaw_claim_v"]==1 and
                    "jaw_detach_v" in start, "jaw claim metadata")
        if "jaw_detach_v" in start:
            require(type(start["jaw_detach_v"]) is int and start["jaw_detach_v"]==1 and
                    "jaw_contact_v" in start and "departure_v" in start, "jaw detachment metadata")
            self.detachments = []

    def check_detachment(self, row):
        event, reason = row["event"], row.get("reason")
        require(("slip_target" in row)==(self.slip_targets and event in ("lost","unclamp")),
                "missing or unexpected jaw slip target")
        flags = ("pinching","joint_broken","reserved")
        claims = ("left_reserved","right_reserved","tether_reserved")
        if not self.claims or event not in ("unclamp","lost"):
            require(not any(k in row for k in claims), "unexpected jaw claims")
        if self.detachments is None or event not in ("unclamp","lost"):
            require(not any(k in row for k in flags), "unversioned jaw detachment")
            return
        require(all(type(row.get(k)) is bool for k in flags+("grip_fresh","handle_opening","tip_batch"))
                and all(k in row for k in PlateAudit.contact_fields+("slip_m",)), "missing detachment evidence")
        left, right = row["left_tip"], row["right_tip"]
        reserved_ids = None
        if self.claims:
            # The prior tether can still be occupied with neither tip visible.
            # A tip on another occupied prop must not imply a claim on this one.
            require(all(type(row.get(k)) is bool for k in claims), "missing jaw claims")
            occupied = {}
            for obj,key in zip((left,right,row["object_id"]),claims):
                require((obj>0 or not row[key]) and (obj not in occupied or occupied[obj]==row[key]),
                        "contradictory jaw claims")
                occupied[obj] = row[key]
            reserved_ids = sorted(obj for obj,bound in occupied.items() if bound)
            require(row["reserved"]==bool(reserved_ids), "jaw claims disagree with reservation")
            require(not row["pinching"] or self.invalidated is None, "stale pinch during grip change")
        require((left>0 or row["left_dot"] is None) and (right>0 or row["right_dot"] is None)
                and (left==right>0 or all(row[k] is None for k in ("contact_span_m","max_tip_depth_m","slip_m"))),
                "geometry without matching jaw contacts")
        owner = row.get("handle_owner")
        require(type(owner) is int and owner=={"none":0,"left":1,"right":2}[self.grip],
                "detachment handle disagrees with grip")
        if self.slip_targets:
            target, slip = row["slip_target"], row["slip_m"]
            require((target is None)==(slip is None), "incomplete jaw slip reference")
            if target is not None:
                require(type(target) is int and target==left==right==row["object_id"] and
                        row["tip_batch"] and row["grip_fresh"] and not row["handle_opening"] and
                        self.change_step!=row["step"] and self.grip==row["side"]!="none" and
                        all(finite(row[k]) and .75<=row[k]<=1.000001 for k in ("left_dot","right_dot")) and
                        finite(slip) and slip>=0, "jaw slip belongs to a different contact")
        # Mirror Clamp.Tick in precedence order. A cancelled command alone
        # does not prove that the user successfully opened the jaws.
        if not row["grip_fresh"]:
            failure = "tracking"
        elif not owner:
            failure = "handle_lost"
        elif self.invalidated is not None:
            failure = "grip_changed"
        elif row["joint_broken"]:
            failure = "joint_lost"
        elif row["handle_opening"]:
            failure = "handle_opening"
        elif row["reserved"]:
            failure = "owned"
        elif not row["tip_batch"]:
            failure = "no_batch"
        elif min(row["left_tip"],row["right_tip"])<=0:
            failure = "no_pair"
        elif row["left_tip"]!=row["object_id"] or row["right_tip"]!=row["object_id"]:
            failure = "different_targets"
        else:
            failure = PlateAudit.contact_failure(row,self.tool)
        if failure:
            require(event=="lost" and reason==failure, "incorrect jaw loss reason")
        else:
            require(event=="unclamp" and reason=="open" and not row["pinching"], "unverified jaw release")
        self.detached = row
        self.detachments.append(dict(step=row["step"], object_id=row["object_id"], side=row["side"],
                tool_id=self.tool, outcome=event, reason=reason, pinching=row["pinching"],
                slip_target=row.get("slip_target"),slip_m=row["slip_m"] if self.slip_targets else None,
                handle_owner=owner, reserved=row["reserved"], reserved_ids=reserved_ids,
                tether_reserved=row.get("tether_reserved"),
                left_reserved=row.get("left_reserved"),right_reserved=row.get("right_reserved")))

    def record_tip_change(self, row):
        require("tip_batch" in row and "handle_opening" in row, "missing tip contact evidence")
        left, right = row["left_tip"], row["right_tip"]
        # ToolDesk emits one change after collecting both tips. An ambiguous
        # tip is negative, while zero denotes no target on that tip.
        target = left if left==right and left>0 else 0
        require(row["object_id"]==target and row["valid"]==(left>=0 and right>=0)
                and (not self.tip_changes or self.tip_changes[-1]["step"]<row["step"]),
                "inconsistent tip contact change")
        require(self.clamp_step!=row["step"], "tip contact after same-step clamp")
        self.tip_changes.append(row)

    def check_clamp_dwell(self, row):
        # Opening and rejected input reset the pending closure even if the
        # target never moves and neither tip emits another change event.
        require(self.last_cancel is None or row["step"]-self.last_cancel>=3,
                "jaw cancellation interrupted clamp dwell")
        # Clamp.Tick needs three consecutive opposed samples. Change records
        # are sparse, so reject contradictions without inventing missing rows.
        for batch in self.tip_changes:
            if 0 <= row["step"]-batch["step"] < 3:
                require(batch["tip_batch"] and not batch["handle_opening"] and
                        batch["side"]==row["side"] and batch["handle_owner"]==row["handle_owner"] and
                        batch["left_tip"]==batch["right_tip"]==row["object_id"],
                        "tip contact interrupted clamp dwell")

    def check_tip(self, row):
        # Change events are sparse. Use only batches explicitly reported at
        # the observation step or the preceding dwell sample. Never fill a gap.
        if self.held_slip and row["valid"]:
            first = row["reason"]=="first"
            if first and self.change_step is not None:
                require(row["step"]>=self.change_step+2, "tip contact inherited across rebind")
            field = "left_tip" if row["zone"]==6 else "right_tip"
            for batch in self.tip_changes:
                age = row["step"]-batch["step"]
                if age==0 or (first and age==1):
                    require(batch["tip_batch"] and batch[field]==row["object_id"] and
                            batch["side"]==row["side"] and not batch["handle_opening"],
                            "tip contact disagrees with observed target or dwell")
        # Detachment rows have same-step tip IDs and face normals. Old logs
        # without those fields do not establish which tip was in contact.
        edge = self.detached
        if edge is None or edge["step"]!=row["step"]:
            return
        require(row.get("held") is False, "jaw tip still held after detachment")
        if self.held_slip and edge["event"]=="lost" and row["object_id"]==edge["object_id"]:
            require(row["reason"]!="release", "release cue on jaw loss")
        if row["gap_m"] is None:
            require(all(row.get(k) is None for k in ("slip_m","x","y","z")),
                    "missing jaw tip carries measurements")
            return
        prefix = "left" if row["zone"]==6 else "right"
        dot = edge[prefix+"_dot"]
        require(edge["grip_fresh"] and not edge["handle_opening"] and self.change_step!=row["step"]
                and self.grip==row["side"]!="none" and edge["tip_batch"]
                and edge[prefix+"_tip"]==row["object_id"] and finite(dot) and .75<=dot<=1.000001,
                "jaw tip not supported by working face")
        if edge["left_tip"]!=edge["right_tip"]:
            require(row.get("slip_m") is None, "unpaired jaw tip reports slip")
        if self.slip_targets and row.get("slip_m") is not None:
            require(row["object_id"]==edge["slip_target"] and finite(row["slip_m"])
                    and row["slip_m"]==edge["slip_m"], "jaw tip slip differs from detachment")

    def observe(self, row):
        module, event, step = row["module"], row["event"], row["step"]
        obj, side = row["object_id"], row["side"]
        receiving = self.receiver is not None
        if receiving:
            require(module=="T" and event=="tool_grab" and (step,row.get("handle_owner"))==self.receiver,
                    "missing same-step handle recipient")
            self.receiver = None
        if self.pending:
            require(self.pending[0] == step, "tool loss without same-step object loss")
        if self.invalidated is not None:
            require(step == self.invalidated, "handle changed without releasing target")
        if module == "O":
            if event=="grab" and obj in self.miniatures:
                require(row["owner"]==3, "miniature hand takeover")
            if self.pending and obj == self.pending[1] and event in ("slip","lost"):
                require((step,obj,side) == self.pending and row["tool_id"] == self.tool, "wrong loss actor")
                if self.detachments is not None:
                    require(row.get("release_signal") is False, "lost target claims a verified unclamp")
                    if row.get("step_gap") is True:
                        self.gap_step = step
                if self.claims:
                    require(row.get("bound_after") is self.detachments[-1]["tether_reserved"],
                            "jaw claim contradicts object binding")
                    require(self.tool!=302 or row.get("next_owner")==0, "miniature hand takeover")
                self.pending = None
            return
        if module == "H":
            if event != "observation":
                return
            if row["zone"] < 6:
                # An unheld hand may touch the clamped object. A confirmed
                # hold would give that object two drivers in the same step.
                if self.held_slip and obj==self.target:
                    require(not row["held"], "hand cue without ownership")
                return
            require(row["tool_id"] == self.tool, "foreign jaw")
            # JawFeedback cannot establish either tip's continuity on this step.
            if step == self.gap_step:
                require(row["valid"] is False and row["reason"] in ("drop","invalid")
                        and row.get("held") is False and all(k in row and row[k] is None
                        for k in ("gap_m","slip_m","proxy","x","y","z")), "jaw gap carries contact evidence")
            self.check_tip(row)
            if self.held_slip and row.get("held"):
                # The attachment step has an approach delta only. A later
                # observation must still refer to the active tool target.
                require(obj==self.target>0 and side==self.holder and self.clamp_step is not None,
                        "jaw cue outside current hold")
                age = step-self.clamp_step
                slip = row.get("slip_m")
                require(slip is None or age>=1 and finite(slip) and 0<=slip<=.003000001,
                        "jaw displacement outside current hold")
                if row["reason"]=="stable":
                    require(age>=2, "early jaw stability")
            if row["reason"] == "drop":
                require(self.loss == (step,obj,side) and self.pending is None, "orphan jaw drop")
            if row["valid"]:
                require(side == self.grip and side != "none" and self.change_step != step,
                        "jaw contact without a continuous grip")
            return
        require(row["tool_id"] == self.tool, "wrong tool")
        if event in ("unclamp","lost") and "reason" in row:
            require((event=="unclamp")==(row["reason"]=="open"), "conflicting jaw outcome and cause")
        self.check_detachment(row)
        opening = row.get("handle_opening",False)
        require(type(opening) is bool, "invalid hand opening flag")
        if opening:
            require(event not in ("clamp","unclamp","tool_lift"), "opening hand cannot drive jaws")
        if event == "lost" and row.get("reason") == "handle_opening":
            require(opening, "missing opening evidence")
        if self.held_slip and event=="tip_contact":
            self.record_tip_change(row)
        if self.held_slip and event in ("tool_open","rejected"):
            # ToolDesk reports the new reason after Tick and any detachment.
            # A slider opening after unclamp is legal, but not during a hold.
            require(not self.target and self.clamp_step!=step, "jaw cancellation during active clamp")
            owner = row.get("handle_owner")
            require(obj==0 and type(row.get("clamp_owner")) is int and row["clamp_owner"]==0 and
                    side==self.grip!="none" and type(owner) is int and owner==(1 if side=="left" else 2)
                    and row["valid"] is (event=="tool_open"), "inconsistent jaw cancellation")
            self.last_cancel = step
        if self.claims and event in ("tool_release","tool_grab"):
            owner = row.get("handle_owner")
            require(obj==0 and row["valid"] and type(owner) is int and owner in (0,1,2) and
                    type(row.get("clamp_owner")) is int and row["clamp_owner"]==self.target,
                    "incorrect clamp at handle transition")
            if event=="tool_release" and owner:
                self.receiver = step,owner
            if event=="tool_grab" and self.change_step==step:
                require(receiving, "wrong handle recipient")
        if self.held_slip and event=="slip_warning":
            require(self.clamp_step is not None and step>=self.clamp_step+2,
                    "early jaw trend")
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
                if self.held_slip:
                    self.check_clamp_dwell(row)
                self.clamp_step = step
                self.holder = side
                self.target = obj
            elif event == "unclamp":
                self.holder = "none"
                self.target = 0
        elif event == "lost":
            require(side == self.holder != "none", "tool loss credited to wrong hand")
            self.pending = self.loss = (step,obj,side)
            self.target = 0
            self.holder = "none"
            self.invalidated = None
        elif event == "reset":
            self.grip = self.holder = "none"

    def finish(self):
        require(self.invalidated is None and self.pending is None and self.receiver is None, "missing loss evidence")


class PlateAudit:
    """Reconcile completed jaw transitions with object events from the same fixed step."""
    pairs = {"clamp":"grab", "tool_lift":"lift", "unclamp":"release"}
    contact_fields = ("grip_fresh","left_dot","right_dot","contact_span_m","max_tip_depth_m")
    spans_mm = {301:30,302:14}

    def __init__(self, start):
        require(type(start["plate_v"]) is int and start["plate_v"] == 1
                and "jaw_v" in start and "ownership_v" in start, "plate metadata")
        self.tool = start["jaw_tool"]
        self.contact = "jaw_contact_v" in start
        if self.contact:
            require(type(start["jaw_contact_v"]) is int and start["jaw_contact_v"]==1
                    and self.tool in self.spans_mm, "unknown jaw contact format or tool")
        self.clamp_step = self.lift_step = None
        self.pending = []
        self.waiting = {}
        self.routes = []

    @classmethod
    def contact_failure(cls, row, tool):
        if not all(finite(row.get(k)) and .75<=row[k]<=1.000001 for k in ("left_dot","right_dot")):
            return "wrong_face"
        # Allow only float conversion error at the millimetre boundaries.
        span, gap = cls.spans_mm[tool], row["gap_mm"]
        if not (span-.45001<=gap<=span+1.20001 and finite(row.get("contact_span_m"))
                and abs(row["contact_span_m"]*1000-gap)<=2.00001):
            return "spacing"
        if not (finite(row.get("max_tip_depth_m")) and 0<=row["max_tip_depth_m"]<=.002000001):
            return "penetration"
        if not (finite(row.get("slip_m")) and 0<=row["slip_m"]<=.003):
            return "slip"
        return None

    def check_contact(self, row):
        if self.contact:
            require(row.get("grip_fresh") is True and self.contact_failure(row,self.tool) is None,
                    "invalid jaw contact at transition")
        else:
            require(not any(k in row for k in self.contact_fields), "unversioned jaw contact")
            span = self.spans_mm.get(self.tool)
            if span is not None:
                require(span-.45001<=row["gap_mm"]<=span+1.20001, "jaw opening outside contact range")

    def observe(self, row):
        step, obj, event = row["step"], row["object_id"], row["event"]
        if self.pending:
            require(step == self.pending[0][0], "missing same-step plate evidence")
        if row["module"] == "T":
            if event in ("tool_release","tool_grab","reset"):
                self.waiting.clear()
            if event=="slip_warning":
                require(self.contact, "missing warning contact metadata")
                self.check_contact(row)
                return
            if event not in self.pairs:
                return
            self.check_contact(row)
            require(row.get("tip_batch") is True and row["left_tip"] == row["right_tip"] == obj
                    and finite(row.get("slip_m")) and 0 <= row["slip_m"] <= .003,
                    "missing or conflicting plate contacts")
            if event == "clamp":
                self.clamp_step, self.lift_step = step, None
            if event == "tool_lift":
                require(self.lift_step is None, "duplicate tool lift")
                self.lift_step = step
            self.pending.append((step, obj, row["side"], self.pairs[event]))
            return
        if row["module"] != "O":
            return
        if event == "grab":
            self.waiting.pop(obj, None)
        if event == "placed":
            route = self.waiting.pop(obj, None)
            require(route is not None and route["side"] == row["side"] and row["tool_id"] == self.tool,
                    "placement without a continuous rim crossing")
            # A supported release can itself be the first stable observation.
            require(type(row.get("stable_steps")) is int and row["stable_steps"] == 16
                    and step - route["release_step"] + 1 >= row["stable_steps"], "premature plate credit")
            route["placed_step"] = step
            return
        if event not in ("grab","lift","release"):
            return
        matched = bool(self.pending) and self.pending[0][1] == obj
        if not matched:
            require(row.get("owner") != 3 and "outside_step" not in row and "inside_step" not in row,
                    "orphan plate transition")
            return
        require(self.pending.pop(0) == (step, obj, row["side"], event) and row["tool_id"] == self.tool,
                "plate transition mismatch")
        if event != "release":
            return
        require("outside_step" in row and "inside_step" in row and not row["handoff_to"], "missing rim evidence")
        outside, inside = row["outside_step"], row["inside_step"]
        crossing = outside is not None or inside is not None
        require(row.get("transported") is crossing, "transport disagrees with rim evidence")
        if crossing:
            require(type(outside) is int and type(inside) is int and self.lift_step is not None
                    and self.clamp_step <= self.lift_step <= outside < inside < step, "invalid rim chronology")
        route = dict(object_id=obj, tool_id=self.tool, side=row["side"], clamp_step=self.clamp_step,
                     lift_step=self.lift_step, outside_step=outside, inside_step=inside,
                     release_step=step, placed_step=None)
        self.routes.append(route)
        if crossing:
            self.waiting[obj] = route

    def finish(self):
        require(not self.pending, "incomplete plate evidence")


class ObjectAudit:
    """Check hand ownership without changing the scoring policy of legacy logs."""
    def __init__(self, start):
        self.strict = "ownership_v" in start
        self.rules = self.rest_rules(start)
        self.placements = [] if self.rules is not None else None
        self.grabbed = {}
        self.lifted = set()
        self.released = {}
        self.placed = set()
        self.handoffs = 0
        self.expected = None
        self.acquisitions = []
        self.drivers = {}
        self.opening = "opening_v" in start
        self.dt = start["fixed_dt_s"]
        if self.opening:
            require(type(start["opening_v"]) is int and start["opening_v"]==1 and "departure_v" in start,
                    "opening metadata")
        self.following = None
        self.departed_at = {}
        self.departures = None
        if "departure_v" in start:
            require(type(start["departure_v"]) is int and start["departure_v"]==1 and
                    "archive_v" in start and self.strict, "departure metadata")
            self.departures = []
        self.totals = dict(wrong=None, extra=None, switches=None)
        self.summaries = {}
        self.depths = {}
        self.selection_counts = Counter()
        self.had_clamp = False
        self.waits = None
        self.wait_edges = {}
        if "wait_v" in start:
            require(type(start["wait_v"]) is int and start["wait_v"]==1 and
                    self.rules and self.opening, "wait metadata")
            self.waits = {}
        self.retained_missing = None
        self.resumed = {}
        if "hold_gap_v" in start:
            require(type(start["hold_gap_v"]) is int and start["hold_gap_v"]==1 and
                    self.waits is not None, "hold gap metadata")
            self.retained_missing = Counter()
        self.departure_missing = None
        if "departure_gap_v" in start:
            require(type(start["departure_gap_v"]) is int and start["departure_gap_v"]==1 and
                    self.retained_missing is not None, "departure gap metadata")
            self.departure_missing = Counter()
        self.motion = None
        self.motion_tool = start.get("jaw_tool",0)
        if "motion_v" in start:
            require(type(start["motion_v"]) is int and start["motion_v"]==1 and
                    self.rules and self.departures is not None, "motion metadata")
            self.motion = {}

    @staticmethod
    def rest_rules(start):
        require(("settle_v" in start) == ("settle_rules" in start), "incomplete settling metadata")
        if "settle_v" not in start:
            return None
        rules = start["settle_rules"]
        require(type(start["settle_v"]) is int and start["settle_v"]==1 and "archive_v" in start
                and isinstance(rules,list) and len(rules)==start.get("object_count"), "settling metadata")
        result = {}
        for item in rules:
            require(isinstance(item,dict), "invalid settling rule")
            obj, form, steps = item.get("id"), item.get("form"), item.get("steps")
            require(type(obj) is int and obj>0 and obj not in result
                    and form in ("Cup","Block","Fruit","Eraser","Handle") and type(steps) is int
                    and steps==(20 if form=="Cup" else 16), "invalid settling rule")
            result[obj] = steps
        return result

    def check_selection(self, row):
        """A pose reference describes the request, never the winning object."""
        fields = ("selection_v","qualified","ready","leaders")
        if "reference_id" not in row and not any(k in row for k in fields):
            return
        ref = row.get("reference_id")
        require(type(ref) is int and self.rules and (ref==0 or ref in self.rules)
                and row["side"] in ("left","right"), "invalid grip reference")
        if row["event"]=="grab":
            require(row.get("owner") in (1,2) and not any(k in row for k in fields),
                    "unexpected grab evidence")
            mismatch = int(ref!=0 and ref!=row["object_id"])
            require(row.get("wrong") == (self.totals["wrong"] or 0)+mismatch, "wrong grip count disagrees with reference")
            return
        require(row["event"]=="rejected" and not row["valid"] and row["object_id"]==row["tool_id"]==0
                and all(k in row for k in fields) and type(row["selection_v"]) is int
                and row["selection_v"]==1, "invalid rejection evidence")
        reason = row.get("reason")
        qualified, ready, leaders = row["qualified"], row["ready"], row["leaders"]
        if reason in ("tracking","lost_support","invalid_candidate","duplicate_candidate","stale_step"):
            require(qualified is ready is leaders is None, "unavailable ranking must be null")
        else:
            require(type(qualified) is int and type(ready) is int and 0<=ready<=qualified<=len(self.rules)
                    and isinstance(leaders,list) and len(leaders)<=ready
                    and all(type(i) is int and i in self.rules for i in leaders)
                    and leaders==sorted(set(leaders)), "invalid selection counts or leaders")
            if reason=="retry_grip":
                require(self.had_clamp, "hand contention without an earlier tool acquisition")
            require(reason in ("no_support","retry_grip") and not qualified or reason=="dwell" and qualified and not ready
                    or reason=="ambiguous" and len(leaders)>=2, "rejection reason disagrees with ranking")
        self.selection_counts[reason]+=1

    def check_rest(self, row):
        obj, event = row["object_id"], row["event"]
        if self.rules is None:
            require(not any(k in row for k in ("placement_current","release_step","stable_from_step")),
                    "unversioned settling evidence")
            return
        if not obj:
            return
        require(obj in self.rules, "object missing from settling rules")
        needed = self.rules[obj]
        if event=="placed":
            first, release, count = row.get("stable_from_step"), row.get("release_step"), row.get("stable_steps")
            require(obj in self.released and type(release) is int and release==self.released[obj][1]
                    and type(first) is int and release<=first and type(count) is int
                    and count==needed and row["step"]-first+1==count, "settling chronology")
            self.placements.append(dict(object_id=obj, side=row["side"], release_step=release,
                    stable_from_step=first, placed_step=row["step"], stable_steps=count))
        elif event=="reset":
            current = row.get("placement_current")
            require(type(current) is bool, "missing current placement status")
            if current:
                require(obj in self.placed and obj not in self.grabbed and obj in self.released
                        and self.released[obj][2] is True and obj in self.lifted
                        and row["step"]-self.released[obj][1]+1>=needed,
                        "current placement without a completed release")
            require(obj in self.summaries, "missing settling summary")
            self.summaries[obj]["placement_current"] = current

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
        require("penetration_steps" in row, "missing penetration duration")
        peak, steps = row["peak_m"], row["penetration_steps"]
        old_peak, old_steps = self.depths.get(obj, (None, None))
        if peak is None:
            # Older writers used 0 for the counter before any valid measurement.
            require(old_peak is None and (steps is None or type(steps) is int and steps == 0),
                    "duration without a depth measurement")
            steps = None
        else:
            require(finite(peak) and peak >= (old_peak or 0) and type(steps) is int
                    and steps >= (old_steps or 0) and (steps == 0) == (peak == 0),
                    "inconsistent penetration history")
        self.depths[obj] = (peak, steps)
        if row["event"] == "reset":
            self.summaries[obj] = dict(object_id=obj, placed=row.get("placed"), drops=row.get("drops"),
                    peak_m=peak, penetration_steps=steps if peak is not None else None)

    def check_drivers(self):
        # Compare completed steps. A hand can leave one object and acquire
        # another in either event order. A jaw target is driven by the tool.
        owners = [owner for owner,_ in self.drivers.values() if owner in (1,2)]
        require(len(owners)==len(set(owners)), "multiple targets driven by the same hand")

    def check_opening(self, row, person):
        obj, event, tick = row["object_id"], row["event"], row["step"]
        if event=="hold_gap":
            previous = row.get("previous_step")
            owner, acquired = self.drivers.get(obj,(None,None))
            require(self.retained_missing is not None and owner in (1,2,3) and
                    row["valid"] and type(row.get("owner")) is int and row["owner"]==owner and
                    self.grabbed.get(obj)==person and row["tool_id"]==self.motion_tool and
                    type(previous) is int and max(acquired,self.resumed.get(obj,0),
                    self.wait_edges.get(obj,0),(self.motion or {}).get(obj,0))<=previous<tick-1
                    and not any(k in row for k in ("x_m","y_m","z_m")), "invalid retained hold gap")
            wait = self.waits.pop(obj,None)
            since = row.get("wait_since")
            require("wait_since" in row and ((since is None and wait is None) or
                    (type(since) is int and wait==(since,previous))), "hold gap contradicts opening")
            self.resumed[obj] = tick
            self.retained_missing[obj] += tick-previous-1
            return
        require("previous_step" not in row, "unexpected hold gap metadata")
        if event not in ("opening_wait","opening_cancelled"):
            require("wait_since" not in row, "unexpected wait metadata")
            return
        owner, grabbed = self.drivers.get(obj,(None,None))
        since = row.get("wait_since")
        require(self.waits is not None and row["valid"] and owner in (1,2) and
                type(row.get("owner")) is int and row["owner"]==person==owner and
                row["tool_id"]==self.motion_tool and type(since) is int and grabbed<since<=tick
                and self.wait_edges.get(obj,0)<tick and (self.motion or {}).get(obj,0)<tick
                and not any(k in row for k in ("x_m","y_m","z_m")), "invalid opening evidence")
        previous = self.waits.get(obj)
        self.wait_edges[obj] = tick
        if event=="opening_wait":
            require(previous==(since,tick-1) or since==tick and
                    (previous is None or self.retained_missing is None and previous[1]<tick-1), "inconsistent opening wait")
            self.waits[obj] = since,tick
        else:
            require(previous==(since,tick-1), "cancellation without retained opening")
            del self.waits[obj]

    def check_departure(self, row):
        obj, event, tick = row["object_id"], row["event"], row["step"]
        flags = ("release_signal","bound_after","source_fresh","prior_invalid","step_gap")
        if self.following:
            require(event=="grab" and (tick,obj,row.get("owner"))==self.following,
                    "missing same-step acquisition after departure")
            self.following = None
        elif event=="grab":
            # A grab after a loss needs the same explicit next_owner as a
            # clean handoff. A later step is a new, independent acquisition.
            require(self.departed_at.get(obj)!=tick, "undeclared same-step acquisition")
        if self.departures is None or not obj or event not in ("release","slip","lost"):
            require(not any(k in row for k in flags+("next_owner","physical_drop","open_request_step","last_hold_step")), "unexpected departure fields")
            return
        previous, acquired = self.drivers.pop(obj,(None,None))
        require(previous is not None and all(type(row.get(k)) is bool for k in flags), "missing departure evidence")
        signal, bound, fresh, prior, gap = (row[k] for k in flags)
        last_hold = row.get("last_hold_step")
        require(("last_hold_step" in row)==(self.departure_missing is not None),
                "missing or unversioned departure gap")
        if self.departure_missing is not None:
            # A handoff must be consecutive. Evidence for the outgoing hand
            # cannot end before its last known sample or overlap the new grip.
            latest = max(acquired,self.resumed.get(obj,0),self.wait_edges.get(obj,0),
                         (self.motion or {}).get(obj,0))
            require(type(last_hold) is int and latest<=last_hold<tick and gap==(last_hold<tick-1)
                    and (obj not in self.waits or self.waits[obj][1]==last_hold),
                    "inconsistent departure gap")
            self.departure_missing[obj] += tick-last_hold-1
        request = row.get("open_request_step")
        require(("open_request_step" in row)==self.opening, "unversioned or missing release timing")
        if self.opening and signal and previous!=3:
            require(type(request) is int and acquired<request<=tick and (not gap or request==tick),
                    "invalid hand opening time")
        else:
            require(request is None, "an absent hand request cannot have a timestamp")
        if self.motion is not None:
            # The old hold ends before the first pending opening step. A new
            # owner may emit a position later on the same handoff tick.
            stop = request if request is not None else tick
            require(self.motion.get(obj,0)<stop, "motion during opening or after departure")
        if self.waits is not None:
            wait = self.waits.pop(obj,None)
            require(self.wait_edges.get(obj,0)<tick, "departure and retained opening coincide")
            if self.retained_missing is not None:
                require(self.resumed.get(obj,0)<tick and
                        (wait is None or gap==(wait[1]<tick-1)), "departure contradicts hold gap")
            if request is not None:
                require((wait is None or gap) if request==tick else wait==(request,tick-1),
                        "release contradicts retained opening")
        following, fault = row.get("next_owner"), row.get("physical_drop")
        require(type(following) is int and 0<=following<=3 and following!=previous and
                (not following or bound and fresh) and (not gap or prior), "invalid ownership after departure")
        require("physical_drop" in row and fault in (None,"Slip","InvalidPhysics","RecordGap") and
                (previous!=3 or fault is None), "invalid executor drop")
        handoff = previous!=3 and following in (1,2) and not prior and fault is None
        if gap:
            reason = "sample_gap"
        elif prior:
            reason = "prior_contact_invalid"
        elif not fresh:
            reason = "tracking"
        elif fault:
            reason = {"Slip":"physical_slip","InvalidPhysics":"invalid_physics","RecordGap":"executor_gap"}[fault]
        elif bound and not following:
            reason = "unverified_binding"
        elif not handoff and (not signal or following):
            reason = "unexpected_release"
        else:
            reason = None
        expected = "release" if reason is None else "slip" if reason in ("physical_slip","unexpected_release") else "lost"
        require(event==expected and row.get("reason")==reason and row["valid"]==(event!="lost")
                and row.get("handoff_to")==(following if handoff else 0), "contradictory departure")
        self.departed_at[obj] = tick
        if following:
            self.following = tick,obj,following
        self.departures.append(dict(step=tick, object_id=obj, side=row["side"], previous_owner=previous,
                last_hold_step=last_hold, missing_steps=tick-last_hold-1 if last_hold is not None else None,
                next_owner=following, outcome="handoff" if handoff else event, reason=reason,
                release_signal=signal, physical_drop=fault, bound_after=bound, open_request_step=request,
                open_delay_ms=round((tick-request)*self.dt*1000,4)
                    if request is not None and event=="release" and not handoff else None))

    def observe(self, row, tools):
        obj, event, side = row["object_id"], row["event"], row["side"]
        self.check_departure(row)
        self.check_selection(row)
        self.metrics(row)
        self.check_rest(row)
        person = {"left":1, "right":2, "none":0}[side]
        self.check_opening(row,person)
        receiving = self.expected is not None
        if receiving:
            require(event == "grab" and (row["step"],obj,person) == self.expected,
                    "missing same-step handoff or wrong recipient")
            self.expected = None
            self.handoffs += 1
        if event == "reset":
            self.grabbed.pop(obj,None)
            return
        if event=="motion":
            if self.waits is not None and obj in self.waits:
                # A missing step breaks the evidence chain, not a confirmed cancellation.
                require(self.retained_missing is None and row["step"]>self.waits[obj][1]+1,
                        "motion during retained opening")
                del self.waits[obj]
            require(self.motion is not None and row["valid"] and obj in self.drivers and
                    self.grabbed.get(obj)==person and type(row.get("owner")) is int and
                    row["owner"]==self.drivers[obj][0] and row["tool_id"]==self.motion_tool and
                    row["step"]>self.motion.get(obj,0) and
                    all(finite(row.get(k)) and abs(row[k])<1e6 for k in ("x_m","y_m","z_m")),
                    "invalid motion sample")
            self.motion[obj] = row["step"]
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
                self.had_clamp = True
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
            if "reference_id" in row:
                ref = row["reference_id"]
                self.acquisitions[-1].update(reference_id=ref or None,
                                             reference_match=ref==obj if ref else None)
            self.grabbed[obj] = person
            if self.departures is not None:
                self.drivers[obj] = row["owner"], row["step"]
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


class ArchiveAudit:
    """Keep end-of-trial evidence and counters, not the full history of both files."""
    def __init__(self, start, rejection_limit=None):
        self.managed = "archive_v" in start
        self.expected = start.get("object_count")
        if self.managed:
            require(type(start["archive_v"]) is int and start["archive_v"] == 1 and "ownership_v" in start,
                    "unsupported archive format")
            require(type(self.expected) is int and self.expected > 0, "object count")
        self.end = None
        self.event_count = self.feedback_count = 0
        require(rejection_limit is None or type(rejection_limit) is int and 0<=rejection_limit<=sys.maxsize,
                "rejection limit must be a non-negative integer")
        self.rejected = [] if rejection_limit is None else deque(maxlen=rejection_limit)
        self.rejected_total = 0
        self.resets, self.stops = [], []
        self.ids = set()
        self.losses = Counter()
        self.frame_counts = "frame_v" in start and "departure_v" in start
        self.jaw_tool = start.get("jaw_tool")
        self.tool_reset = None
        self.holds = None
        self.handle_side = None

    def before_reset(self, row, objects, tools, jaws):
        # The reset events close the physical trial. Keep the last observed
        # owners separate from the cleared state and from voluntary releases.
        if not self.managed or row["seq"]==1 or row["event"]!="reset":
            return
        if self.holds is None:
            self.holds = [dict(object_id=obj, owner=3 if obj==tools.target else side,
                               side="left" if side==1 else "right")
                          for obj,side in sorted(objects.grabbed.items())]
            if jaws:
                self.handle_side = jaws.grip
                # Check before T.reset clears the grip. Stale tracking can
                # leave a physical binding with no confirmed object owner.
                if self.frame_counts and jaws.held_slip and self.jaw_tool in objects.grabbed:
                    hand = objects.grabbed[self.jaw_tool]
                    require(hand in (1,2) and jaws.grip==("left" if hand==1 else "right"),
                            "handle owner contradicts grip at cutoff")
                if tools.target:
                    require(objects.grabbed.get(tools.target)==tools.holder and
                            jaws.grip==jaws.holder!="none", "clamp and object disagree before cleanup")
        if jaws and row["module"]=="T":
            owner = {"none":0,"left":1,"right":2}[jaws.grip]
            require(self.tool_reset is None and row["valid"] and row["side"]==jaws.grip
                    and row["object_id"]==0 and row.get("reason")=="reset"
                    and type(row.get("handle_owner")) is int and row["handle_owner"]==owner
                    and type(row.get("clamp_owner")) is int and row["clamp_owner"]==0,
                    "inconsistent tool reset")
            self.tool_reset = row

    def observe(self, row):
        require(self.end is None, "records after archive footer")
        obj = row["object_id"]
        if obj:
            self.ids.add(obj)
        if row["module"] == "H":
            self.feedback_count += 1
            return
        self.event_count += 1
        if not row["valid"]:
            self.rejected_total += 1
            self.rejected.append((row["step"],row.get("reason")))
        if row.get("reason") == "archive":
            require(self.managed, "missing archive version")
            self.end = row
            return
        if not self.managed or row["module"] != "O" or row["seq"] == 1:
            return
        if row["event"] == "reset":
            require(obj and len(self.resets) < self.expected, "unexpected object summary")
            self.resets.append(row)
        if row["event"] in ("slip","lost"):
            if obj:
                self.losses[obj] += 1
            elif row["event"] == "lost":
                require(not self.stops, "duplicate interruption")
                self.stops.append(row)
        # Loss and same-step recapture are written from the same post-step
        # state. Never defer their cumulative count check to the final frame.
        if self.frame_counts and obj and row["event"] in ("lost","slip","grab","lift","release"):
            require(type(row.get("drops")) is int and row["drops"]==self.losses[obj],
                    "wrong drop count at ownership transition")

    def finish(self, objects, tools):
        if not self.managed:
            return "unspecified", None
        end = self.end
        require(end and end["module"] == "O" and end["event"] == "reset"
                and end["object_id"] == end["tool_id"] == 0 and end["side"] == "none" and end["valid"]
                and end["seq"] == self.event_count+self.feedback_count, "missing final record")
        for name, count in (("event_count",self.event_count), ("feedback_count",self.feedback_count)):
            require(type(end.get(name)) is int and end[name] == count, f"incorrect {name}")
        status, reason = end.get("status"), end.get("stop_reason")
        resets, stops = self.resets, self.stops
        if status == "snapshot":
            require("stop_reason" in end and reason is None and not resets and not stops
                    and self.tool_reset is None, "invalid snapshot")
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
        require(len(ids) == len(resets) == self.expected and 0 not in ids, "missing or duplicate object summary")
        require(self.ids <= ids, "unknown object")
        if self.jaw_tool is not None:
            require(self.tool_reset and self.tool_reset["step"]==end["step"]
                    and self.tool_reset["seq"]+1==resets[0]["seq"]
                    and self.jaw_tool in ids and all(r["tool_id"]==self.jaw_tool for r in resets),
                    "missing or misplaced terminal tool reset")
        for r in resets:
            obj = r["object_id"]
            require(r["valid"] and r["side"] == "none" and r.get("placed") is (obj in objects.placed)
                    and type(r.get("drops")) is int and r["drops"] == self.losses[obj], "inconsistent object summary")
            # ObjectAudit.metrics already checked this pair against earlier observations.
            require("peak_m" in r and "penetration_steps" in r, "missing penetration summary")
        for offset, r in enumerate(reversed(resets + stops), 1):
            require(r["seq"] == end["seq"]-offset and r["step"] == end["step"], "non-terminal summary")
        return status, reason


def audit_frame(start, archive, objects):
    """Compare the writer's last solver observations with the event history before teardown."""
    end = archive.end
    if "frame_v" not in start:
        require(not end or "last_frame" not in end, "unversioned object frame")
        return None
    require(type(start["frame_v"]) is int and start["frame_v"]==1 and objects.rules
            and end and "last_frame" in end, "missing or unsupported object frame")
    frame, step = end["last_frame"], end["step"]
    if step==0:
        require(frame is None and not objects.acquisitions, "observations before first step")
        return None
    require(isinstance(frame,list) and len(frame)==len(objects.rules), "incomplete object frame")
    active = {hold["object_id"]:hold for hold in archive.holds}
    seen = set()
    for row in frame:
        require(isinstance(row,dict), "invalid frame entry")
        obj = row.get("object_id")
        require(type(obj) is int and obj in objects.rules and obj not in seen, "invalid frame identity")
        seen.add(obj)
        hold = active.get(obj)
        owner = hold["owner"] if hold else 0
        side = hold["side"] if hold else "none"
        require(type(row.get("step")) is int and row["step"]==step and type(row.get("owner")) is int
                and row["owner"]==owner and row.get("side")==side, "frame contradicts observed hold")
        missing = objects.retained_missing
        require(("retained_missing_steps" in row)==(missing is not None) and
                (missing is None or type(row["retained_missing_steps"]) is int and
                 row["retained_missing_steps"]==missing[obj]), "frame contradicts hold gap")
        departed = objects.departure_missing
        require(("departure_missing_steps" in row)==(departed is not None) and
                (departed is None or type(row["departure_missing_steps"]) is int and
                 row["departure_missing_steps"]==departed[obj]), "frame contradicts departure gap")
        require(("pending_open_step" in row)==(objects.waits is not None), "missing or unversioned pending opening")
        if objects.waits is not None:
            pending = row["pending_open_step"]
            wait = objects.waits.get(obj)
            require((pending is None and wait is None) or
                    (type(pending) is int and owner in (1,2) and wait==(pending,step)),
                    "frame contradicts pending opening")
        require(type(row.get("drops")) is int and row["drops"]==archive.losses[obj] and
                row.get("placed") is (obj in objects.placed), "frame score or loss mismatch")
        require("peak_m" in row and "penetration_steps" in row, "missing frame contact metrics")
        if objects.summaries:
            summary = objects.summaries[obj]
            require(row["peak_m"]==summary["peak_m"] and row["penetration_steps"]==summary["penetration_steps"]
                    and row.get("placement_current") is summary["placement_current"], "frame disagrees with summary")
        # Snapshots can contain newer measurements than the last object event.
        # Reuse the monotonicity and missing-value checks without emitting a reset.
        require(row["peak_m"] is not None or row["penetration_steps"] is None, "invented frame duration")
        objects.metrics(dict(row, event="frame"))
        waiting, current = row.get("awaiting_rest"), row.get("placement_current")
        stable = row.get("stable_steps")
        require(type(waiting) is bool and type(current) is bool and not (waiting and current)
                and type(stable) is int and stable>=0 and "release_step" in row and "stable_from_step" in row,
                "invalid frame settling state")
        release, first = row["release_step"], row["stable_from_step"]
        if not (waiting or current):
            require(stable==0 and release is None and first is None, "stale release in frame")
            continue
        require(not hold and obj in objects.released and obj in objects.lifted and objects.released[obj][2] is True
                and type(release) is int and release==objects.released[obj][1], "unverified settling release")
        required = objects.rules[obj]
        require((current and row["placed"] and stable==required) or (waiting and stable<required),
                "inconsistent frame dwell")
        if stable:
            require(type(first) is int and first>=release and first+stable-1<=step
                    and (current or first+stable-1==step), "invalid frame dwell timing")
        else:
            require(first is None, "invented stable start")
        # After a re-grasp the score can predate the current valid release.
        credit = next((p for p in objects.placements if p["object_id"]==obj), None)
        if credit and credit["release_step"]==release:
            require(current and credit["stable_from_step"]==first, "frame reuses an earlier credit")
    return frame


def compare_snapshot(folder, snapshot, archive):
    """Check a pair without loading either JSONL history into memory."""
    final = audit(archive, rejection_limit=0)
    return _compare_prefix(folder, snapshot, archive, final)


def _compare_prefix(folder, snapshot, archive, final):
    require(snapshot["status"]=="snapshot", "expected a snapshot as input")
    require(final["status"] in ("ended","interrupted"), "expected a final archive")
    require(snapshot["trial_id"]==final["trial_id"], "snapshot and archive belong to different trials")
    step = snapshot["last_step"]
    require(step<=final["last_step"], "snapshot newer than archive")
    # A private snapshot footer takes the next sequence number without consuming it.
    # Compare original serialized lines, ignoring only BOM and newline conventions.
    sizes = {"events.jsonl":-1, "feedback.jsonl":0}
    for key, count in snapshot["events"].items():
        sizes["feedback.jsonl" if key.startswith("H.") else "events.jsonl"] += count
    for name, count in sizes.items():
        with (folder/name).open(encoding="utf-8-sig") as copy, (archive/name).open(encoding="utf-8-sig") as source:
            for index in range(count):
                left, right = copy.readline(), source.readline()
                require(left and left.rstrip("\n")==right.rstrip("\n"), f"{name} differs at line {index+1}")
            later = source.readline()
            if later:
                row = json.loads(later)
                closing_event = (row["module"],row["event"]) in (("H","stop"),("T","reset"),("O","reset"))
                closing_event |= row["module"]=="O" and row["event"]=="lost" and row["object_id"]==0
                require(row["step"]>step or row["step"]==step and closing_event,
                        f"snapshot omitted {name} evidence at or before its cutoff")

    frame = snapshot["last_frame"]
    if frame and step==final["last_step"]:
        require(frame==final["last_frame"], "same-step solver frames differ")
    elif frame:
        end = {item["object_id"]:item for item in final["last_frame"]}
        for item in frame:
            for field in ("drops","peak_m","penetration_steps"):
                value, last = item[field], end[item["object_id"]][field]
                require(value is None or last is not None and value<=last,
                        f"snapshot {field} exceeds archive")
    return dict(status=final["status"], last_step=final["last_step"],
                event_rows=sizes["events.jsonl"], feedback_rows=sizes["feedback.jsonl"])


def audit(folder, archive=None, *, rejection_limit=None):
    with closing(rows(folder/"events.jsonl", False)) as main, closing(rows(folder/"feedback.jsonl", True)) as feedback:
        result = audit_streams(main, feedback, rejection_limit=rejection_limit)
    if archive is not None:
        result["archive_match"] = compare_snapshot(folder, result, archive)
    return result


def _depth_samples(source):
    # ObjectEvent can precede Motion's hold_gap on the very same step.
    # Apply all explicit breaks before comparing that step's measurements.
    for _, batch in groupby(source, key=lambda r:r["step"]):
        measurements = []
        for row in batch:
            last = (row.get("previous_step") if row.get("event")=="hold_gap" else
                    row.get("last_hold_step") if row.get("step_gap") else None)
            if last is not None:
                yield row, last
            if "peak_m" in row:
                measurements.append(row)
        for row in measurements:
            yield row, None


def _check_snapshot_depth(archive, frames):
    """Check each object across solver frames and intervening object events."""
    if not any(frames.values()):
        return  # Older archives have no private frame measurements.
    samples = (item for step in sorted(frames) for item in frames[step] or ())
    previous, limits = {}, {}
    with closing(rows(archive/"events.jsonl", False)) as source:
        events = (r for r in source if r["module"]=="O" and r["object_id"])
        for row, last in _depth_samples(merge(events, samples, key=lambda r:r["step"])):
            obj, step = row["object_id"], row["step"]
            measured, longest, streak = limits.get(obj, (0,0,0))
            if last is not None:
                require(measured<=last, "snapshot penetration inside a reported gap")
                # Quiet steps before a gap might still extend the old run.
                # Only the active streak resets at the break.
                limits[obj] = step-1, max(longest,streak+last-measured), 0
                continue
            peak = row["peak_m"]
            # An old writer may use a zero counter with an unmeasured peak.
            run = row["penetration_steps"] if peak is not None else None
            at, old_peak, old_run = previous.get(obj, (0,None,None))
            require(old_peak is None or peak is not None and peak>=old_peak and run>=old_run,
                    f"snapshot penetration decreased for object {obj} at step {step}")
            streak += step-measured
            require((run or 0)<=max(longest,streak),
                    f"snapshot penetration run grew too fast for object {obj} at step {step}")
            require(obj not in previous or step!=at or (peak,run)==(old_peak,old_run),
                    f"snapshot penetration differs for object {obj} within step {step}")
            previous[obj] = step, peak, run
            limits[obj] = step, run or 0, min(streak,run or 0)


def audit_timeline(archive, folders, *, rejection_limit=None):
    """Order verified capture points, independent of publication order or filenames."""
    final = audit(archive, rejection_limit=rejection_limit)
    require(final["status"] in ("ended","interrupted"), "expected a final archive")
    points, frames = {}, {}
    # Resolve repeated arguments without conflating separate clicks whose
    # files happen to be identical. Never reorder events inside a recording.
    for folder in dict.fromkeys(Path(path).resolve() for path in folders):
        snap = audit(folder, rejection_limit=0)
        match = _compare_prefix(folder, snap, archive, final)
        step = snap["last_step"]
        # The snapshot footer is private. Only the two shared stream prefixes
        # advance the sequence, including a feedback stop within the same step.
        seq = match["event_rows"] + match["feedback_rows"]
        require(frames.setdefault(step, snap["last_frame"]) == snap["last_frame"],
                "conflicting snapshot frames at the same step")
        key = (step, seq)
        if key not in points:
            depth = [{k:row[k] for k in ("object_id","peak_m","penetration_steps")}
                     for row in frames[step]] if frames[step] else None
            points[key] = dict(step=step, through_seq=seq, copies=0, active_clamp=snap["active_clamp"],
                               holds=snap["last_observed_holds"], feedback_stop=snap["feedback_stop"],
                               penetration=depth)
        points[key]["copies"] += 1
    require(points, "expected at least one snapshot")
    _check_snapshot_depth(archive, frames)
    final["snapshot_history"] = [points[key] for key in sorted(points)]
    return final


def audit_streams(main, feedback, *, rejection_limit=None):
    start = next(main, None)
    require(start and start["seq"] == 1 and start["module"] == "O", "missing initial event")
    require(start["event"] == "reset" and start["reason"] == "start" and start["step"] == 0, "missing start")
    require(start["trial_id"] and start["layout"] and start["condition"] and type(start["seed"]) is int,
            "incomplete trial metadata")
    dt = start["fixed_dt_s"]
    require(finite(dt) and 0 < dt < 1 and start["source"] in ("synthetic", "live", "replay"), "clock/source")
    require(start["input"] != "simulated" or start["source"] == "synthetic", "simulated provenance")
    require(start.get("ownership_v", 1) == 1, "unknown ownership format")
    objects = ObjectAudit(start)
    archive = ArchiveAudit(start, rejection_limit)
    hints, tools = FeedbackAudit(start), ToolAudit()
    require(("jaw_v" in start) == ("jaw_tool" in start), "missing jaw metadata")
    jaws = JawAudit(start) if "jaw_v" in start else None
    plate = PlateAudit(start) if "plate_v" in start else None
    require(plate or not {"jaw_contact_v","jaw_detach_v","jaw_claim_v","jaw_slip_v"}.intersection(start), "jaw evidence without plate metadata")
    last_step = -1
    counts = Counter()
    # rows() verifies each input independently. Merge needs just one lookahead per file.
    combined = merge(chain((start,),main), feedback, key=lambda r:r["seq"])
    for expected, row in enumerate(combined, 1):
        seq, step, event = row["seq"], row["step"], row["event"]
        require(seq == expected and step >= last_step, f"gap or reversal at {seq}")
        require(all(row[k] == start[k] for k in ("trial_id","clock","source")), "mixed trial")
        require(abs(row["t_us"]-round(dt*step*1e6)) <= 1, f"time mismatch at {seq}")
        if step != last_step:
            objects.check_drivers()
            hints.finish_step()
        last_step = step
        archive.before_reset(row, objects, tools, jaws)
        archive.observe(row)
        counts[row["module"]+"."+event] += 1
        if event in {"grab","lift","release","placed","clamp","tool_lift","unclamp"}:
            require(row["valid"], f"invalid success event at {seq}")
        if row["module"] == "H":
            hints.observe(row)
        elif row["module"] == "T":
            if event=="slip_warning":
                require(plate and plate.contact, "warning without tool trial")
            tools.observe(row)
        else:
            objects.observe(row, tools)
            # The global interruption marker has no object or prior holder.
            if hints.drop_sources is not None and row["object_id"] and event in ("lost","slip"):
                loss = objects.departures[-1]
                jaw = loss["previous_owner"]==3
                hints.drop_sources[loss["object_id"],loss["side"],row["tool_id"],jaw] = row["seq"]
                if not jaw and row["step_gap"]:
                    hints.hand_gaps[loss["object_id"]]=loss["side"]
        if jaws:
            jaws.observe(row)
        if plate:
            plate.observe(row)
        else:
            require("outside_step" not in row and "inside_step" not in row and
                    ("stable_steps" not in row or objects.rules is not None and row["module"]=="O" and event=="placed"),
                    "unversioned plate evidence")
    if plate:
        plate.finish()
    if jaws:
        jaws.finish()
    objects.check_drivers()
    require(objects.expected is None and objects.following is None, "incomplete exchange")
    hints.finish_step()
    require(start["condition"] != "Off" or not archive.feedback_count, "silent mode generated feedback")
    status, stop_reason = archive.finish(objects, tools)
    if hints.lifecycle and status!="snapshot":
        require(hints.stop is not None, "missing feedback stop")
    result = dict(status=status, stop_reason=stop_reason, last_step=last_step,
                trial_id=start["trial_id"], build=start.get("build"), source=start["source"],
                acquisitions=objects.acquisitions, departures=objects.departures, last_totals=objects.totals,
                object_summaries=list(objects.summaries.values()) if objects.summaries else None,
                condition=start["condition"], layout=start["layout"], seed=start["seed"], clock=start["clock"],
                feedback_v=hints.version, feedback_stop=hints.stop, cue_decisions=dict(hints.outputs) if hints.strict else None,
                placements=objects.placements, plate_routes=plate.routes if plate else None,
                tool_detachments=jaws.detachments if jaws else None, jaw_slip_v=start.get("jaw_slip_v"),
                jaw_contact_checks=sum(counts["T."+event] for event in plate.pairs)
                    if plate and plate.contact else None,
                placed=sorted(objects.placed), handoffs=objects.handoffs, active_clamp=tools.target, events=dict(counts),
                last_observed_holds=archive.holds, last_handle_side=archive.handle_side,
                last_frame=audit_frame(start, archive, objects),
                selection_counts=dict(objects.selection_counts) or None)
    if rejection_limit is None:
        result["rejected"] = archive.rejected
    else:
        result.update(rejected=list(archive.rejected), rejected_total=archive.rejected_total,
                      rejected_omitted=archive.rejected_total-len(archive.rejected))
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--archive", type=Path, help="Compare this snapshot with its final trial directory")
    group.add_argument("--snapshots", type=Path, nargs="+", metavar="DIR",
                       help="Verify and order these snapshots against the final trial in folder")
    parser.add_argument("--rejection-limit", type=int, metavar="N",
                        help="Keep only the latest N invalid O/T rows in rejected. All rows are audited.")
    parser.add_argument("--profile", action="store_true", help="Print peak Python audit allocation to stderr")
    args = parser.parse_args()
    if args.profile:
        import tracemalloc
        tracemalloc.start()
    try:
        if args.snapshots:
            result = audit_timeline(args.folder, args.snapshots, rejection_limit=args.rejection_limit)
        else:
            result = audit(args.folder, args.archive, rejection_limit=args.rejection_limit)
    except (OSError, KeyError, ValueError, TypeError, OverflowError) as exc:
        parser.error(f"cannot audit trial: {exc}")
    if args.profile:
        print(f"Audit peak traced bytes: {tracemalloc.get_traced_memory()[1]}",file=sys.stderr)
        tracemalloc.stop()
    print(json.dumps(result, ensure_ascii=False, indent=2))
