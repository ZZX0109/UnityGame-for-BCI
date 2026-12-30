"""B17. Offline clock fits for already-windowed, synchronously numbered features."""

from math import isfinite

from elbow import number

STREAMS = ("gaze", "motion", "emg", "eeg")
STEP_S = 0.1
LIMITS = dict(
    drift_ppm=200,
    sync_error_ms=4.0,
    event_jump_ms=6.0,
    sample_error_ms=5.0,
    loss_fraction=0.02,
    unusable_fraction=0.02,
    longest_gap_windows=2,
    reception_ms=150.0,
    feedback_ms=250.0,
)


def index(value, name):
    if type(value) is not int or value < 0:
        raise ValueError(f"invalid {name}")
    return value


def clock_summary(session, name):
    """Keep the last common pulse out of the fit. No correction for packet loss."""
    source = session["streams"][name]
    side = index(session["side"], "side")
    if (
        side not in (1, 2)
        or index(source["side"], "stream side") != side
        or source["session"] != session["session"]
        or source["kind"] != name
    ):
        raise ValueError("wrong session, side or modality")
    events, local = session["events"], source["events"]
    if len(events) != len(local) or len(events) < 4:
        raise ValueError("need >=4 paired triggers")
    times, seen = [], set()
    for (eid, master), (key, device) in zip(events, local):
        if not isinstance(eid, str) or key != eid or eid in seen:
            raise ValueError("duplicate or mismatched common trigger")
        seen.add(eid)
        x, y = number(device, "device trigger"), number(master, "master trigger")
        if times and (x <= times[-1][0] or y <= times[-1][1]):
            raise ValueError("non-monotone triggers")
        times.append((x, y))
    train = times[:-1]
    mx, my = [sum(v) / len(train) for v in zip(*train)]
    scale = sum((x - mx) * (y - my) for x, y in train) / sum((x - mx) ** 2 for x, y in train)
    offset = my - scale * mx
    errors = [1000 * (scale * x + offset - y) for x, y in times]
    ppm = (scale - 1) * 1e6
    if not all(map(isfinite, [scale, offset, ppm, *errors])):
        raise ValueError("invalid affine fit")
    rejected = []
    if abs(ppm) > LIMITS["drift_ppm"]:
        rejected.append("drift")
    if max(map(abs, errors)) > LIMITS["sync_error_ms"]:
        rejected.append("sync_error")
    if any(abs(x - y) > LIMITS["event_jump_ms"] for x, y in zip(errors, errors[1:])):
        rejected.append("clock_jump")
    n = index(session["windows"], "windows")
    if not 0 < n <= 864000 or times[0][1] > 0.0 or times[-1][1] < (n - 1) * STEP_S:
        raise ValueError("feature windows outside trigger span")
    values, prev_t, prev_receipt, prev_seq = {}, None, None, -1
    worst_gap, max_jitter, max_lag, max_feedback = 0, 0.0, 0.0, 0.0
    missing_quality = 0
    for seq, captured, received, feedback, score in source["packets"]:
        index(seq, "sequence")
        instant = scale * number(captured, "captured") + offset
        received = number(received, "received")
        feedback = number(feedback, "feedback")
        if (
            seq >= n
            or seq <= prev_seq
            or (prev_t is not None and (instant <= prev_t or received < prev_receipt))
        ):
            raise ValueError("packet order, duplicate or clock reversal")
        jitter = abs(instant - seq * STEP_S) * 1000
        lag, delay = (received - instant) * 1000, (feedback - instant) * 1000
        if lag < -1e-6 or feedback < received:
            rejected.append("causality")
        if score is None:
            missing_quality += 1
        elif not (-1 if name != "gaze" else 0) <= number(score, "score") <= 1:
            raise ValueError("invalid feature score")
        else:
            values[seq] = score
        max_jitter, max_lag = max(jitter, max_jitter), max(lag, max_lag)
        max_feedback = max(delay, max_feedback)
        worst_gap = max(worst_gap, seq - prev_seq - 1)
        prev_t, prev_receipt, prev_seq = instant, received, seq
    # Count runs of both absent packets and present packets flagged invalid.
    good = [-1, *values, n]
    worst_gap = max(worst_gap, max(b - a - 1 for a, b in zip(good, good[1:])))
    loss = 1 - len(source["packets"]) / n
    for reason, value in [
        ("sample_error_ms", max_jitter),
        ("loss_fraction", loss),
        ("unusable_fraction", 1 - len(values) / n),
        ("longest_gap_windows", worst_gap),
        ("reception_ms", max_lag),
        ("feedback_ms", max_feedback),
    ]:
        if value > LIMITS[reason] + 1e-9:
            rejected.append(reason)
    result = dict(
        offset_s=offset,
        drift_ppm=ppm,
        fit_max_ms=max(map(abs, errors[:-1])),
        holdout_error_ms=errors[-1],
        missing_fraction=loss,
        invalid_windows=missing_quality,
        longest_gap_windows=worst_gap,
        max_jitter_ms=max_jitter,
        max_receive_ms=max_lag,
        max_feedback_ms=max_feedback,
        rejected=sorted(set(rejected)),
    )
    return result, values


def synchronize(session):
    if (
        session["schema"] != "cup-clocks/1"
        or session["origin"] != "synthetic"
        or set(session["streams"]) != set(STREAMS)
    ):
        raise ValueError("expected synthetic cup-clocks/1 with four named streams")
    return align_streams(session)


def align_streams(session):
    """Apply identical timing checks after the caller validates the source contract."""
    quality, streams = {}, {}
    for name in STREAMS:
        try:
            quality[name], streams[name] = clock_summary(session, name)
        except (ValueError, KeyError, TypeError, ArithmeticError) as exc:
            quality[name] = dict(rejected=[str(exc)])
    n = index(session["windows"], "windows")
    if n < 1 or n > 864000:
        raise ValueError("unsupported session duration")
    valid = all(not r["rejected"] for r in quality.values())
    # Reject an entire session on a timing failure. Missing modality values remain
    # null at their own sequence positions; never fabricate a simultaneous window.
    rows = [tuple(streams[k].get(i) for k in STREAMS) for i in range(n)] if valid else None
    report = dict(
        accepted=valid,
        streams=quality,
        windows=n,
        complete_windows=sum(None not in row for row in rows) if valid else None,
    )
    return report, rows
