"""Fixed recorded grip and synthetic reach. No input interpolation or forced completion."""

import sys
from collections import Counter
from pathlib import Path
from temporal import licensed_events, monitored
from transfer import measure
from unlock import trial, scenario
from trial import ROOT, revision, dump


def run(data, output):
    dest = Path(output).resolve()
    if dest.is_relative_to(ROOT) or dest.exists():
        raise ValueError("new external output only")
    scene = scenario(71004)
    app = measure(scene, "trim")
    rows = []
    for calibrated in (False, True):
        for p in range(2, 7):
            for rest in (False, True):
                samples = licensed_events(Path(data), p, calibrated, rest)
                for task, tick in (("X05", 310), ("X05", 414), ("X05_key_unlock", 414)):
                    events = monitored(samples, pickup=tick == 310)
                    r = trial(
                        scene,
                        task=task,
                        signals=events,
                        approach=app,
                        stream_id="GRABMyo decisions + preset pads and UI release",
                        brake=True,
                        regrasp=True,
                        track_axis=True,
                        ramp=True,
                        relief=True,
                    )
                    rows.append(
                        dict(
                            person=p,
                            day=2,
                            calibrated=calibrated,
                            rest=rest,
                            task=task,
                            release_tick=tick,
                            held=r["times"]["accepted"] is not None,
                            result=r["reason"] or "completed",
                            stage=r["stage"],
                            elapsed_ms=20 * (r["steps"] - 1),
                        )
                    )
    groups = []
    for group in sorted(
        {(r["task"], r["release_tick"], r["calibrated"], r["rest"]) for r in rows}
    ):
        data_rows = [
            r
            for r in rows
            if (r["task"], r["release_tick"], r["calibrated"], r["rest"]) == group
        ]
        if len(data_rows) != 5:
            raise ValueError("missing record")
        groups.append(
            dict(
                task=group[0],
                release_tick=group[1],
                calibrated=group[2],
                rest=group[3],
                n=len(data_rows),
                held=sum(r["held"] for r in data_rows),
                outcomes=Counter(r["result"] for r in data_rows),
            )
        )
    dump(dest, dict(cmd=sys.argv, sha=revision(), seed=71004, groups=groups, rows=rows))
    for r in groups:
        print(r)


if __name__ == "__main__":
    run(*sys.argv[1:])
