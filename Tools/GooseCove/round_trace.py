"""Replay the visible board and the order of transfer evidence in goose-cove/2."""
import math
import re


STORES = ("Stored", "Matched", "Won")
INTERRUPT = {"paused", "focus_lost", "disabled"}
FAILED = INTERRUPT | {"tracking_lost", "support_lost", "invalid_pose", "tracking_changed",
                      "timeout", "outside", "outside_limits", "not_lifted", "stale_or_owner_changed",
                      "unconfirmed_release", "unconfirmed_entry_or_stale", "round_cancelled", "recenter"}
META = INTERRUPT | {"setup_blocked", "level_capped", "start", "round_end", "center"}
CLOSE = INTERRUPT | {"quit", "reset", "destroyed", "center"}


class Trace:
    def __init__(self):
        self.expected = 1
        self.latest = 0
        self.active = self.terminal = None
        self.taken, self.tray = set(), []

    def step(self, row, prior, n):
        def check(ok, message):
            if not ok:
                raise ValueError(f"Line {n}: {message}")

        act, ticket, item, hand = (row[k] for k in ("action", "ticket", "id", "hand"))
        for key in ("ticket", "serial", "id", "hand", "epoch", "observations", "swapId"):
            check(type(row.get(key)) is int, f"bad {key}")
        check(row["serial"] == self.expected and row["epoch"] >= prior["epoch"] > 0, "event order")
        self.expected += 1
        check(row["purpose"] in ("Practice", "Assessment"), "unknown purpose")
        check(isinstance(row["buildGuid"], str) and re.fullmatch("[0-9a-fA-F]{32}|", row["buildGuid"]),
              "invalid build guid")
        assess = row["purpose"] == "Assessment"
        carry = row["input"] in ("PinchPractice", "ExternalHold")
        check(type(row.get("assistedRetry")) is bool and (not row["assistedRetry"] or carry), "bad assistance")
        if assess:
            check(not row["assistedRetry"] and act not in ("undo", "hint_request", "near_retry"), "assisted assessment")
            if row["attempts"]:
                check(row["policy"] == "Fixed" and row["side"] != "Either" and
                      row["input"] in ("ControllerRay", "ExternalHold"), "invalid assessment setup")
        if self.terminal:
            check(act == "round_end", "continued after terminal state")
        if act == "round_end":
            check(row["endReason"] == self.terminal if self.terminal else row["endReason"] in CLOSE, "wrong end reason")
        else:
            check(row["endReason"] == "", "premature end reason")
        check(row["attempts"] == prior["attempts"] + int(act == "held" or (act in STORES and not carry)),
              "missing attempt")
        check(row["hints"] == prior["hints"] + int(act == "hint_request" and item >= 0), "hint count")
        check(row["interruptions"] == prior["interruptions"] + int(act in FAILED and ticket > 0),
              "interruption count")
        count, peak, gap = (row[k] for k in ("observations", "peakRise", "largestGap"))
        check(all(type(x) in (float, int) and math.isfinite(x) and x >= 0 for x in (peak, gap))
              and count >= 0 and gap <= .15, "bad transfer measurements")
        if act != "near_retry":
            check(row["swapId"] == -1, "unexpected recovery")
        valid_item = 0 <= item < 3 * row["goal"]
        if act == "held":
            check(carry and self.active is None and ticket > self.latest and valid_item and
                  item not in self.taken and len(self.tray) < 7, "invalid hold")
            check(count == peak == gap == 0, "non-empty start")
            self.latest = ticket
            self.active = (row["epoch"], ticket, item, hand)
            self.lifted = self.entered = self.opened = self.failed = self.retry = False
            self.enter_count = self.lift_count = 0
        elif self.active is not None:
            check(self.active == (row["epoch"], ticket, item, hand), "transfer changed owner or ticket")
            check(count >= prior["observations"] and peak >= prior["peakRise"] and gap >= prior["largestGap"],
                  "measurement regression")
            if self.failed:
                if act == "near_retry":
                    check(not self.retry and 0 <= row["swapId"] < 3 * row["goal"] and row["swapId"] != item,
                          "invalid recovery swap")
                    self.retry = True
                else:
                    check(act == "auto_return", "missing automatic return")
                    self.active = None
            elif act in FAILED:
                self.failed = True
            elif act == "lift":
                check(not (self.lifted or self.opened) and count > 0 and peak >= row["lift"] > 0, "invalid lift")
                self.lifted, self.lift_count = True, count
            elif act in ("tray_enter", "tray_exit"):
                check(self.lifted and not self.opened and self.entered == (act == "tray_exit")
                      and count > max(self.enter_count, self.lift_count), "invalid basket transition")
                self.entered, self.enter_count = not self.entered, count
            elif act == "opening_observed":
                check(not self.opened, "duplicate opening")
                self.opened = True
            else:
                check(act in STORES and self.entered and self.opened, "missing release evidence")
                self.active = None
        else:
            check(ticket == count == gap == peak == 0, "orphan transfer")
            if act in STORES:
                check(not carry, "missing hold")
            elif act == "undo":
                check(self.tray and self.tray.pop() == item, "wrong undo")
                self.taken.remove(item)
            elif act == "hint_request":
                check(item == -1 or (valid_item and item not in self.taken), "unavailable hint")
            else:
                check(act in META and item == -1 and hand == -1, "unexpected event")
        if act in STORES:
            check(valid_item and item not in self.taken and len(self.tray) < 7, "duplicate or hidden goose")
            self.taken.add(item)
            self.tray.append(item)
            if sum(t // 3 == item // 3 for t in self.tray) == 3:
                self.tray = [t for t in self.tray if t // 3 != item // 3]
                expected = "Won" if len(self.taken) == 3 * row["goal"] else "Matched"
            else:
                expected = "Stored"
            check(act == expected, "wrong triple")
            if act == "Won":
                self.terminal = "won"
            elif assess and len(self.tray) == 7:
                self.terminal = "tray_full"
        check(row["slots"] == len(self.tray), "tray mismatch")
