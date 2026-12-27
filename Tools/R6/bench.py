"""Paired sampler. Every episode is generated once, before any controller runs."""

import csv, hashlib, itertools, json, sys, time, random
from pathlib import Path
from trial import revision, dump, finite
from historical import digest, pairs, inputs
import rigid, socket6, unlock


def generate(task, seed):
    if task.startswith("B"):
        return socket6.scene(seed, task[1:])
    if task.startswith("D"):
        return rigid.setup(seed) if task != "Droll" else dict(phase_rng=seed * 342 + 77)
    if task.startswith("X0") and task not in ("X01", "X03"):
        return unlock.scenario(seed)
    raise ValueError("unregistered scene")


def execute(task, s, a, seed, trace=None):
    if task.startswith("B"):
        return socket6.run(task[1:], s, a, trace=trace)
    if task == "Droll":
        return rigid.rolling(seed, a, loss=range(23, 27), trace=trace)
    if task.startswith("D"):
        return rigid.transport(s, a, 0.04 if task == "Dslick" else 0.18, trace)
    if task == "X04":
        v, t = unlock.reach(s, a)
        if trace is not None:
            trace.extend(t)
        return v
    if task in ("X02", "X05", "X05_key_unlock"):
        a, _, c = a.partition("+")
        return unlock.trial(s, a, c == "center", task, trace=trace)
    raise ValueError("unregistered trial")


def write(path, rows):
    with path.open("x", encoding="utf8", newline="") as f:
        w = csv.DictWriter(f, fieldnames=list(rows[0]), lineterminator="\n")
        w.writeheader()
        w.writerows(rows)


def stamp(files):
    return {
        f: hashlib.sha256(Path(__file__).with_name(f + ".py").read_bytes()).hexdigest()
        for f in files
    }


def compare(path, config):
    cfg = json.loads(config.read_text())
    if stamp(cfg["code"]) != cfg["code"]:
        raise ValueError("frozen code changed")
    sha = revision()
    run = path.name
    conf = digest(cfg)
    meta = dict(run=run, config=cfg, hash=conf, sha=sha, cmd=sys.argv, complete=False)
    dump(path / "run.json", meta)
    summary = []
    failures = []
    effects = {}
    seen = set()
    stages = []
    groups = []
    for task, arms in cfg["tasks"].items():
        cache = set()
        for old in range(62000, 62100):
            cache.add(digest(generate(task, old)))
        for base in (63000, 64000, 65000, 66000, 67000):
            for i in range(100):
                cache.add(digest(generate(task, base + i)))
        if cfg["split"] == "confirm":
            for i in range(71000, 71020):
                cache.add(digest(generate(task, i)))
        start, n = cfg["pad" if task in ("Dreduced", "Dslick") else "main"]
        sets = []
        for seed in range(start, start + n):
            s = generate(task, seed)
            h = digest(s)
            if h in cache:
                raise ValueError((task, seed, "repeat input"))
            cache.add(h)
            sets.append((seed, s, h))
        tab = []
        for index, (seed, s, h) in enumerate(sets):
            entry = dict(
                task=task,
                seed=seed,
                input=s,
                input_hash=h,
                run=run,
                sha=sha,
                config_hash=conf,
                source="synthetic",
                schema="r6.trial/1",
                side=s.get("side", "L" if s.get("hand", 1) < 0 else "R"),
                records=[],
            )
            for arm in arms:
                uid = f"{task}-{seed}-{arm}"
                if uid in seen:
                    raise ValueError("duplicated ID")
                seen.add(uid)
                start_cpu = time.process_time()
                r = execute(task, s, arm, seed)
                if not finite(r) or bool(r["ok"]) == bool(r["reason"]):
                    raise ValueError((uid, r))
                state = "success" if r["ok"] else "failed"
                row = dict(
                    trial_id=uid,
                    strategy=arm,
                    valid=True,
                    outcome=state,
                    sample_ms=20 * (r["steps"] - 1),
                    terminal=True,
                    phase=r.get("stage", "complete" if r["ok"] else "evaluation"),
                    accepted_action=(r.get("times") or {}).get("accepted"),
                    assist=r.get("aid", 0),
                    first_contact_ms=(r.get("times") or {}).get("contact"),
                    sim_id=task + "-" + str(seed),
                    cpu_ms=1000 * (time.process_time() - start_cpu),
                    **r,
                )
                if not r["ok"]:
                    failures.append(
                        dict(
                            trial=uid,
                            reason=r["reason"],
                            stage=r.get("stage", "evaluation"),
                            seed=seed,
                            input_hash=h,
                        )
                    )
                entry["records"].append(row)
            tab.append(entry["records"])
            dump(path / f"{task}-{seed}.json", entry)
            if index % 20 == 19:
                print(task, index + 1, n, flush=True)
        effects[task] = pairs(tab, arms)
        for i, arm in enumerate(arms):
            rows = [ep[i] for ep in tab]
            avg = lambda k: sum(z.get(k, 0) for z in rows) / n
            summary.append(
                dict(
                    task=task,
                    arm=arm,
                    n=n,
                    valid=n,
                    ok=sum(bool(z["ok"]) for z in rows),
                    mean_cpu_ms=round(avg("cpu_ms"), 4),
                    mean_steps=round(avg("steps"), 3),
                    mean_aid=round(avg("aid"), 6),
                    mean_center_mm=round(avg("center_mm"), 4),
                    mean_plan_deg=round(avg("plan_deg"), 4),
                )
            )
            for stage in sorted(set(k for z in rows for k in z.get("entries", {}))):
                reached = [z for z in rows if stage in z["entries"]]
                stages.append(
                    dict(
                        task=task,
                        arm=arm,
                        stage=stage,
                        entered=len(reached),
                        passed=sum(z["ok"] or z["stage"] != stage for z in reached),
                        mean_ms=sum(z["entries"][stage] for z in reached)
                        / len(reached),
                    )
                )
            if task in ("Dreduced", "Dslick"):
                for band in ("all", "heavy"):
                    g = [
                        z
                        for z, (_, s, _) in zip(rows, sets)
                        if band == "all" or s["mass"] >= 0.2
                    ]
                    groups.append(
                        dict(
                            task=task,
                            arm=arm,
                            band=band,
                            n=len(g),
                            **{
                                k: sum(int(z[k]) for z in g)
                                for k in ["ok", "drop", "reject", "false_hold"]
                            },
                            load_residual_gt08=sum(
                                z["feasible"]["load"] > 0.08 for z in g
                            ),
                        )
                    )
    if len(seen) != sum(z["n"] for z in summary):
        raise ValueError("incomplete")
    write(path / "summary.csv", summary)
    if stages:
        write(path / "stages.csv", stages)
    if groups:
        write(path / "mass.csv", groups)
    dump(path / "pairs.json", effects)
    dump(path / "failures.json", failures)
    dump(path / "run.json", dict(meta, complete=True, trials=len(seen)))
