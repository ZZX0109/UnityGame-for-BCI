"""Versioned intent stream. Scope data is opt-in and stays on the local computer."""
import json
import socket
import time
import uuid

import numpy as np

from .decoder import Decoder, THRESHOLD
from .sources import WIRE_LIMIT, checked, decode_step

VERSION = "neuralife.motor/1"
LIVE_MAX_AGE_NS = 250_000_000
COMMANDS = ("OPEN", "CLOSE", "REST", "HOLD", "REJECT", "STOP")


def scope(samples, history, picks, hz, *, include=True):
    """Return None for an unrepresentable spectrum even with display off."""
    out = {}
    if include:
        out = {key: samples[:, i].round(6).tolist() for key, i in zip(("c3", "c4", "cz"), picks)}
    if len(history) >= hz:
        x = history[-hz:, picks]
        # Mean one-sided power density of three derivations, 1 Hz bins.
        w = np.hanning(hz)
        y = np.fft.rfft((x-x.mean(0))*w[:, None], axis=0)
        psd = 2*np.mean(abs(y)**2, axis=1)/(hz*(w@w))
        band = psd[1:41]
        if not np.all((band >= 0) & (band < WIRE_LIMIT)):
            return None
        if include:
            out["power"] = band.tolist()
    return out


def decode(blocks, origin, model, *, show_scope=False, session=None):
    for row, _ in _decode_checked(checked(blocks, origin), origin, model, show_scope, session):
        yield row


def _decode_checked(blocks, origin, model, show_scope, session):
    """Pair each packet with its first new sample's time, kept off the wire."""
    if origin not in ("synthetic", "recorded", "live"):
        raise ValueError("unknown sample source")
    session = session or uuid.uuid4().hex
    seq, t, count = 0, 0, 0
    command, prediction, score, reason = "REST", None, None, "warmup"
    quality = "ok"

    def packet(decision=False, **extra):
        return dict(v=VERSION, session=session, origin=origin, side="right", model=model.method,
                    hz=int(b.hz), channels=len(b.names), unit=unit, seq=seq, tMs=t,
                    decision=decision, command=command, prediction=prediction,
                    quality=quality, reason=reason, score=score, **extra), first_ns

    def quality_window(samples, previous):
        # Use identical units and a full second of observed samples for both
        # the usual block boundary and the final, incomplete decoder block.
        display = samples*1e6 if unit == "uV" and model.method != "sim32" else samples
        window = np.concatenate((previous,display))[-hz:]
        flat = len(window)==hz and np.any(np.ptp(window,axis=0)==0)
        return display,window,flat

    for b in blocks:
        model.check(b)
        if not seq:
            unit = b.unit if b.unit.startswith("GDF:") else "uV"
            hz = int(b.hz)
            step = decode_step(hz)
            decoder = Decoder(model, hz)
            picks = [b.names.index(n) for n in ("C3", "C4", "Cz")]
            pending = np.empty((0, len(b.names)))
            history = pending
            first_ns = b.device_ns
            yield packet()
            seq += 1
        pos = 0
        while pos < len(b.data):
            # A step can start partway through a block and finish several
            # blocks later. The model's older feature history is separate.
            if origin == "live" and not len(pending):
                first_ns = b.device_ns + round(pos*1_000_000_000/hz)
            end = min(len(b.data), pos + step-len(pending))
            # Check in source units before any scaling. A later overflow
            # cannot hide an earlier invalid flag or move its sample clock.
            x = np.asarray(b.data[pos:end], dtype=float)
            bound = WIRE_LIMIT/1e6 if b.unit == "V" else WIRE_LIMIT
            valid = np.asarray(b.valid[pos:end], bool) & (np.abs(x) < bound).all(axis=1)
            pos = end
            bad = np.flatnonzero(~valid)
            if len(bad):
                command, quality, reason = "STOP", "lost", "invalid_signal"
                prediction = score = None
                t = round((count+len(pending)+int(bad[0])+1)*1000/hz)
                yield packet()
                return
            # Ofner fitting uses volts for known physical dimensions.
            if model.method != "sim32" and b.unit == "uV":
                x = x * 1e-6
            elif model.method == "sim32" and b.unit == "V":
                x = x * 1e6
            pending = np.concatenate((pending, x))
            if len(pending) != step:
                continue
            samples, pending = pending, pending[:0]
            count += step
            t = round(count*1000/hz)
            display, history, flat = quality_window(samples,history)
            fields = scope(display, history, picks, hz, include=show_scope)
            if flat or fields is None:
                command, quality = "STOP", "lost"
                reason = "flat_channel" if flat else "invalid_signal"
                prediction = score = None
                yield packet()
                return
            # A fault in the final complete window takes precedence over
            # the time limit. Neither terminal path can emit a decision.
            if t >= 600000:
                command, reason, prediction, score = "STOP", "duration", None, None
                yield packet()
                return
            result = decoder.feed(samples, seq % 2 == 0)
            if result:
                prediction, score = result
                command = prediction if score >= THRESHOLD else "REJECT"
                reason = "" if command != "REJECT" else "low_score"
            yield packet(result is not None, **fields)
            seq += 1
    t = max(t+1, round((count+len(pending))*1000/hz))
    # A transport boundary alone never closes a window. Once the reader
    # finishes, check the unconsumed tail without padding or classifying it.
    reason = "end"
    if len(pending):
        display, window, flat = quality_window(pending,history)
        if flat:
            quality, reason = "lost", "flat_channel"
        elif scope(display, window, picks, hz, include=False) is None:
            quality, reason = "lost", "invalid_signal"
    command, prediction, score = "STOP", None, None
    yield packet()


def external(rows):
    """Validate external decoder output. No target/annotation to command conversion."""
    last, closed, done, identity = -1, False, False, None
    previous, prior = "REST", {}
    for i, p in enumerate(rows):
        if not isinstance(p, dict) or not {"session","model","command","seq","tMs","v","side",
                                         "quality","origin","decision"} <= p.keys():
            raise ValueError("missing external packet fields")
        if not all(isinstance(p[k], str) and p[k].strip() for k in ("session","model")) or len(p["model"])>80 or len(p["session"])>96:
            raise ValueError("invalid external identity")
        if any(p.get(k) is not None for k in ("power","c3","c4","cz")) or any(
                p.get(k) is not None and not isinstance(p[k],str) for k in ("prediction","reason")):
            raise ValueError("invalid external payload")
        current = (p["session"], p["model"], p.get("hz"), p.get("channels"), p.get("unit"))
        cmd, score = p["command"], p.get("score")
        t = p["tMs"]
        if (p["origin"] != "external" or p["v"] != VERSION or p["side"] != "right"
                or identity not in (None, current) or type(p["seq"]) is not int or p["seq"] != i
                or type(t) is not int or not last < t <= last+250 or t > 600000 or done
                or (i == 0 and (cmd != "REST" or t != 0)) or cmd not in COMMANDS
                or type(p["decision"]) is not bool
                or (score is not None and (type(score) not in (float,int) or not 0 <= score <= 1))
                or (cmd != "STOP" and i and (t+24)//25 == (last+24)//25)
                or (not p["decision"] and cmd not in (previous,"HOLD","REST","STOP"))
                or (cmd == "HOLD" and not closed)
                or any(k in p for k in ("actual", "target", "truth", "label", "joints"))):
            raise ValueError("invalid external intent")
        if cmd=="STOP":
            if (p["decision"] or score is not None or p.get("prediction") is not None or
                    p["quality"] not in ("ok","lost") or p["quality"]=="lost" and not (p.get("reason") or "").strip()):
                raise ValueError("invalid external STOP")
        elif p["quality"]!="ok":
            raise ValueError("invalid external quality")
        elif not p["decision"]:
            # A compact heartbeat may omit the estimate, but never invent a new one.
            if any(p.get(k) is not None and (cmd!=previous or p[k]!=prior.get(k))
                   for k in ("prediction","score","reason")) and not (
                       i==0 and p.get("prediction") is None and score is None and p.get("reason")=="warmup"):
                raise ValueError("inconsistent external heartbeat")
        if i==0 or p["decision"] or previous!=cmd:
            prior = p
        previous = cmd
        identity, closed, done, last = current, cmd in ("CLOSE", "HOLD"), cmd == "STOP", t
        yield p
    if not done:
        raise ValueError("missing STOP")


def encode(row):
    return json.dumps(row, allow_nan=False, separators=(",", ":"))


def publish_live(source, model, session, *, show_scope=False, port=17540):
    """Site-supplied read-only Block iterator. Loopback Unity receiver only."""
    if not session:
        raise ValueError("use the fresh Unity session nonce")

    last_check_ns = None
    last_sent_ms = None

    def monotonic():
        # A single fragment can produce multiple writes. Track both arrivals
        # and writes, including the interval between two consecutive fragments.
        nonlocal last_check_ns
        now = time.monotonic_ns()
        if last_check_ns is not None and now < last_check_ns:
            raise ValueError("future or stale live clock: monotonic time reversed")
        last_check_ns = now
        return now

    def fresh():
        for b in checked(source, "live"):
            # Reject an invalid transport before interpreting any sample loss.
            last_ns = b.device_ns + round((len(b.data)-1)*1_000_000_000/int(b.hz))
            received_ns = monotonic()
            if last_ns > received_ns or received_ns - b.device_ns > LIVE_MAX_AGE_NS:
                raise ValueError("future or stale live samples")
            yield b

    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        for row, first_ns in _decode_checked(fresh(), "live", model, show_scope, session):
            row["sentMs"] = time.time_ns()//1_000_000
            payload = encode(row).encode()
            # A fresh sentMs must not renew a delayed decision or heartbeat.
            # A STOP from an already validated source carries no estimate.
            if row["command"] != "STOP":
                if last_sent_ms is not None and row["sentMs"] < last_sent_ms:
                    raise ValueError("live send clock reversed")
                if monotonic() - first_ns > LIVE_MAX_AGE_NS:
                    raise ValueError("future or stale live samples before send")
            sock.sendto(payload, ("127.0.0.1", port))
            last_sent_ms = row["sentMs"]
