"""Deterministic, offline engineering probes for a bimanual reach and index flexion.

No hardware output, human data, patient model or clinical scoring. The independent
variables are synthetic kinematic proxies, not measurements of strength or fatigue.
Coordinates are displacements relative to each wrist's initial position. The two
hands use mirrored lateral axes. x is lateral, y upward, z forward, all in mm.
Run 'python -B motion.py' for portable JSON, or call demo_cases() and metrics().
"""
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


def _number(x):
    if isinstance(x, bool) or not isinstance(x, (float, int)) or not math.isfinite(x):
        raise ValueError("Expected a finite numeric sample")
    return float(x)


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
