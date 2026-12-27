"""R6.1 block-held-out EMG. Raw recordings stay in the local cache."""

import sys, hashlib, itertools, time
from pathlib import Path
import numpy as np
import study, emg
from trial import dump, revision, ROOT
from mechanism import Machine


def gate(r, m, threshold=0.45, hold=0.32, dwell=1, close=0.65):
    p, c = m.infer(r["x"])
    out = np.zeros(len(p), int)
    accepted = prev = n = 0
    for k, (label, prob) in enumerate(zip(p, c)):
        if not r["ok"][k]:
            accepted = prev = n = 0
            continue
        enter = close if label == 2 else threshold
        eligible = (
            label if prob >= (min(enter, hold) if accepted == label else enter) else 0
        )
        n = n + 1 if eligible and eligible == prev else 1
        prev = eligible
        if not eligible:
            accepted = 0
        elif n >= (2 if label == 2 else dwell):
            accepted = eligible
        else:
            accepted = 0
        out[k] = accepted
    return out


def stats(rows, m, labels, method):
    result = study.score(rows, m, labels, method)
    out = {}
    for i in sorted(set(r["person"] for r in rows)):
        group = [r for r in rows if r["person"] == i]
        q = study.score(group, m, labels, method)
        out[i] = {
            k: q[k]
            for k in (
                "recall",
                "macroF1",
                "rest_min",
                "starts_per_min",
                "switch_p50_p95_ms",
                "missed",
                "rejected",
                "windows",
                "rest_starts",
                "segments",
            )
        }
        out[i]["reject_rate"] = q["rejected"] / max(1, q["windows"])
    idx = np.random.default_rng(616).integers(len(out), size=(2000, len(out)))

    def ci(values):
        v = np.array(values)
        return np.percentile(v[idx].mean(1), [2.5, 97.5]) if len(v) > 1 else None

    result.update(
        people=out,
        ci95_person_f1=ci(result["personF1"]),
        ci95_recall=[
            (
                ci([v["recall"][i] for v in out.values()])
                if all(v["recall"][i] is not None for v in out.values())
                else None
            )
            for i in range(len(labels))
        ],
        reject_rate=result["rejected"] / result["windows"],
    )
    return result


def uci_study(rows):
    train, dev, test = (
        [x for x in rows if lo <= x["person"] <= hi]
        for lo, hi in [(1, 24), (25, 30), (31, 36)]
    )
    if len(rows) != 72 or len({(v["person"], v["session"]) for v in rows}) != 72:
        raise ValueError("sessions")
    labels = list(range(1, 8))
    m = study.train(train, labels)
    base = study.score(dev, m, labels, "linear")
    choices = []
    for th, h, d, c in itertools.product(
        [0.32, 0.44, 0.56], [0.27, 0.44], [1, 2], [0.54, 0.67]
    ):
        fn = lambda r, m: gate(r, m, th, h, d, c)
        q = study.score(dev, m, labels, fn)
        value = (
            q["macroF1"]
            - 0.006 * q["missed"]
            - 0.05 * max(0, q["rest_starts"] - base["rest_starts"])
            - 0.00002 * q["switch_p50_p95_ms"][1]
            - 0.03 * q["rejected"] / q["windows"]
        )
        choices.append(
            dict(
                args=[th, h, d, c],
                value=value,
                f1=q["macroF1"],
                miss=q["missed"],
                false=q["rest_starts"],
            )
        )
    best = max(choices, key=lambda r: r["value"])["args"]
    methods = dict(
        linear="linear",
        stable="stable",
        reject=lambda r, m: np.where(
            r["ok"] & (m.infer(r["x"])[1] >= 0.45), m.infer(r["x"])[0], 0
        ),
        dwell=lambda r, m: gate(r, m, 0.6, 0.6, 2, 0.6),
        selected=lambda r, m: gate(r, m, *best),
    )
    return dict(
        dev=choices,
        best=best,
        test={k: stats(test, m, labels, f) for k, f in methods.items()},
    )


def events(row, m, method=gate):
    decisions = method(row, m)
    return [
        (float(t), int(x) if ok else -1)
        for t, x, ok in zip(row["t"], decisions, row["ok"])
    ]


def confirmed(samples):
    """One extra 200 ms feature window of continuous acceptance before actuation."""
    start = last = None
    for ms, label in samples:
        if (
            not np.isfinite(ms)
            or ms < 0
            or label not in range(8)
            or last is not None
            and not 0 < ms - last <= 70
        ):
            limit = 270 if last is None else last + 70
            if not np.isfinite(ms) or ms <= (last if last is not None else 0):
                ms = last if last is not None else 0
            yield (
                min(ms, limit) if ms <= limit else np.nextafter(float(limit), np.inf)
            ), -1
            return
        last = ms
        if label == 2:
            if start is None:
                start = ms
            yield ms, 2 if ms - start >= 200 else 0
        else:
            start = None
            yield ms, label


def monitored(samples, *, pickup=False):
    """Strict replay. Source begins at 2 s. Only a separate UI event can open.
    Nominal decisions arrive every 50 ms. One 20 ms physics step of jitter allowed.
    End/invalidity preempts any command on the same tick, including release.
    """
    from unlock import AT

    # The short UI command belongs only to isolated pickup; the full task
    # retains its original clock. Never splice recordings or hold a stale decision.
    release = 310 if pickup else 414
    signal = {}
    held = False
    last = None
    for ms, label in confirmed(samples):
        tick = 100 + int(np.ceil(ms / AT))
        if label < 0 and tick <= release:
            signal[tick] = "invalid"
            return signal
        if last is None and ms > 270:
            signal[114] = "invalid"
            return signal
        last = ms
        if tick > release:
            break
        if held and label != 2:
            signal[tick] = "invalid"
            return signal
        if not held and label == 2 and tick < release:
            signal[tick] = "close"
            held = True
    expiry = 100 + int(np.floor(((last if last is not None else 200) + 70) / AT)) + 1
    if expiry <= release:
        signal[expiry] = "invalid"
    else:
        signal[release] = "open"
    return signal


def door(samples, offset=0.001, expected=True):
    m = Machine()
    commanded = False
    grasp = None
    opened = None
    k = -1
    last = None
    for k, (ms, cls) in enumerate(samples):
        if (
            not np.isfinite(ms)
            or ms < 0
            or cls not in range(8)
            or last is not None
            and not 0 < ms - last <= 70
        ):
            m.abort("signal_loss")
            break
        last = ms
        if cls != 2:
            commanded = False
        elif cls == 2 and ms >= 1050:
            commanded = True
        m.step(
            k,
            grip=commanded,
            offset=offset,
            part="handle" if ms >= 1050 else "panel",
            rotate=12 if 1400 <= ms < 1550 else 0,
            pull=0.10 if 1550 <= ms < 1850 else 0,
        )
        if m.owner and grasp is None:
            grasp = ms
        if m.done:
            opened = ms
            break
    return dict(
        ok=bool(m.done),
        reason=(
            ""
            if m.done
            else m.stop
            or (
                "no_samples"
                if k < 0
                else (
                    "handle_offset"
                    if abs(offset) > 0.018
                    else "no_close" if grasp is None else "no_turn"
                )
            )
        ),
        grasp=grasp,
        response=opened,
        miss=expected and not m.done,
        false_unlock=not expected and m.unlock,
        steps=k + 1,
        aid=0,
    )


def licensed_events(folder, person, calibrated=False, rest=False):
    """Recompute from local recordings. Never read labels for action selection."""
    import csv

    if person not in range(2, 7):
        raise ValueError("person 2..6")
    with (ROOT / "Docs/R6/R61/evidence/wfdb.csv").open() as f:
        manifest = {r["file"]: r for r in csv.DictReader(f)}

    def read(day, pid, gesture):
        for ext in ("dat", "hea"):
            f = (
                Path(folder)
                / f"session{day}_participant{pid}_gesture{gesture}_trial1.{ext}"
            )
            source = manifest[f.name]
            if (
                not f.is_file()
                or f.stat().st_size != int(source["bytes"])
                or hashlib.sha256(f.read_bytes()).hexdigest() != source["sha256"]
            ):
                raise ValueError(f"missing or changed recording: {f.name}")
        return study.extract(emg.grab(folder, day, gesture, pid))

    model = study.train(
        [read(1, person if calibrated else 1, g) for g in (16, 17)], [1, 2]
    )
    return events(read(2, person, 17 if rest else 16), model)


def cross_day(folder):
    from unlock import trial, scenario

    people = range(2, 7)
    rows = {}
    manifest = []
    for person in range(1, 7):
        for day in [1, 2]:
            rows[person, day] = []
            for gesture in (16, 17):
                r = emg.grab(folder, day, gesture, person)
                a = study.extract(r)
                rows[person, day].append(a)
                for ext in (".dat", ".hea"):
                    p = folder / (r.name + ext)
                    manifest.append(
                        dict(
                            file=p.name,
                            bytes=p.stat().st_size,
                            sha256=hashlib.sha256(p.read_bytes()).hexdigest(),
                            valid_windows=int(sum(a["ok"])),
                            **{"stats": r.stats()},
                        )
                    )
    zero = study.train(rows[1, 1], [1, 2])
    res = {}
    for name in ("zero", "day1"):
        models = {
            p: zero if name == "zero" else study.train(rows[p, 1], [1, 2])
            for p in people
        }
        test = [v for p in people for v in rows[p, 2]]
        method = lambda r, _: gate(r, models[r["person"]])
        results = stats(test, zero, [1, 2], method)
        link = []
        for r in test:
            p = r["person"]
            ev = events(r, models[p])
            fist = r["segments"][0][0] == 2
            # Play one independent recording from virtual 2 s. UI supplies explicit open.
            sig = {414: "open"}
            for ms, cls in ev:
                if cls < 0:
                    sig[100 + int(np.ceil(ms / 20))] = "invalid"
                    break
                if cls == 2:
                    sig[100 + int(np.ceil(ms / 20))] = "close"
                    break
            result = trial(
                scenario(71004),
                signals=sig,
                stream_id="GRABMyo replay close + scripted open",
            )
            link.append(
                dict(
                    person=p,
                    record=r["source"],
                    door=door(ev, expected=fist),
                    combo=result,
                    sustained_door=door(confirmed(ev), expected=fist),
                    monitored_combo=trial(
                        scenario(71004),
                        signals=monitored(ev),
                        stream_id="GRABMyo monitored 200 ms + scripted open",
                    ),
                )
            )
        results["links"] = link
        res[name] = results
    return dict(sha=revision(), manifest=manifest, results=res)


def main(folder, out):
    folder = Path(folder)
    out = Path(out).resolve()
    if out.is_relative_to(ROOT):
        raise ValueError("outside repo only")
    out.mkdir(exist_ok=False)
    dump(
        out / "uci.json",
        uci_study([study.extract(r) for r in emg.uci(folder / "uci.zip")]),
    )
    dump(out / "day.json", cross_day(folder))


if __name__ == "__main__":
    main(*sys.argv[1:])
