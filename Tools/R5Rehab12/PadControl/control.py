"""Feedback based solely on the preceding simulated sensors and joint encoders."""

from scene import LIMIT, Command, base, reference


def profile(t):
    t = max(0.0, min(1.0, t))
    return 1.5 * t * t if t < 2 / 3 else 1.0 - 3 * (1.0 - t) ** 2


class Feedback:
    """A virtual gripper. No object seed, geometry, physical label or evaluator is supplied."""

    def __init__(self, policy="adaptive"):
        if policy not in ("adaptive", "fixed", "high", "landing"):
            raise ValueError(policy)
        self.policy = policy
        self.load = 9.6 if policy == "high" else 4.8
        self.contact_run = self.support_run = self.lost = 0
        self.stop = ""
        self.stop_tick = self.release = self.touchdown = -1
        self.hold_height = None
        self.start_pads = None
        self.start_return = None
        self.support_at_release = 0
        self.raised = 0
        self.build = 0
        self.last_slip = 0.0
        self.prev_y = 0.0

    def abort(self, k, why, stage):
        if not self.stop:
            self.stop_tick = k
            self.stop = why
            self.start_return = max(0.0, min(0.064, stage))

    def step(self, k, s, encoders):
        up = 0.064 * profile(min(k - 64, 204 - k) / 54)
        pads = (0.038 * base.smooth((k - 2) / 51),) * 5
        self.contact_run = self.contact_run + 1 if s.both else 0
        self.support_run = self.support_run + 1 if s.support > LIMIT else 0
        if self.policy == "landing":
            # A controlled comparison, identical to the clock-driven controller until
            # the last part of the return. No grasp adjustment, drift or slip feedback.
            if k < 187:
                return reference(k)
            up = reference(k).lift
        elif (
            k > 8
            and self.release < 0
            and (
                abs(s.y) > 0.008
                or abs(s.x) > 0.017
                or (abs(s.y) > 0.0045 and abs(s.y - self.prev_y) > 0.00024)
            )
        ):
            self.abort(k, "drift", 0.0 if k <= 64 else s.stage)
        self.prev_y = s.y
        if k < 64 and not self.stop:
            if self.contact_run >= 2:
                self.build += 1
            else:
                self.build = max(0, self.build - 1)
            return Command(up, pads, 0.55 + (self.load - 0.55) * base.smooth(self.build / 10))
        if k == 64 and self.contact_run < 3:
            self.abort(k, "no_opposition", 0.0)
        slip = s.stage - s.z
        if 64 < k < 185 and not self.stop and self.release < 0:
            self.lost = 0 if s.both else self.lost + 1
            if self.lost >= 3:
                self.abort(k, "lost_contact", s.stage)
            elif slip > 0.009:
                self.abort(k, "slip", s.stage)
            elif (
                self.policy == "adaptive"
                and s.both
                and slip > max(0.0001, self.last_slip)
                and self.load < 9.6
            ):
                self.load = min(9.6, self.load + min(2.4, (slip - self.last_slip) * 11500))
                self.raised += 1
        self.last_slip = slip
        # Abort is latched. Return without another attempt or an airborne open command.
        if self.stop:
            up = self.start_return * (1 - base.smooth((k - self.stop_tick) / 44))
        pads = (0.038,) * 5
        if (k >= 187 or self.stop) and self.hold_height is None and s.support > LIMIT:
            self.hold_height = (
                min(0.064, max(0.0, s.stage)) if self.stop_tick < 0 or self.stop_tick > 64 else 0.0
            )
            self.touchdown = k
        if self.hold_height is not None:
            if self.release < 0 and s.support <= LIMIT:
                self.hold_height = max(-0.0004, self.hold_height - 0.00012)
            up = self.hold_height
        elif k >= 204:
            up = max(-0.0004, -(k - 204) * 0.00006)
        # Release starts from each measured pad position, not the common closing target.
        if (k >= 218 or self.stop) and self.release < 0 and self.support_run >= 3:
            self.release = k
            self.support_at_release = self.support_run
            self.start_pads = tuple(max(0.0, min(0.038, v)) for v in encoders)
        if k >= 232 and self.release < 0:
            self.abort(k, "missing_support", s.stage)
        load = self.load if not self.stop or self.stop_tick > 64 else 0.55
        if self.release >= 0:
            t = k - self.release
            load = min(load, max(1.0, load * (1 - base.smooth(t / 7))))
            pads = tuple(x * (1 - base.smooth(t / 30)) for x in self.start_pads)
        return Command(up, pads, load)
