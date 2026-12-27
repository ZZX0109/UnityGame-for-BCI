"""Offline sensitivity analysis on an already decoded command log. No source or output API."""

import re
from dataclasses import dataclass

# Position i is the decision at 1000 + 200*i ms. The task closes at 6000 ms.
FIRST, LIMIT, END = 2, 24, 26  # actionable indices [2,24), consumed indices [0,26)


def require(test, why):
    if not test:
        raise ValueError(why)


def clock(i):
    return 1000 + 200 * i


@dataclass(frozen=True)
class Run:
    actions: tuple  # zero-based decision indices, alternating CLOSE then OPEN
    contact: tuple  # actual close events that satisfied the 1-D geometric tolerance
    releases: tuple
    decisions: int
    rejects: int
    held_reject: bool

    @property
    def placed(self):
        return bool(self.releases) and self.releases[-1] == self.actions[-1]


def replay(commands, offset_mm, arm, paired):
    """Both modes process the original REJECT even when waiting on an OPEN.

    No clock, label, seed, expected action or previous trial is passed from the scorer.
    The two modes differ only in eligibility for an aperture change.
    """
    require(
        len(commands) in (26, 27) and not set(commands) - set("COR?"),
        "incomplete or unknown log",
    )
    require(arm in ("off", "fixed50") and -25 <= offset_mm <= 25, "geometry")
    residual = offset_mm * (0.5 if arm == "fixed50" else 1.0)
    actions, contact, releases = [], [], []
    closed = holding = aborted = False
    previous = None
    rejects = 0
    for i, cmd in enumerate(commands[:END]):
        if cmd == "?":
            rejects += 1
            if holding:
                aborted = True
                holding = False
                break
        if not FIRST <= i < LIMIT or cmd not in "CO":
            previous = None
            continue
        ready = not paired or cmd == previous
        previous = cmd
        if not ready or (cmd == "C") == closed:
            continue
        actions.append(i)
        closed = cmd == "C"
        if closed:
            holding = abs(residual) <= 10
            if holding:
                contact.append(i)
        elif holding:
            holding = False
            releases.append(i)
    return Run(tuple(actions), tuple(contact), tuple(releases), i + 1, rejects, aborted)


def validate(commands, offset_mm, arm, paired, run):
    """Second, run-length-based derivation, independent of replay's pending state.

    Compute candidate transitions over the entire recording, then censor at the first
    holding rejection. Includes REJECT during final rest, even after closing eligibility.
    """
    candidates = []
    for match in re.finditer("C+|O+", commands[FIRST:LIMIT]):
        if len(match[0]) > int(paired) and match[0][0] == "CO"[len(candidates) % 2]:
            candidates.append(FIRST + match.start() + int(paired))
    reachable = abs(offset_mm) <= (20 if arm == "fixed50" else 10)
    stop_at = None
    if reachable:
        for begin, end in zip(candidates[::2], candidates[1::2] + [END]):
            rejection = commands.find("?", begin + 1, end)
            if rejection >= 0:
                stop_at = rejection
                break
    consumed = stop_at + 1 if stop_at is not None else END
    actions = tuple(t for t in candidates if t < consumed)
    require(actions == run.actions, "missing, unconfirmed or post-terminal action")
    require(run.contact == (actions[::2] if reachable else ()), "contact mismatch")
    require(run.releases == (actions[1::2] if reachable else ()), "release mismatch")
    require(
        run.decisions == consumed and run.held_reject == (stop_at is not None),
        "ignored holding rejection",
    )
    require(run.rejects == commands[:consumed].count("?"), "lost rejection")
    require(
        run.placed == bool(reachable and actions and len(actions) % 2 == 0),
        "placement mismatch",
    )
