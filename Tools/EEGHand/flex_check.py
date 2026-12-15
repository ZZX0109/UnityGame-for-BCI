"""Check held-out ECoG predictions without glove or cue identities, then audit the sensors separately."""
import argparse
import json
from pathlib import Path
import sys
from zipfile import ZipFile

import numpy as np
from threadpoolctl import threadpool_limits

sys.path.insert(0, str(Path(__file__).resolve().parent))
import flex_benchmark as bench
from score import read_object


def check_wire(p, row, record, index, first):
    expected = dict(dataset=bench.DATASET, subject=record, session="ME", run=1,
                    schema="eeg-hand/1", source="prediction", mode="fingers", side="R",
                    trial_id=f"{record}-{row['trial']}", seq=index+1, duration_s=.125,
                    time_s=(row["stop"]-first+1000)/1000)
    if (p.keys() != set(expected) | {"values"} or
            any(type(p[k]) is not type(v) or p[k] != v for k, v in expected.items()) or
            not isinstance(p["values"], list) or len(p["values"]) != 5 or
            any(type(v) not in (float, int) or not 0 <= v <= 1 for v in p["values"])):
        raise ValueError("Wire alignment mismatch")
    np.testing.assert_allclose(p["values"], np.clip(row["raw"], 0, 1), rtol=0, atol=1e-10)


def check_model(signal, starts, model, rows):
    raw, predicted, base = bench.infer(model, bench.features(signal, starts))
    np.testing.assert_allclose(raw.reshape(-1, 6), [[*r["raw"], r["copy"]] for r in rows], rtol=0, atol=1e-10)
    for i, row in enumerate(rows):
        trial, slot = divmod(i, bench.SLOTS)
        if (row["trial"] != 121+trial or slot != row["slot"] or row["predicted"] != predicted[trial]
                or row["base_predicted"] != base[trial] or row["stop"] != starts[trial]+(slot+1)*bench.STEP):
            raise ValueError("Class, window or trial mismatch")
    changed = signal.copy()
    for t in starts:
        changed[t+1000:t+2000, 0] *= -1
    altered, classes, original = bench.infer(model, bench.features(changed, starts))
    np.testing.assert_array_equal(raw[:, :8], altered[:, :8])
    np.testing.assert_array_equal(classes, predicted)
    np.testing.assert_array_equal(original, base)
    if not np.any(raw[:, 8:] != altered[:, 8:]):
        raise ValueError("Change to the second second had no effect")
    return dict(reconstructed=len(rows), unchanged_prefix_frames=len(starts)*8,
                unchanged_first_second_decisions=len(starts))


def audit_archive(archive, root):
    bench.verify(archive)
    lock = json.loads((root/"lock.json").read_bytes())
    results = {}
    with ZipFile(archive) as z:
        for record, expected in lock["qualified"].items():
            folder = root/record
            if bench.sha(folder/"model.json") != expected:
                raise ValueError("Changed model")
            model = json.loads((folder/"model.json").read_bytes())
            rows = [json.loads(line) for line in (folder/"test.jsonl").read_text().splitlines()]
            source = bench.read(z, record, ("data", "cue"))
            # Reconstruct boundaries after cycling all five event labels.
            cue = source["cue"].copy()
            cue[cue > 0] = cue[cue > 0] % 5 + 1
            starts = bench.schedule(cue)[0][bench.TEST]
            check = check_model(source["data"], starts, model, rows)
            if record == lock["display"]:
                if model.get("right") is not True or model["record"] != record:
                    raise ValueError("Expected confirmed right hand")
                path = root/"predictions/R01.jsonl"
                wire = [read_object(s, path) for s in path.read_text(encoding="utf8").splitlines()]
                for i, (p, row) in enumerate(zip(wire, rows, strict=True)):
                    check_wire(p, row, record, i, int(starts[0]))
            glove = bench.read(z, record, ("flex",))["flex"]
            labels = source["cue"][starts]
            ref = bench.references(glove, starts, model["gains"])
            if not np.array_equal(np.repeat(labels, bench.SLOTS), [r["cue"] for r in rows]):
                raise ValueError("Wrong trial label")
            np.testing.assert_allclose(ref.reshape(-1, 5), np.asarray([r["ref"] for r in rows], dtype=float),
                                       atol=1e-12, rtol=0, equal_nan=True)
            raw_motion = glove[starts[:, None]+np.arange(0, 2000, 40)]
            span = np.ptp(raw_motion, axis=1) / model["gains"]
            # A quiet target finger may be real noncompliance. Never score it as missing based on the prompt.
            quiet = [int(i+121) for i, digit in enumerate(labels) if span[i, digit-1] < .05]
            phase = np.unique((np.flatnonzero(np.any(np.diff(glove, axis=0), axis=1))+1) % 40)
            check.update(valid=np.isfinite(ref).sum(axis=(0, 1)).tolist(), refresh_phases_ms=phase.tolist(),
                         low_excursion_trials=quiet,
                         low_excursion_little=[i for i in quiet if labels[i-121] == 5])
            results[record] = check
            del source
    bench.save(root/"reconstruction.json", results)
    return results


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--root", type=Path, required=True)
    args = parser.parse_args()
    with threadpool_limits(limits=1):
        print(audit_archive(args.archive, args.root))
