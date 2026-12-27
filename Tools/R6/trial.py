"""Single clock, immutable input identity, separate truth. All units m, degrees, ms."""

import json
import math
import subprocess
from pathlib import Path
from functools import lru_cache

ROOT = Path(__file__).resolve().parents[2]
DOC = ROOT / "Docs/R6"
BASE = "3fae62b12af3772727d4177a7f3d315ff0f29958"


@lru_cache
def revision():
    return subprocess.check_output(
        ["git", "rev-parse", "HEAD"], cwd=ROOT, text=True
    ).strip()


def finite(v):
    if hasattr(v, "ndim") and v.ndim:
        return finite(v.tolist())
    if isinstance(v, dict):
        return all(map(finite, v.values()))
    if isinstance(v, (list, tuple)):
        return all(map(finite, v))
    return isinstance(v, (str, type(None))) or math.isfinite(v)


def dump(path, v):
    Path(path).write_text(
        json.dumps(
            v,
            ensure_ascii=False,
            allow_nan=False,
            indent=2,
            default=lambda a: a.tolist(),
        )
        + "\n",
        encoding="utf8",
    )


class Trial:
    def __init__(
        self,
        module,
        name,
        source="synthetic",
        version="1",
        side="R",
        condition="normal",
        run="fixture",
    ):
        self.identity = dict(
            schema="r6.trial/1",
            run_id=run,
            trial_id=name,
            module=module,
            condition=condition,
            source=source,
            source_version=version,
            side=side,
            clock_id="virtual-ms",
            sha=revision(),
        )
        self.frames = []
        self.stopped = False
        self.terminal = False

    def log(
        self,
        ms,
        state,
        event="",
        reason="",
        prediction=None,
        action=None,
        assist=None,
        observed=None,
        estimated=None,
        obj=None,
        arrival=None,
        applied=None,
        outcome="running",
    ):
        if self.terminal:
            raise RuntimeError("terminal trial")
        arrival = ms if arrival is None else arrival
        applied = arrival if applied is None else applied
        if (
            not finite([ms, arrival, applied])
            or not 0 <= ms <= arrival <= applied
            or (
                self.frames
                and (
                    ms <= self.frames[-1]["sample_ms"]
                    or applied < self.frames[-1]["applied_ms"]
                )
            )
        ):
            if event not in ("STOP", "cancel"):
                raise ValueError("clock")
            ms = arrival = applied = (
                self.frames[-1]["applied_ms"] + 1 if self.frames else 0
            )
            reason = reason or "stop_invalid_clock"
        if not finite([state, prediction, action, assist]):
            state, event, reason, prediction = {}, "STOP", "nonfinite", None
        self.stopped = event in ("STOP", "cancel")
        if self.stopped:
            action = assist = None
            outcome = "abort"
        self.terminal = outcome != "running"
        row = dict(
            phase=state.get("phase") or self.identity["trial_id"],
            terminal=self.terminal,
            **self.identity,
            sample_index=len(self.frames),
            sample_ms=ms,
            arrival_ms=arrival,
            applied_ms=applied,
            valid=not self.stopped,
            object_id=obj or self.identity["trial_id"],
            observed_mask=observed,
            estimated_mask=estimated,
            prediction=prediction,
            accepted_action=action,
            assist=assist,
            event=event,
            outcome=outcome,
            reason=reason
            or (
                event or "cancelled"
                if self.stopped
                else outcome if outcome not in ("success", "running") else ""
            ),
            state=state,
        )
        self.frames.append(
            json.loads(json.dumps(row, allow_nan=False, default=lambda a: a.tolist()))
        )
        return self.frames[-1]

    def finish(self, outcome, reason="", phase=None):
        if not self.frames:
            raise ValueError("empty")
        last = self.frames[-1]
        if self.terminal:
            if last["outcome"] != outcome:
                raise RuntimeError("terminal trial")
            return self
        if outcome not in ("failed", "success", "degraded", "end", "demonstration"):
            raise ValueError(outcome)
        last.update(
            outcome=outcome,
            reason=reason if outcome != "success" else "",
            terminal=True,
            phase=phase or last["phase"],
        )
        if outcome != "success" and not reason:
            raise ValueError("missing reason")
        self.terminal = True
        return self

    def save(self, path):
        Path(path).write_text(
            "".join(json.dumps(f, ensure_ascii=False) + "\n" for f in self.frames),
            encoding="utf8",
        )


def replay(rows):
    last = None
    for i, r in enumerate(rows):
        if (
            r["schema"] != "r6.trial/1"
            or r["sample_index"] != i
            or r["valid"] is not (r["event"] not in ("STOP", "cancel"))
            or not finite(r)
            or not 0 <= r["sample_ms"] <= r["arrival_ms"] <= r["applied_ms"]
        ):
            raise ValueError("frame")
        if "terminal" in r and (
            r["terminal"] != (r["outcome"] != "running")
            or (r["outcome"] not in ("running", "success") and not r["reason"])
        ):
            raise ValueError("terminal state")
        if last and (
            last.get("terminal")
            or not last["valid"]
            or last["sample_ms"] >= r["sample_ms"]
            or last["applied_ms"] > r["applied_ms"]
            or any(
                last[k] != r[k]
                for k in (
                    "run_id",
                    "trial_id",
                    "source",
                    "source_version",
                    "clock_id",
                    "module",
                    "condition",
                    "side",
                    "sha",
                )
            )
        ):
            raise ValueError("discontinuity")
        if r["event"] in ("STOP", "cancel") and (
            r["valid"] or r["accepted_action"] is not None or r["assist"] is not None
        ):
            raise ValueError("unsafe stop")
        last = r
        yield r
