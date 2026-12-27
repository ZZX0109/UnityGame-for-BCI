"""Compare fixed feature groups on paired held-out trials. Requires NumPy."""
import argparse
import json
from collections import defaultdict
from datetime import date
from math import cos, sin
from pathlib import Path

import numpy as np

from elbow import VERSION, number

NAMES = ("kinematics", "plus_external_emg", "plus_net_torque", "plus_model")


def features(r):
    """No reference values enter this function."""
    q, emg = r["elbow_rad"], r["channels"]["emg"]
    a = [sin(q), cos(q)]
    b = a + [sum(f[k] for f in r["forces"]) for k in ("fx_n", "fy_n")]
    b.extend([emg["flexor_rms_uv"], emg["extensor_rms_uv"]])
    c = b + [r["required_nm"]]
    d = c + [m["fraction"] for m in r["allocation"]["paths"]]
    return (a, b, c, d)


def trial(entry, root):
    result = json.loads((root / entry["file"]).read_text(encoding="utf-8"))
    return pool_trial(entry, result)


def pool_trial(entry, result):
    if result["model"] != VERSION or result["origin"] != "trace":
        raise ValueError("need trace/results.json from this model")
    side = entry["side"]
    if type(side) is not int or side not in (1, 2):
        raise ValueError("invalid side")
    rows = [r for r in result["rows"] if r["side"] == side]
    usable = []
    for r in rows:
        if r["excluded"] or not r["allocation"]["balanced"]:
            continue
        if (r["load_origin"] != entry["origin"] or r["assisted"] != entry["assisted"]
                or entry["origin"] not in ("sensor", "synthetic")):
            raise ValueError("unexpected source or assistance")
        ch = r["channels"]
        if not ("reference" in ch and "emg" in ch):
            continue
        if (ch["reference"]["independent"] is not True or
                ch["reference"]["instrument"] in (r["force_instrument"], ch["emg"]["instrument"],r["source"])):
            raise ValueError("reference must be independently recorded")
        usable.append((features(r), number(ch["reference"]["torque_nm"], "reference")))
    if not usable:
        raise ValueError("no complete, aligned measurements in a trial")
    # Pool within trial first. Consecutive frames are not independent replicates.
    return (result["motion_sha256"], len(rows)-len(usable),
            [np.mean([u[0][i] for u in usable], axis=0) for i in range(len(NAMES))],
            float(np.mean([u[1] for u in usable])))


def ridge(x, y, test):
    """Scale on training data only. Fixed penalty, unpenalized intercept."""
    mu, sd = x.mean(axis=0), x.std(axis=0)
    sd[sd < 1e-10] = 1
    z = (x - mu)/sd
    beta = np.linalg.solve(z.T@z + 0.1*np.eye(z.shape[1]), z.T@(y - y.mean()))
    return y.mean() + ((test - mu)/sd)@beta


def score(manifest):
    document = json.loads(manifest.read_text(encoding="utf-8"))
    if any(row["origin"]!="synthetic" for row in document["trials"]):
        raise ValueError("use validation.py and an independent protocol pin for sensor trials")
    return score_pooled((e,trial(e,manifest.parent)) for e in document["trials"])


def score_pooled(entries):
    """Run the existing matched contrasts on already checked trial-level observations."""
    groups, used = defaultdict(list), set()
    for e, pooled in entries:
        if e["split"] not in ("train", "test") or type(e["assisted"]) is not bool:
            raise ValueError("expected train/test and boolean assisted")
        group = (e["subject"], e["side"], e["assisted"], e["origin"])
        stamp = date.fromisoformat(e["date"])
        mass = number(e["payload_kg"], "payload_kg")
        sha, excluded, x, y = pooled
        if sha in used:
            raise ValueError("trace reused across trials")
        used.add(sha)
        groups[group].append((e["split"], stamp, mass, excluded, x, y))
    if not groups:
        raise ValueError("empty manifest")
    out = []
    for group, entries in groups.items():
        train, test = [[r for r in entries if r[0] == split] for split in ("train", "test")]
        if len(train) < 2 or len(test) < 2:
            raise ValueError("at least two training and two test trials per group required")
        for index in (1, 2):
            if set(r[index] for r in train) & set(r[index] for r in test):
                raise ValueError("date or payload overlap")
        y_train = np.array([r[5] for r in train])
        pred = np.stack([ridge(np.stack([r[4][i] for r in train]), y_train,
                               np.stack([r[4][i] for r in test])) for i in range(len(NAMES))])
        error = np.abs(pred - np.array([r[5] for r in test]))
        # Preserve the original package-vs-signals contrast. The matched contrast
        # holds geometry/torque information fixed and adds only the muscle features.
        delta = error[3]-error[1]
        muscle_delta = error[3]-error[2]
        out.append(dict(subject=group[0], side=group[1], assisted=group[2], origin=group[3],
                        train=len(train), test=len(test), excluded_frames=sum(r[3] for r in entries),
                        mae_nm=dict(zip(NAMES, error.mean(axis=1).tolist())),
                        paired_model_delta_nm=delta.tolist(),
                        delta_range_nm=[float(delta.min()), float(delta.max())],
                        worse_trial_indices=[i for i, v in enumerate(delta) if v > 0],
                        paired_muscle_delta_nm=muscle_delta.tolist(),
                        muscle_delta_range_nm=[float(muscle_delta.min()), float(muscle_delta.max())],
                        worse_muscle_trial_indices=[i for i, v in enumerate(muscle_delta) if v > 0],
                        predictions_nm=dict(zip(NAMES, pred.tolist()))))
    return out


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    print(json.dumps(score(parser.parse_args().manifest), indent=2, allow_nan=False))
