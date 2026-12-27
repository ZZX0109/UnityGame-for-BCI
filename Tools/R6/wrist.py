"""Binding audit of the existing Elena exports and a controlled sleeve-scale experiment."""

import json
import numpy as np
from scipy.spatial.transform import Rotation
from trial import ROOT, dump


def audit():
    doc = json.loads(
        (
            ROOT
            / "Assets/VirtualHand/Exports/ElenaSkeleton/Elena_SkinningBindings.json"
        ).read_text()
    )
    findings = []
    for side in doc["hands"]:
        for r in side["renderers"]:
            weights = r["BoneWeights"]
            bind = r["Bindposes"]
            findings.append(
                dict(
                    side=side["hand_side"],
                    vertices=len(weights),
                    bad_sum=sum(abs(sum(w["Weights"]) - 1) > 1e-5 for w in weights),
                    invalid_indices=sum(
                        any(i < 0 or i >= len(bind) for i in w["BoneIndices"])
                        for w in weights
                    ),
                    bind_count=len(bind),
                    diverged=sum(b["ReferenceMaxAbsError"] > 1e-5 for b in bind),
                    wrist_scales=[
                        b["RawLinearScale"]
                        for b in bind
                        if "pulse" in b["BonePath"].split("/")[-1]
                    ],
                )
            )
    return findings


def layers(flex=0, twist=0, cross=False, double=False):
    elbow = np.array([0.18, -0.05, -0.25])
    wrist = np.array([-0.05 if cross else 0.18, 0.0, 0.0])
    axis = wrist - elbow
    axis /= np.linalg.norm(axis)
    right = np.cross(axis, [0.0, 1.0, 0.0])
    right /= np.linalg.norm(right)
    up = np.cross(axis, right)
    scale = 1.25
    points = []
    for t in np.linspace(0, 1, 9):
        rot = Rotation.from_rotvec(axis * np.deg2rad(t * twist))
        radius = (0.043 - 0.017 * t) * scale * (scale if double else 1.0)
        for a in np.arange(12) * np.pi / 6:
            points.append(
                elbow
                + t * (wrist - elbow)
                + rot.apply(radius * (right * np.cos(a) + up * np.sin(a)))
            )
    hand = wrist + Rotation.from_rotvec(right * np.deg2rad(flex)).apply(0.16 * axis)
    return dict(
        markers=[elbow, wrist, hand],
        bind=[elbow, wrist],
        mesh=points,
        capsule=[elbow, wrist, 0.028],
        radius=radius,
    )


if __name__ == "__main__":
    import sys

    dump(
        sys.argv[1],
        dict(
            Elena=audit(),
            proxy=[
                dict(
                    flex=f,
                    twist=t,
                    cross=c,
                    double=d,
                    radius=layers(f, t, c, d)["radius"],
                )
                for f, t, c in [
                    (0, 0, False),
                    (40, 0, False),
                    (-40, 0, False),
                    (0, 80, False),
                    (0, -80, False),
                    (0, 0, True),
                ]
                for d in [False, True]
            ],
        ),
    )
