"""E11–16. No access to hidden joints during deployment calibration or solve."""

import re, sys, time, json
from pathlib import Path
import numpy as np
from scipy.spatial.transform import Rotation as Rot
from mocap import frames, MAP, metres
from heading import Moving, axes, horizontal
from body import MASKS, chain, unit, length, Y
from trial import dump, finite, revision


def independent(asf, amc, idx):
    """Separate scalar FK, recursive scipy quaternion composition, CMU XYZ files."""
    s = asf.read_text()
    factor = metres(float(re.search(r":units.*?length\s+(\S+)", s, re.S)[1]))
    deg = "angle deg" in s
    bones = {}
    for part in re.findall(
        r"\bbegin\b(.*?)\bend\b", s.split(":bonedata")[1].split(":hierarchy")[0], re.S
    ):
        row = {l.split()[0]: l.split()[1:] for l in part.splitlines() if l.strip()}
        bones[row["name"][0]] = row
    children = {}
    for l in s.split(":hierarchy")[1].splitlines():
        if len(l.split()) > 1:
            children[l.split()[0]] = l.split()[1:]
    body = amc.read_text()
    rows = {
        q.split()[0]: list(map(float, q.split()[1:]))
        for q in re.split(r"(?m)^\d+\s*$", body)[idx + 1].splitlines()
        if q.strip()
    }

    def r(order, v, degree):
        o = Rot.identity()
        for a, z in zip(order.lower(), v, strict=True):
            o = Rot.from_euler(a, z, degrees=degree) * o
        return o

    degrees = ":DEGREES" in body
    root = {
        l.split()[0]: l.split()[1:]
        for l in s.split(":root")[1].split(":bonedata")[0].splitlines()
        if l.strip()
    }
    keys = dict(zip(root["order"], rows["root"], strict=True))
    out = {
        "root": (np.array(root["position"], float) + [keys["T" + q] for q in "XYZ"])
        * factor
    }

    def descend(k, orient):
        for name in children.get(k, []):
            b = bones[name]
            a = r(b["axis"][3], list(map(float, b["axis"][:3])), deg)
            d = r("".join(q[-1] for q in b.get("dof", [])), rows.get(name, []), degrees)
            pose = orient * a * d * a.inv()
            out[name] = out[k] + pose.apply(
                np.array(b["direction"], float) * float(b["length"][0]) * factor
            )
            descend(name, pose)

    descend(
        "root",
        r(root["axis"][0], list(map(float, root["orientation"])), deg)
        * r(
            "".join(q[-1] for q in root["order"] if q[0] == "R"),
            [keys[q] for q in root["order"] if q[0] == "R"],
            degrees,
        ),
    )
    return out


def calibration(samples, side="R", height=None, span=None, seat=None):
    if not samples or any(np.shape(v) != (3,) for q in samples for v in q.values()):
        raise ValueError("neutral sample shape")
    mask = set(samples[0])
    if mask not in map(set, MASKS) or any(
        set(q) != mask or not finite(q) for q in samples
    ):
        raise ValueError("visible points only")
    points = {k: np.median([q[k] for q in samples], 0) for k in mask}
    left = unit(horizontal(points["Lwrist"] - points["Rwrist"]))
    if length(left) < 0.9:
        raise ValueError("need neutral lateral axis")
    if side not in ("L", "R") or any(
        v is not None and (not np.isfinite(v) or not low < v < high)
        for v, low, high in [(height, 1, 2.5), (span, 1, 2.7), (seat, 0, 1.5)]
    ):
        raise ValueError("invalid personal dimensions")
    scale = (height or 1.72) / 1.72
    root = points.get("pelvis", points["head"] - Y * 0.65 * scale)
    return dict(
        schema="r61.visible/1",
        side=side,
        seat_m=seat,
        root=root.tolist(),
        left=left.tolist(),
        head=points["head"].tolist(),
        scale=scale,
        span=span,
        shoulder_estimate_m=0.38 * scale,
        shoulder_range_m=[0.30 * scale, 0.46 * scale],
        source=sorted(mask),
    )


class Sparse(Moving):
    def __init__(self, cfg, *, landmarks=True):
        if (
            cfg["schema"] != "r61.visible/1"
            or cfg["side"] not in ("L", "R")
            or not finite(cfg)
        ):
            raise ValueError("profile")
        root = np.array(cfg["root"])
        head = np.array(cfg["head"])
        s = cfg["scale"]
        lat = np.array(cfg["left"])
        fw = np.cross(lat, Y)
        # Marker semantics: lowerback and thorax are separate from the shoulder girdle.
        # Fixed stature priors. No subject id, hidden bones or future observations.
        self.landmarks = landmarks
        if landmarks:
            if "pelvis" not in cfg["source"]:
                root = root - 0.09 * s * fw
            trunk = head - root
            chest = root + 0.54 * trunk - 0.02 * s * fw
        else:
            chest = root + 0.76 * (head - root)
        j = dict(head=head, pelvis=root, chest=chest, spine=root + 0.4 * (head - root))
        arm = ((cfg["span"] or 1.72 * s) - cfg["shoulder_estimate_m"]) / 2 - 0.12 * s
        if arm < 0.2 or head[1] - root[1] < 0.2:
            raise ValueError("dimensions")
        if landmarks:
            j["spine"] = root + 0.18 * trunk
            # The wrist landmark is proximal to the fist, not at the fingertips.
            if not cfg["span"]:
                arm = 0.58 * s
        self.seat = cfg["seat_m"]
        for sign, name in [(1, "L"), (-1, "R")]:
            hip = root + 0.10 * sign * lat * s - 0.05 * s * Y
            shoulder = chest + sign * lat * cfg["shoulder_estimate_m"] / 2
            if landmarks:
                hip = root + (0.08 * sign * lat - 0.10 * Y + 0.04 * fw) * s
                shoulder = (
                    root
                    + 0.66 * trunk
                    - 0.02 * s * fw
                    + sign * lat * cfg["shoulder_estimate_m"] / 2
                )
            j[name + "hip"] = hip
            j[name + "shoulder"] = shoulder
            j[name + "knee"] = (
                hip + (0.41 * fw if self.seat is not None else -0.41 * Y) * s
            )
            j[name + "ankle"] = j[name + "knee"] - 0.41 * s * Y
            if landmarks and self.seat is None:
                j[name + "ankle"] = hip - (0.78 * Y + 0.08 * fw) * s
                j[name + "knee"], j[name + "ankle"], _ = chain(
                    hip, j[name + "ankle"], 0.41 * s, 0.41 * s, fw
                )
            j[name + "toe"] = (
                j[name + "ankle"] + ((0.18 if landmarks else 0.14) * fw - 0.06 * Y) * s
            )
            j[name + "elbow"] = shoulder - 0.52 * arm * Y
            j[name + "wrist"] = shoulder - arm * Y
            j[name + "hand"] = j[name + "wrist"] - 0.12 * s * Y
        super().__init__(j)
        self.last_ms = -1
        self.ok = 0
        self.previous = None
        self.lost = False

    def feed(self, ms, obs, confidence=1.0):
        if not np.isfinite(ms) or ms <= self.last_ms:
            raise ValueError("nonmonotonic")
        self.last_ms = ms
        if (
            set(obs) not in map(set, MASKS)
            or not finite(obs)
            or any(np.shape(v) != (3,) for v in obs.values())
            or not (0.6 <= confidence <= 1)
        ):
            self.ok = 0
            self.lost = True
            return dict(
                control=False,
                display=(
                    self.previous
                    if ms - getattr(self, "last_good", -1e6) < 80
                    else None
                ),
                reason="loss",
            )
        if (
            self.previous
            and any(
                length(obs[s + "wrist"] - self.previous[s + "wrist"]) > 0.18
                for s in "LR"
            )
            and ms - self.last_good < 120
        ):
            self.lost = True
            self.ok = 0
            return dict(control=False, display=None, reason="relabel_or_jump")
        if self.lost and self.previous:
            cost = lambda a, b: length(obs[a + "wrist"] - self.previous[b + "wrist"])
            if cost("L", "L") + cost("R", "R") > cost("L", "R") + cost("R", "L") + 0.08:
                self.ok = 0
                return dict(control=False, display=None, reason="relabel")
        ans = self.solve(obs, confidence)
        self.previous = ans["joints"]
        self.last_good = ms
        self.ok += 1
        if self.ok >= 3:
            self.lost = False
        return dict(
            control=not (self.lost or ans["unreachable"]),
            display=self.previous,
            reason=(
                "reacquire" if self.lost else "residual" if ans["unreachable"] else ""
            ),
        )

    def solve(self, obs, confidence=1.0):
        # Analytic seed then bounded DLS: pelvic translation, thoracic offset,
        # L/R clavicle compliance. Observed head stays fixed. Angles use direction vectors.
        prev = self.prev
        result = super().solve(
            {k: np.array(v, float, copy=True) for k, v in obs.items()}
        )
        if not result:
            return None
        j = result["joints"]
        p = self.p
        reg = np.array([3 if "pelvis" in obs else 0.6] * 3 + [0.65] * 3 + [1.1] * 6)
        x = np.zeros(12)
        I = np.eye(3)
        zeros = np.zeros((3, 3))
        G = np.hstack([I, zeros, zeros, zeros])
        matrices = [
            np.hstack([0.25 * I, I, I if k == 0 else zeros, I if k == 1 else zeros])
            for k in range(2)
        ]
        for _ in range(3):
            A = np.diag(reg)
            b = -reg * x
            for k, s in enumerate("LR"):
                for key, d, M, r in [
                    ("shoulder", "wrist", matrices[k], p.upper[k] + p.fore[k]),
                    ("hip", "ankle", G, p.thigh[k] + p.shin[k]),
                ]:
                    a = j[s + key] + M @ x
                    end = s + d
                    if end not in obs:
                        continue
                    delta = obs[end] - a
                    gap = length(delta) - r
                    if gap > 0:
                        J = unit(delta) @ M
                        weight = confidence * min(12, 0.5 / gap)
                        A += weight * np.outer(J, J)
                        b += weight * J * gap
            if self.seat is not None:
                A[1, 1] += 8
                b[1] += 8 * (self.seat - j["pelvis"][1] - x[1])
            x = np.clip(
                x + np.clip(np.linalg.solve(A, b), -0.012, 0.012), -0.032, 0.032
            )
        j["pelvis"] += G @ x
        j["chest"] += 0.25 * x[:3] + x[3:6]
        j["spine"] += 0.6 * x[:3] + 0.4 * x[3:6]
        if self.landmarks:
            j["spine"] = j["pelvis"] + 0.18 * (j["head"] - j["pelvis"]) + 0.18 * x[3:6]
        drift = 0
        for i, s in enumerate("LR"):
            j[s + "shoulder"] += matrices[i] @ x
            j[s + "hip"] += G @ x
            for origin, bend, end, l1, l2 in [
                ("shoulder", "elbow", "wrist", p.upper[i], p.fore[i]),
                ("hip", "knee", "ankle", p.thigh[i], p.shin[i]),
            ]:
                anchor = j[s + origin]
                goal = obs.get(s + end, j[s + end])
                pole = unit(j[s + bend] - anchor)
                if prev:
                    pole = unit(0.72 * pole + 0.28 * unit(prev[s + bend] - anchor))
                    if (
                        end == "ankle"
                        and s + end not in obs
                        and length(prev[s + end] - goal) < 0.035
                    ):
                        goal = 0.55 * prev[s + end] + 0.45 * goal
                mid, pt, gap = chain(anchor, goal, l1, l2, pole)
                j[s + "hand" if end == "wrist" else s + "toe"] += pt - j[s + end]
                j[s + bend], j[s + end] = mid, pt
                result["errors"][s + end] = gap
                result["angles"][s + bend] = float(
                    np.degrees(
                        np.arccos(np.clip(unit(mid - anchor) @ unit(pt - mid), -1, 1))
                    )
                )
                if end == "wrist":
                    j[s + "hand"] = pt + unit(pt - mid) * p.hand[i]
                else:
                    j[s + "heel"] += pt - goal
                drift = max(
                    drift, abs(length(mid - anchor) - l1), abs(length(pt - mid) - l2)
                )
        if self.landmarks:
            from body import check_contacts

            result["flags"] = check_contacts(j, prev)
        result.update(
            limits=sum(a > 155.00001 for a in result["angles"].values()),
            drift=drift,
            unreachable=max(result["errors"].values()) > 0.02,
        )
        return result


def evaluate(folder, code, *, include_old=True, extra=(), clip="01", landmarks=True):
    asf = folder / (code + ".asf")
    if len(clip) != 2 or not clip.isdecimal():
        raise ValueError("clip")
    amc = folder / (code + "_" + clip + ".amc")
    if amc.stem.split("_")[0] != asf.stem:
        raise ValueError("pair")
    raw = list(frames(asf, amc))
    diag = []
    for ix in [0, len(raw) // 2, len(raw) - 1]:
        ref = independent(asf, amc, ix)
        diag.append(
            dict(
                frame=ix,
                max_mm=max(length(v - raw[ix][k]) for k, v in ref.items()) * 1000,
                floor=min(p[1] for p in ref.values()),
                forearms_m=[
                    length(ref[s + "wrist"] - ref[s + "humerus"]) for s in "lr"
                ],
            )
        )
    poses = [{MAP[k]: v for k, v in q.items() if k in MAP} for q in raw]
    rows = []
    for mask in MASKS:
        view = lambda t: {k: t[k].copy() for k in mask}
        cfg = calibration([view(z) for z in poses[:10]])
        solvers = (
            [
                ("full_first", Moving(poses[0])),
                ("visible", Sparse(cfg, landmarks=False)),
            ]
            if include_old
            else []
        )
        if landmarks:
            solvers.append(("landmarks", Sparse(cfg)))
        for name, solver in solvers + [(n, f(cfg)) for n, f in extra]:
            first = None
            errors = []
            worst = (0, 0)
            prev = None
            flips = 0
            slide = []
            elapsed = []
            for ix, t in enumerate(poses[10:], 10):
                o = view(t)
                start = time.perf_counter()
                r = solver.solve(o)
                elapsed.append((time.perf_counter() - start) * 1000)
                j = r["joints"]
                shift = j["pelvis"] - t["pelvis"]
                err = {k: j[k] - t[k] for k in t}

                def av(m, b=0):
                    return (
                        np.mean([length(v - b) for k, v in err.items() if k not in m])
                        * 1000
                    )

                e = av(mask)
                if first is None and e > 80:
                    first = ix
                worst = max(worst, (e, ix))
                errors.append(
                    [
                        e,
                        av(mask, shift),
                        av(MASKS[-1]),
                        av(MASKS[-1], shift),
                        max(length(err[s + "wrist"]) for s in "LR") * 1000,
                        r["drift"] * 1000,
                    ]
                    + [length(err[k]) * 1000 for k in sorted(t)]
                )
                if prev:
                    for s in "LR":
                        if t[s + "toe"][1] < 0.035:
                            slide.append(length(j[s + "toe"] - prev[s + "toe"]) * 1000)
                        flips += int(
                            (prev[s + "elbow"] - prev[s + "shoulder"])
                            @ (j[s + "elbow"] - j[s + "shoulder"])
                            < 0
                        )
                prev = j
            a = np.array(errors)
            rows.append(
                dict(
                    mode=name,
                    first_gt80=first,
                    mask=len(mask),
                    n=len(a),
                    mean_mm=dict(
                        zip(
                            ["world", "root", "common", "common_root", "wrist", "drift"]
                            + sorted(t),
                            a.mean(0),
                        )
                    ),
                    worst_mm_frame=worst,
                    max_drift_mm=max(a[:, 5]),
                    flips=flips,
                    foot_shift_mm=np.mean(slide) if slide else None,
                    ms_p50_p95=np.percentile(elapsed, [50, 95]),
                )
            )
            print(code, name, len(mask), a[:, :5].mean(0), flush=True)
    return dict(fk=diag, rows=rows, sha=revision())


def cuff():
    from skin import deform, read_skin

    _, w, _, b, ib, names = read_skin()
    q = deform()
    radial = lambda p: np.linalg.norm(p["x"][p["region"]][:, [0, 2]], axis=1)
    radius = np.median(radial(q))
    rows = []
    for tag, f, t, c in [
        ("neutral", 0, 0, False),
        ("flex", 45, 0, False),
        ("extend", -45, 0, False),
        ("pronate", 0, 75, False),
        ("supinate", 0, -75, False),
        ("cross", 0, 0, True),
        ("fist", 10, 0, False),
    ]:
        for scale in [1.0, 1.25]:
            p = deform(f, t, scale, c, fist=tag == "fist")
            r = radial(p)
            rows.append(
                dict(
                    pose=tag,
                    injected_scale=scale,
                    twist=t,
                    p50_p95=np.percentile(r, [50, 95]),
                    proxy_gap_p95=np.percentile(r - radius, 95),
                )
            )
    return dict(
        unit="mesh local",
        max_weight_error=np.max(abs(w.sum(1) - 1)),
        bind_error=np.max(abs(b @ ib - np.eye(4))),
        rows=rows,
    )


if __name__ == "__main__":
    out = {"cuff": cuff()}
    for code in ("01", "11"):
        out[code] = evaluate(Path(sys.argv[1]), code)
        dump(sys.argv[2], out)
