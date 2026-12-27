"""Time and wrist coordination for the original top-down 6R experiment.

The hazard model is first-order. Large changes in the world-facing pad axis
while translating the payload can reduce the margin of bilateral contact.
Retain one third of the planned tool turn during translation and do the
remaining rotation about the vertical tool axis above the target.
"""
from dataclasses import replace
from math import acos, atan2, ceil, sqrt

import numpy as np

from arm_source import ARM_DIR
from arm import fk
from task import duration

# These are trajectory limits. The original 400 Hz contact gate is untouched.
TRIGGER_RAD = .80*acos(.88)
TURN_SHARE = 1./3.
MAX_TWIST_RATE = .45
MAX_TWIST_ACCEL = .90
WAIT_STEPS = tuple(i*.125 for i in range(9))


def heading(q):
    frame = fk(q)[1]
    return atan2(frame[1, 0], frame[0, 0])


def safe_time(start, end, minimum=0.):
    """Quintic speed and acceleration bounds for both wrist twist and joints."""
    turn = abs(heading(end)-heading(start))
    need = max(1.875*turn/MAX_TWIST_RATE, sqrt(5.78*turn/MAX_TWIST_ACCEL))
    return max(minimum, duration(start, end), ceil(need*100.)/100.)


def _candidate(plan, start, end, wait):
    # The prefix already passed the old collision checks. Preserve its timing,
    # including the insertion of the moving obstacle and the cancel checkpoint.
    changes = replace(plan, moves=plan.moves[:start])
    if wait and not changes.append("detour", changes.current, True, wait):
        return None
    initial_heading = heading(changes.current)
    for motion in plan.moves[start:end]:
        q = motion.end.copy()
        # q5 is rotation about the gripper's own Z axis. It leaves the TCP and
        # approach axis invariant. This approximation requires top-down poses.
        q[5] += (initial_heading-heading(q))*(1.-TURN_SHARE)
        seconds = safe_time(changes.current, q, motion.duration)
        if not changes.append(motion.phase, q, True, seconds):
            return None
    # Rotate above the drop point. Endpoint q is taken from the original plan.
    # No opening, regrasp, payload force or reset is introduced here.
    q = plan.moves[end].start
    if not changes.append("transfer", q, True, safe_time(changes.current, q)):
        return None
    # Recheck the lower, release and retreat phases against the *new* clock.
    for motion in plan.moves[end:]:
        if not changes.append(motion.phase, motion.end, motion.carry, motion.duration):
            return None
    return changes


def adapt(plan, strategy="controlled"):
    if strategy != "controlled" or plan.reason != "ok":
        raise ValueError("requires an accepted generic 6R plan")
    phases = [m.phase for m in plan.moves]
    start = phases.index("outbound")+1
    end = phases.index("lower")
    if end <= start or not all(m.carry for m in plan.moves[start:end+1]):
        raise ValueError("incomplete transport")
    for m in plan.moves[start-1:end+1]:
        if not np.isfinite(m.end).all() or fk(m.end)[1][2, 2] < .99999:
            raise ValueError("upright transport required")
    if abs(plan.task.final_yaw-plan.task.yaw) < TRIGGER_RAD:
        return plan, "small_turn"
    waits = WAIT_STEPS if plan.trigger is not None else (0.,)
    for wait in waits:
        proposal = _candidate(plan, start, end, wait)
        if proposal is not None:
            return proposal, f"pivot_wait_{round(wait*1000)}ms"
    # Never replace the last validated trajectory with an unvalidated detour.
    return plan, "original_validated"
