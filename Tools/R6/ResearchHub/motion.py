"""Deterministic, offline engineering probes for a bimanual reach and index flexion.

No hardware output, human data, patient model or clinical scoring. The independent
variables are synthetic kinematic proxies, not measurements of strength or fatigue.
Coordinates are displacements relative to each wrist's initial position. The two
hands use mirrored lateral axes. x is lateral, y upward, z forward, all in mm.
Run 'python -B motion.py' for portable JSON, or call demo_cases() and metrics().
Use segmented_metrics(frames) for irregular clocks and optical tracking gaps.
"""
import cmath
import json
import math
import random

TARGET = (60.0, 90.0, 320.0)
CASES = {
    "baseline": ("基准动作", "双腕沿镜像方向同步伸手，食指单独弯曲，目标前伸 320 mm。"),
    "weakness": ("肌力不足模拟", "将双臂运动输出和食指弯曲缩至 72%，仅作输出受限的运动学代理。"),
    "tremor": ("震颤扰动", "在双腕轨迹中叠加渐入渐出的 5 Hz 振荡，随机种子决定相位。"),
    "limited": ("幅度受限", "平滑限制双腕向前位移，最大前伸 210 mm，保留横向和垂直分量。"),
    "slow": ("动作迟缓", "把完成相同动作的时间从 1.6 秒延长到 2.56 秒。"),
    "coupling": ("手指耦合", "食指弯曲时，中指产生其 60% 的伴随弯曲，腕部轨迹不变。"),
    "asymmetry": ("左右不对称", "左臂的前伸幅度降至右臂的 65%，右手轨迹保持原样。"),
    "fatigue": ("疲劳扰动", "随动作进程逐渐降低增量输出，末段速度增益为起始的一半。"),
    "trunk": ("躯干代偿", "躯干前移分担 90 mm，手臂相对躯干的前伸减少同等距离，腕部仍到达目标。"),
}
_AXES = ("x_mm", "y_mm", "z_mm")
_OPTIONAL = ("trunk_mm", "left_z_mm", "index_deg", "middle_deg")
_STREAM_KEYS = ("run_id", "trial_id", "session", "session_id", "clock_id", "side")


def _number(x):
    if isinstance(x, bool) or not isinstance(x, (float, int)):
        raise ValueError("Expected a finite numeric sample")
    try:
        value = float(x)
    except OverflowError as exc:
        raise ValueError("Sample exceeds floating-point range") from exc
    if not math.isfinite(value):
        raise ValueError("Expected a finite numeric sample")
    return value


def _continues(a, b):
    """Never differentiate or interpolate across a tagged stream boundary."""
    for key in _STREAM_KEYS:
        if key in a or key in b:
            value = a.get(key)
            if type(value) not in (str, int) or value == "":
                return False
            if type(b.get(key)) is not type(value) or b[key] != value:
                return False
    for key in ("seq", "sample_index"):
        if key in a or key in b:
            if type(a.get(key)) is not int or type(b.get(key)) is not int:
                return False
            if not 0 <= a[key] == b[key] - 1:
                return False
    return True


def _fft(values):
    """Radix-2 transform, used only on power-of-two padded speed traces."""
    n = len(values)
    j = 0
    for i in range(1, n):
        bit = n // 2
        while bit & j:
            j ^= bit
            bit //= 2
        j |= bit
        if j > i:
            values[i], values[j] = values[j], values[i]
    half = 1
    while half < n:
        root = cmath.exp(-1j * math.pi / half)
        for start in range(0, n, half * 2):
            phase = 1
            for i in range(start, start + half):
                a, b = values[i], phase * values[i + half]
                values[i], values[i + half] = a + b, a - b
                phase *= root
        half *= 2


def sparc(speed, fs_hz, *, cutoff_hz=10.0, threshold=0.05):
    """Spectral arc length of one discrete reach, using nonnegative speed.

    Convention: https://github.com/siva82kb/SPARC/blob/master/scripts/smoothness.py
    Pad to 16 times the next power of two. Normalize magnitudes by DC (the
    maximum for speed), then frequencies by the last above-threshold bin
    within the cutoff and Nyquist. Higher values correspond to smoother
    profiles. Return None for <8 speeds, zero motion or no usable bandwidth.
    """
    fs_hz, cutoff_hz, threshold = map(_number, (fs_hz, cutoff_hz, threshold))
    if fs_hz <= 0 or cutoff_hz <= 0 or not 0 < threshold < 1:
        raise ValueError("Bad sampling frequency, cutoff or spectral threshold")
    values = [_number(v) for v in speed]
    if any(v < 0 for v in values):
        raise ValueError("SPARC requires speed, not signed velocity")
    if len(values) < 8 or not any(values):
        return None
    size = 16 * (1 << (len(values) - 1).bit_length())
    peak = max(values)
    values = [v / peak for v in values] + [0.0] * (size - len(values))
    _fft(values)
    last = int(min(0.5, cutoff_hz / fs_hz) * size)
    mag = [abs(v) / abs(values[0]) for v in values[:last + 1]]
    while last and mag[last] < threshold:
        last -= 1
    if not last:
        return None
    return -math.fsum(math.hypot(1 / last, mag[i] - mag[i-1])
                      for i in range(1, last + 1))


def metrics(series, target=None):
    """Evaluate a uniformly sampled 3D trajectory of at least four points.

    Path efficiency = displacement / sampled arc length. Smoothness is an
    engineering index, -log(1 + T^5 * integral(|jerk|^2) / displacement^2).
    It uses a third finite difference; compare like sampling and filtering.
    Higher (closer to zero) means smoother. Undefined values and wholly absent
    optional channels are omitted. A partially missing channel raises ValueError.
    Optional target is an absolute coordinate in the input frame, in mm.
    """
    rows = list(series)
    if len(rows) < 4 or any(not isinstance(r, dict) for r in rows):
        raise ValueError("Expected at least four frame dictionaries")
    if any(r.get("valid", True) is not True for r in rows):
        raise ValueError("Segment at invalid frames before computing metrics")
    if any(not _continues(a, b) for a, b in zip(rows, rows[1:])):
        raise ValueError("Segment at stream changes or gaps in seq or sample_index")

    def column(key):
        if not all(key in r for r in rows):
            raise ValueError("Missing or incomplete channel: " + key)
        return [_number(r[key]) for r in rows]

    t = column("t_ms")
    step = t[1] - t[0]
    if step <= 0 or any(not math.isclose(b - a, step, rel_tol=1e-6)
                        for a, b in zip(t, t[1:])):
        raise ValueError("Expected uniform, strictly increasing timestamps")
    dt = step / 1000.0
    elapsed = (t[-1] - t[0]) / 1000.0
    xyz = list(zip(*(column(k) for k in _AXES)))
    segments = [math.dist(a, b) for a, b in zip(xyz, xyz[1:])]
    arc = math.fsum(segments)
    displacement = math.dist(xyz[0], xyz[-1])
    out = {
        "时长 (s)": elapsed,
        "路径长度 (mm)": arc,
        "峰速 (mm/s)": max(segments) / dt,
        "前伸量 (mm)": xyz[-1][2] - xyz[0][2],
    }
    if arc > 1e-8:
        out["路径效率 (%)"] = 100 * min(1.0, displacement / arc)
        spectral = sparc((d / dt for d in segments), 1 / dt)
        if spectral is not None:
            out["SPARC (无量纲)"] = spectral
    if displacement > 1e-8:
        diff = xyz
        for _ in range(3):
            diff = [tuple((v - u) / dt for u, v in zip(a, b))
                    for a, b in zip(diff, diff[1:])]
        integral = dt * math.fsum(v * v for jerk in diff for v in jerk)
        out["平滑度 (无量纲)"] = -math.log1p(elapsed**5 * integral / displacement**2)
    if target is not None:
        out["右手终点误差 (mm)"] = math.dist(xyz[-1], tuple(map(_number, target)))

    def has(key):
        return any(key in r for r in rows)

    if has("trunk_mm"):
        trunk = column("trunk_mm")
        out["躯干前移 (mm)"] = max(trunk) - trunk[0]
        out["手臂净前伸 (mm)"] = out["前伸量 (mm)"] - (trunk[-1] - trunk[0])
    if has("left_z_mm"):
        left = column("left_z_mm")
        out["左右前伸最大差 (mm)"] = max(
            abs((p[2] - xyz[0][2]) - (l - left[0])) for p, l in zip(xyz, left))
    for key, label in [("index_deg", "食指活动幅度 (°)"), ("middle_deg", "中指活动幅度 (°)")]:
        if has(key):
            v = column(key)
            out[label] = max(v) - min(v)
    return {k: round(v, 4) for k, v in out.items()}


def _regularize(part, intervals):
    """Interpolate only within a continuous interval. Preserve both endpoints."""
    start, end = part[0]["t_ms"], part[-1]["t_ms"]
    keys = list(_AXES)
    omitted = []
    for key in _OPTIONAL:
        if any(key in row for row in part):
            try:
                for row in part:
                    _number(row.get(key))
            except ValueError:
                omitted.append(key)
            else:
                keys.append(key)
    data = [{k: _number(row[k]) for k in keys} for row in part]
    grid = [dict(data[0], t_ms=0.0)]
    i = 1
    for j in range(1, intervals):
        t = (end - start) * j / intervals
        while i < len(part) - 1 and part[i]["t_ms"] - start < t:
            i += 1
        a, b = part[i-1]["t_ms"], part[i]["t_ms"]
        weight = (t - (a - start)) / (b - a)
        grid.append(dict({k: data[i-1][k] * (1 - weight) + data[i][k] * weight
                          for k in keys}, t_ms=t))
    grid.append(dict(data[-1], t_ms=end - start))
    return grid, omitted


def segmented_metrics(series, target=None, *, step_ms=10.0, max_gap_ms=30.0):
    """Evaluate irregular data one continuous segment at a time.

    For 100 Hz data use the defaults. For other rates choose step_ms near
    the native interval and a dropout threshold appropriate to the source.
    No anti-alias filtering is applied. Linear interpolation can change
    derivative metrics. Compare like sampling, filters and segment lengths.
    Split on explicit invalidity, missing/nonfinite wrist coordinates, gaps
    above max_gap_ms, nonconsecutive frame numbers (seq and/or sample_index),
    and changes to supplied
    run_id, trial_id, session, session_id, clock_id or side. Use one
    strictly increasing timebase even across boundaries. Without indices or
    explicit validity a short missing interval is indistinguishable from
    jitter. Incomplete optional channels are omitted per segment. Coverage uses
    elapsed time, including invalid frames at the ends in the denominator.
    Target error is only computed if the final frame is valid and scored.
    """
    step_ms, max_gap_ms = map(_number, (step_ms, max_gap_ms))
    if min(step_ms, max_gap_ms) <= 0:
        raise ValueError("Expected positive intervals")
    parts, current = [], []
    first = previous = None
    invalid = count = 0
    for row in series:
        if not isinstance(row, dict):
            raise ValueError("Expected frame dictionaries")
        t = _number(row.get("t_ms"))
        if previous is not None and t <= previous:
            raise ValueError("Timestamps must increase, even at dropout")
        if first is None:
            first = t
        count += 1
        valid = row.get("valid", True) is True
        if valid:
            try:
                for k in _AXES:
                    _number(row.get(k))
            except ValueError:
                valid = False
        if current and (not valid or t - previous > max_gap_ms
                        or not _continues(current[-1], row)):
            current = []
        if valid:
            if not current:
                parts.append(current)
            current.append(dict(row, t_ms=t))
        else:
            invalid += 1
        previous = t
    if count < 2:
        raise ValueError("Need a positive observation duration")
    duration = previous - first
    covered = scored = 0.0
    segments = []
    for part in parts:
        start, end = part[0]["t_ms"], part[-1]["t_ms"]
        span = end - start
        covered += span
        entry = dict(start_ms=start, end_ms=end, samples=len(part), metrics={})
        segments.append(entry)
        intervals = round(span / step_ms)
        if len(part) < 4 or intervals < 3:
            entry["reason"] = "too_short"
            continue
        if intervals > 16 * len(part):
            raise ValueError("Requested grid is too fine for the observed data")
        grid, omitted = _regularize(part, intervals)
        result = metrics(grid, target if end == previous else None)
        if len(part) < 9:
            result.pop("SPARC (无量纲)", None)
        entry.update(metrics=result, step_ms=span / intervals,
                     resampled_frames=len(grid), omitted_channels=omitted)
        scored += span
    return dict(segments=segments, duration_ms=duration, frames=count,
                invalid_frames=invalid, coverage_pct=round(100 * covered / duration, 4),
                scored_pct=round(100 * scored / duration, 4))


def _blend(u):
    return u**3 * (10 + u * (-15 + 6 * u))


def simulate(case_id="baseline", seed=42):
    """Return one 100 Hz trial. Values remain synthetic at every stage."""
    name, desc = CASES[case_id]
    phase = random.Random(seed).uniform(0.0, math.tau)
    steps = 256 if case_id == "slow" else 160
    rows = []
    for i in range(steps + 1):
        u = i / steps
        s = _blend(u)
        # Integrating an incremental gain 1 - 0.5*s keeps the trajectory monotonic.
        gain = {"weakness": 0.72, "fatigue": 1 - 0.25 * s}.get(case_id, 1.0)
        x, y, z = (v * s * gain for v in TARGET)
        if case_id == "limited":
            z = 210 * s
        if case_id == "tremor":
            angle = math.tau * 5 * i / 100 + phase
            envelope = 4 * s * (1 - s)
            x += 6 * envelope * math.sin(angle)
            y += 4 * envelope * math.cos(angle)
        index = 60 * gain * _blend(max(0.0, 2 * u - 1))
        rows.append({
            "t_ms": i * 10, "x_mm": x, "y_mm": y, "z_mm": z,
            "left_z_mm": 0.65 * z if case_id == "asymmetry" else z,
            "trunk_mm": 90 * s if case_id == "trunk" else 0.0,
            "index_deg": index, "middle_deg": 0.6 * index if case_id == "coupling" else 0.0,
        })
    return {"id": case_id, "name": name, "series": rows, "metrics": metrics(rows, TARGET),
            "description": desc + " 仅用于合成运动测试，不作医学评估。", "source": "synthetic",
            "seed": seed}


def demo_cases(seed=42):
    return [simulate(k, seed) for k in CASES]


if __name__ == "__main__":
    print(json.dumps(demo_cases(), ensure_ascii=False, allow_nan=False))
