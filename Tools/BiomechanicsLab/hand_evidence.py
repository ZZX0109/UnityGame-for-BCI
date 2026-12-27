"""B07, B23 and B24. Conservative summaries and synthetic-only feasibility checks."""

from collections import defaultdict

import numpy as np

from arm_chain import vector
from cue_review import ci
from elbow import number
from holdout import ridge
from sync_trials import index


def dimensions(rows, repeat_mm=2.0):
    """Preserve missing cells and the geometry references behind every summary."""
    if number(repeat_mm, "repeat_mm") < 0:
        raise ValueError("negative tolerance")
    groups, seen = defaultdict(list), set()
    for row in rows:
        key = tuple(row[k] for k in ("side", "size", "prototype", "joint", "pose", "source"))
        if (
            index(row["side"], "side") not in (1, 2)
            or row["source"] not in ("synthetic", "measured", "photo_estimate")
            or not all(isinstance(v, str) and v.strip() for v in key[1:])
        ):
            raise ValueError("unknown geometry source or metadata")
        geometry = row["geometry_id"]
        if not isinstance(geometry, str) or not geometry or (key, geometry) in seen:
            raise ValueError("duplicate or missing geometry ID")
        seen.add((key, geometry))
        values = [row[k] for k in ("glove_clearance_mm", "hand_extent_mm", "repeat_extent_mm")]
        for v in values:
            if v is not None and not 0 < number(v, "mm") <= 500:
                raise ValueError("expected mm")
        space, extent, repeat = values
        review = extent is not None and repeat is not None and abs(extent - repeat) > repeat_mm
        gap = None if space is None or extent is None or review else space - extent
        groups[key].append(
            dict(geometry_id=geometry, gap_mm=gap, repeat_review=review, repeat_missing=repeat is None)
        )
    return [
        dict(
            key=k,
            samples=values,
            missing=sum(v["gap_mm"] is None for v in values),
            review=sum(v["repeat_review"] for v in values),
            interference=sum(v["gap_mm"] is not None and v["gap_mm"] < 0 for v in values),
        )
        for k, values in groups.items()
    ]


def tendon_force_features(wrist, angles, emg):
    # Geometry-dependent summary for five synthetic flexor paths. No force readout.
    lengths = 1.0 - 0.13 * wrist - 0.18 * (angles - 0.7)
    length_gain = np.exp(-(((lengths - 1.0) / 0.38) ** 2))
    moment_arm = 0.009 + 0.002 * np.sin(angles)
    return emg * length_gain * moment_arm / 0.05


def wrist_benchmark(rows):
    """Same complete trials. Independent external force is used only as the target."""
    groups, ids = defaultdict(list), set()
    for row in rows:
        if (
            row["origin"] != "synthetic"
            or row["split"] not in ("train", "test")
            or index(row["side"], "side") not in (1, 2)
            or row["trial_id"] in ids
            or not row["shape"]
            or not row["object"]
        ):
            raise ValueError("bad trial identity, side, origin or split")
        ids.add(row["trial_id"])
        group = row["side"]
        missing = []
        for field in ("pose", "emg", "pads", "reference"):
            item = row[field]
            if item is None:
                missing.append(field)
                continue
            if (
                index(item["side"], "side") != row["side"]
                or item["trial_id"] != row["trial_id"]
                or item["quality"] != "ok"
                or item["clock"] != "aligned"
                or number(item["t_s"], "timestamp") != number(row["t_s"], "t_s")
            ):
                raise ValueError("unaligned wrist trial")
        if not missing:
            ref = row["reference"]
            if (
                ref["independent"] is not True
                or not ref["instrument"]
                or ref["instrument"] in {row[k]["instrument"] for k in ("pose", "emg", "pads")}
            ):
                raise ValueError("external force reference must be independent")
            if len(row["pads"]["force_n"]) != 5:
                raise ValueError("expected five fingertip entries")
            if None in row["pads"]["force_n"]:
                missing.append("finger_coverage")
        if missing:
            groups[group].append((row, missing, None))
            continue
        angles = vector(row["pose"]["finger_rad"], 5, "finger angles")
        wrist = number(row["pose"]["wrist_rad"], "wrist")
        emg = vector(row["emg"]["normalized"], 5, "EMG")
        tips = vector(row["pads"]["force_n"], 5, "force_n")
        target = number(ref["force_n"], "independent force")
        if (
            np.max(np.abs(angles)) > np.pi
            or abs(wrist) > np.pi / 2
            or min(emg) < 0
            or max(emg) > 1
            or min(tips) < 0
            or target < 0
        ):
            raise ValueError("check wrist data units")
        empirical = np.r_[wrist, angles, emg]
        model = np.r_[empirical, tendon_force_features(wrist, angles, emg)]
        groups[group].append((row, [], (empirical, model, target)))
    reports = []
    for side, records in groups.items():
        for field in ("object", "shape"):
            train_set, test_set = [
                {r[field] for r, _, _ in records if r["split"] == part} for part in ("train", "test")
            ]
            if train_set & test_set:
                raise ValueError("object or hand shape reused across splits")
        trained, tested = [
            [data for r, _, data in records if r["split"] == part and data is not None]
            for part in ("train", "test")
        ]
        summary = dict(
            side=side,
            train=len(trained),
            test=len(tested),
            excluded=[dict(id=r["trial_id"], missing=m) for r, m, _ in records if m],
            status="insufficient",
            mae_n=None,
            per_finger_prediction=None,
        )
        if len(trained) >= 20 and len(tested) >= 4:
            predictions = [
                ridge(
                    np.stack([d[i] for d in trained]),
                    np.array([d[2] for d in trained]),
                    np.stack([d[i] for d in tested]),
                )
                for i in (0, 1)
            ]
            error = np.abs(np.array(predictions) - np.array([d[2] for d in tested]))
            summary.update(
                status="synthetic_only",
                mae_n=dict(zip(("empirical", "tendon"), error.mean(axis=1).tolist())),
                paired_delta_n=(error[1] - error[0]).tolist(),
                test_ids=[r["trial_id"] for r, m, _ in records if not m and r["split"] == "test"],
            )
        reports.append(summary)
    return reports


PHASES = ("pre_cue", "visual_only", "imagery")


def finger_identity(rows, features=5):
    """B24. Subject-disjoint centroid classifier, five-way balanced accuracy."""
    seen, labels, by_split, by_person = set(), set(range(5)), defaultdict(set), defaultdict(list)
    for row in rows:
        subject, part = row["subject"], row["split"]
        identity = subject, row["prompt_id"]
        if (
            part not in ("train", "test")
            or row["origin"] != "synthetic"
            or not subject
            or identity in seen
            or index(row["finger"], "finger") not in labels
            or row["randomized"] is not True
        ):
            raise ValueError("bad cue, split, prompt order or repeated observation")
        seen.add(identity)
        by_split[part].add(subject)
        by_person[subject].append(
            (row["finger"], np.stack([vector(row[k], features, k) for k in PHASES]))
        )
    if not by_split["test"] or not by_split["train"] or by_split["test"] & by_split["train"]:
        raise ValueError("need new test subjects")
    # Merge repeated trials per subject/finger before computing the group centroid.
    train = []
    for subject in sorted(by_split["train"]):
        part = by_person[subject]
        if {f for f, _ in part} != labels:
            raise ValueError("training class missing")
        train.append([np.mean([x for f, x in part if f == j], axis=0) for j in range(5)])
    centers = np.mean(train, axis=0)
    reports, rng = [], np.random.default_rng(224)
    for subject in sorted(by_split["test"]):
        part = by_person[subject]
        observed, draws = [], []
        for finger in range(5):
            sample = [x for f, x in part if f == finger]
            if len(sample) < 2:
                raise ValueError("need repeated test cues per finger")
            dist = ((np.stack(sample)[:, None, :, :] - centers) ** 2).sum(axis=-1)
            correct = (np.argmin(dist, axis=1) == finger).astype(float)
            observed.append(correct.mean(axis=0))
            # Stratify by finger; use identical draws for the two negative controls.
            idx = rng.integers(len(sample), size=(1000, len(sample)))
            draws.append(correct[idx].mean(axis=1))
        ba = np.mean(observed, axis=0)
        boot = np.mean(draws, axis=0)
        contrast = boot[:, 2] - np.max(boot[:, :2], axis=1)
        reports.append(
            dict(
                subject=subject,
                n=len(part),
                balanced_accuracy=dict(zip(PHASES, ba.tolist())),
                ci95=dict(zip(PHASES, np.percentile(boot, [2.5, 97.5], axis=0).T.tolist())),
                delta_vs_best_control_ci95=np.percentile(contrast, [2.5, 97.5]).tolist(),
            )
        )
    return dict(
        subjects=reports,
        chance=0.2,
        control_enabled=False,
        reason="synthetic_only",
        across_subject_ci95=ci([r["balanced_accuracy"]["imagery"] for r in reports]),
    )
