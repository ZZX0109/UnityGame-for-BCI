"""Causal EEG command state machines. Labels and future samples are never inputs."""
from dataclasses import asdict, dataclass
from typing import Optional
import math

CLOSE, OPEN, REST, REJECT = 0, 1, 2, 3
ACTIVE = (CLOSE, OPEN)
LABELS = ("CLOSE", "OPEN", "REST", "REJECT")


@dataclass(frozen=True)
class Policy:
    """Frozen dual-threshold policy; times are expressed in 250 ms decisions."""

    enter_threshold: float = 0.375
    hold_threshold: float = 0.375
    enter_streak: int = 1
    exit_streak: int = 1
    direction_streak: int = 1
    mode: str = "hold"
    name: str = "dual_threshold"

    def validate(self):
        if not (0.0 <= self.hold_threshold <= self.enter_threshold <= 1.0):
            raise ValueError("thresholds must satisfy 0 <= hold <= enter <= 1")
        if min(self.enter_streak, self.exit_streak, self.direction_streak) < 1:
            raise ValueError("streaks must be positive")
        if self.mode not in ("hold", "single"):
            raise ValueError("mode must be hold or single")
        return self

    def to_dict(self):
        return asdict(self)


class CausalController:
    """Separate onset triggering from holding, with explicit discontinuity reset.

    ``raw_command`` is the unchanged classifier output. ``confidence`` is its
    uncalibrated score, not a probability claim. REST and REJECT are distinct
    inputs but both permit a subsequent rising edge. A single-shot controller
    emits an action for one hop and then waits for a real release.
    """

    def __init__(self, policy: Policy):
        self.policy = policy.validate()
        self.reset("initial")

    def reset(self, reason="reset"):
        self.last_sample: Optional[int] = None
        self.last_output = REST
        self.pending = None
        self.pending_count = 0
        self.inactive_count = 0
        self.direction = None
        self.direction_count = 0
        self.latched = False
        self.last_reason = reason

    def _release(self, sample, value, reason):
        self.last_sample = sample
        self.last_output = value
        self.pending = None
        self.pending_count = 0
        self.inactive_count = 0
        self.direction = None
        self.direction_count = 0
        if value == REST:
            self.latched = False
        self.last_reason = reason
        return value

    def step(self, sample, raw_command, confidence, valid=True, expected_hop=128):
        """Return one command using only this and earlier decisions.

        sample is an integer right-edge sample index; confidence is finite in
        [0, 1]. Gaps, rollback, invalid values and complete missing input reset
        all evidence. The caller must restart its two-second signal window too.
        """
        if type(sample) is not int:
            self.reset("invalid_sample_index")
            return REJECT
        if self.last_sample is not None and sample != self.last_sample + expected_hop:
            previous_sample = self.last_sample
            self.reset("clock_rollback" if sample <= previous_sample else "stream_gap")
            if sample <= previous_sample:
                self.last_sample = sample
                return REJECT
        if (not valid or raw_command not in range(4) or
                not isinstance(confidence, (int, float)) or
                not math.isfinite(confidence) or not 0.0 <= confidence <= 1.0):
            self.reset("invalid_or_missing")
            self.last_sample = sample
            return REJECT

        self.last_sample = sample
        if raw_command == REJECT:
            self.inactive_count += 1
            if self.last_output in ACTIVE and self.inactive_count < self.policy.exit_streak:
                return self.last_output
            return self._release(sample, REJECT, "classifier_reject")
        if raw_command == REST:
            self.inactive_count += 1
            if self.last_output in ACTIVE and self.inactive_count < self.policy.exit_streak:
                return self.last_output
            return self._release(sample, REST, "released")

        self.inactive_count = 0
        if self.last_output in ACTIVE and not self.latched:
            if confidence < self.policy.hold_threshold:
                self.pending = None
                self.pending_count = 0
                return self._release(sample, REJECT, "below_hold")
            if raw_command != self.last_output:
                self.direction_count = (self.direction_count + 1
                                        if self.direction == raw_command else 1)
                self.direction = raw_command
                if self.direction_count < self.policy.direction_streak:
                    self.last_reason = "direction_confirmation"
                    return self.last_output
            self.direction = None
            self.direction_count = 0
            self.last_output = raw_command
            self.last_reason = "hold"
            return raw_command

        if self.latched:
            self.last_reason = "await_release"
            return REJECT
        if confidence < self.policy.enter_threshold:
            self.pending = None
            self.pending_count = 0
            self.last_output = REJECT
            self.last_reason = "below_enter"
            return REJECT
        self.pending_count = (self.pending_count + 1
                              if self.pending == raw_command else 1)
        self.pending = raw_command
        self.last_reason = "entry_confirmation"
        if self.pending_count < self.policy.enter_streak:
            self.last_output = REJECT
            return REJECT
        self.last_output = raw_command
        self.pending = None
        self.pending_count = 0
        if self.policy.mode == "single":
            self.latched = True
            self.last_reason = "single_trigger"
        else:
            self.last_reason = "new_trigger"
        return raw_command

    def run(self, samples, commands, confidence, valid=None, expected_hop=128):
        if valid is None:
            valid = [True] * len(samples)
        if not (len(samples) == len(commands) == len(confidence) == len(valid)):
            raise ValueError("input lengths differ")
        return [self.step(int(s), int(c), float(p), bool(v), expected_hop)
                for s, c, p, v in zip(samples, commands, confidence, valid)]
