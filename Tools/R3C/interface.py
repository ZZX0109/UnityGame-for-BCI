"""Offline-only r3/1 preview adapter. No host, Unity or hardware calls."""
from .state_machine import CausalController, LABELS, Policy


class OfflineCandidate:
    """Stateful score-to-command interface; raw EEG and labels are not accepted here."""

    def __init__(self, policy=None, source_commit="unknown", run_id="offline"):
        self.controller = CausalController(policy or Policy())
        self.source_commit = source_commit
        self.run_id = run_id
        self.sequence = 0

    def reset(self, reason="session_reset"):
        self.controller.reset(reason)
        self.sequence = 0

    def step(self, sample, raw_command, score, valid=True, input_ref="synthetic"):
        if isinstance(raw_command, str):
            raw_command = LABELS.index(raw_command)
        command = self.controller.step(int(sample), raw_command, float(score), bool(valid))
        sequence = self.sequence
        self.sequence += 1
        return {
            "v": "r3/1", "kind": "decision", "preview_only": True,
            "session": self.run_id, "trial": "continuous", "stream": "eeg",
            "seq": sequence, "t_us": int(sample * 1e6 // 512),
            "clock": "input_sample_512hz", "raw_time": int(sample), "raw_unit": "sample",
            "raw_clock": "input_sample_512hz", "alignment": "sample_right_edge",
            "source": "replay", "nature": "estimated", "hand": "none", "assist": "none",
            "valid": bool(valid), "ref": str(input_ref),
            "decision_id": f"R3C-{self.run_id}-{sequence:06d}",
            "command": LABELS[command], "score": float(score) if valid else None,
            "reason": self.controller.last_reason, "source_commit": self.source_commit,
            "missing": ["gaze", "hand_motion"],
        }


def examples():
    policy = Policy(enter_threshold=.6, hold_threshold=.4, enter_streak=2,
                    exit_streak=1, name="interface_example")
    normal = OfflineCandidate(policy, run_id="example-normal")
    normal_rows = [normal.step(128 * (i + 1), "CLOSE", .9, input_ref=f"normal-{i}")
                   for i in range(3)]
    reject = OfflineCandidate(policy, run_id="example-reject")
    reject_row = reject.step(128, "CLOSE", .3, input_ref="reject-0")
    missing = OfflineCandidate(policy, run_id="example-missing")
    missing_row = missing.step(128, "REJECT", float("nan"), valid=False, input_ref="missing-0")
    recovery = OfflineCandidate(policy, run_id="example-recovery")
    recovery_rows = [
        recovery.step(128, "CLOSE", .9, input_ref="recovery-0"),
        recovery.step(256, "CLOSE", .9, input_ref="recovery-1"),
        recovery.step(640, "CLOSE", .9, input_ref="recovery-gap"),
        recovery.step(768, "CLOSE", .9, input_ref="recovery-2"),
    ]
    return {"normal": normal_rows, "reject": reject_row,
            "missing": missing_row, "recovery": recovery_rows}
