"""R07/B19. Offline only. Recount frozen R3C exports or align native R4 decisions."""
import argparse
from collections import Counter, defaultdict
import csv
from datetime import date
from hashlib import sha256
import importlib.util
import io
import json
from math import isclose
from pathlib import Path
import re


ACTIONS = ("CLOSE", "OPEN")
LABELS = (*ACTIONS, "REST")
COMMANDS = (*LABELS, "REJECT")
THRESHOLD = 0.60


def check(ok, message):
    if not ok:
        raise ValueError(message)


def digest(data):
    return sha256(data).hexdigest()


def valid_hash(value):
    return isinstance(value, str) and re.fullmatch("[0-9a-f]{64}", value)


def strict_json(text):
    def unique(pairs):
        result = dict(pairs)
        check(len(result) == len(pairs), "duplicate JSON key")
        return result

    def invalid(value):
        raise ValueError("nonfinite JSON number")

    return json.loads(text, object_pairs_hook=unique, parse_constant=invalid)


def ratio(value, n):
    return value / n if n else None


def quantile(values, q):
    if not values:
        return None
    ordered = sorted(values)
    index = (len(values) - 1) * q
    i = int(index)
    return ordered[i] + (index-i) * (ordered[min(i+1, len(values)-1)] - ordered[i])


def classify(rows, motor=None):
    """Optionally cross-check every confusion cell with the other checkout."""
    matrix = {label: dict.fromkeys(COMMANDS, 0) for label in LABELS}
    for truth, command in rows:
        matrix[truth][command] += 1
    n = len(rows)
    rejected = sum(r["REJECT"] for r in matrix.values())
    correct = sum(matrix[y][y] for y in LABELS)
    result = dict(n=n, correct=correct, rejected=rejected, coverage=ratio(n-rejected, n),
                  accuracy_all=ratio(correct, n), accuracy_accepted=ratio(correct, n-rejected),
                  confusion=matrix)
    if motor is not None:
        other = motor.score(LABELS, [y for y, _ in rows],
                            [p if p != "REJECT" else None for _, p in rows])
        check(other["matrix"] == [list(matrix[y].values()) for y in LABELS]
              and all(other[k] == result[k] for k in result if k != "confusion"),
              "MotorReview disagrees")
        result["classes"] = other["classes"]
    return result


def episode(truth, commands, carry, delays):
    """Use the true predecessor, including a carry across a label boundary."""
    check(truth in LABELS and len(commands) == len(delays) > 0
          and all(x in COMMANDS for x in commands), "bad or missing commands")
    starts = [x for previous, x in zip([carry] + [c in ACTIONS for c in commands], commands)
              if not previous and x in ACTIONS]
    hit = next((ms for x, ms in zip(commands, delays) if x == truth), None)
    return dict(truth=truth, carry=carry, starts=len(starts), correct_start=truth in starts,
                hit_ms=hit, opposite=truth in ACTIONS and any(x in ACTIONS and x != truth for x in commands),
                active=sum(x in ACTIONS for x in commands), rejected=commands.count("REJECT"),
                n=len(commands))


def summarize(episodes):
    rest = [e for e in episodes if e["truth"] == "REST"]
    movement = [e for e in episodes if e["truth"] in ACTIONS]

    def hits(items):
        times = [e["hit_ms"] for e in items if e["hit_ms"] is not None]
        return dict(n=len(items), hit=len(times), recall=ratio(len(times), len(items)),
                    missed=len(items)-len(times), correct_start=sum(e["correct_start"] for e in items),
                    opposite=sum(e["opposite"] for e in items),
                    clean=sum(e["hit_ms"] is not None and not e["opposite"] for e in items),
                    all_rejected=sum(e["rejected"] == e["n"] for e in items),
                    latency_n=len(times), median_ms=quantile(times, .5), p95_ms=quantile(times, .95))

    return dict(rest=dict(n=len(rest), entries=sum(e["starts"] for e in rest),
                          affected=sum(e["active"] > 0 for e in rest),
                          active_decisions=sum(e["active"] for e in rest),
                          carry_in=sum(e["carry"] for e in rest)),
                motion=hits(movement),
                **{y: hits([e for e in movement if e["truth"] == y]) for y in ACTIONS})


def read_table(raw):
    reader = csv.DictReader(io.StringIO(raw.decode("utf-8-sig"), newline=""), strict=True)
    check(reader.fieldnames and len(reader.fieldnames) == len(set(reader.fieldnames)), "CSV headers")
    result = {}
    for row in reader:
        check(None not in row and None not in row.values(), "CSV width")
        key = row["method"], int(row["subject"]), int(row["run"]), row["trial"]
        check(key[0] and key[1] in range(1, 16) and key[2] in (9, 10) and key[3].strip()
              and key not in result and valid_hash(row["source_sha256"]), "bad trial key or source")
        result[key] = row
    return result


def recount_r3(folder, motor=None):
    raw = {name: (folder / name).read_bytes() for name in ("audit.json", "trials.csv", "segments.csv")}
    audit = strict_json(raw["audit.json"])
    hashes = {name: digest(data) for name, data in raw.items()}
    check(audit["split"] == [9, 10] and audit["history_not_blind"] is True
          and audit["preview_only"] is True and audit["records"] == 30
          and audit["cued_per_method"] == audit["segments_per_method"] == 540
          and valid_hash(audit["lock_sha256"])
          and re.fullmatch("[0-9a-f]{40}", audit["source_commit"])
          and all(audit["outputs"][name] == hashes[name] for name in ("trials.csv", "segments.csv")),
          "R3C audit, split or digest")
    trials, segments = (read_table(raw[k]) for k in ("trials.csv", "segments.csv"))
    check(trials.keys() == segments.keys(), "unpaired R3C trials")
    methods = sorted({k[0] for k in trials})
    check({"original", "upstream"} <= set(methods), "missing R3C comparator")
    identity, sources, reports = {}, {}, {}
    for method in methods:
        balance, cued, episodes = Counter(), [], []
        for key, trial in trials.items():
            tag, subject, run, _ = key
            if tag != method:
                continue
            stream = segments[key]
            source, end = trial["source_sha256"], int(trial["sample"])
            check(stream["source_sha256"] == source == sources.setdefault((subject, run), source)
                  and trial["actual"] == stream["actual"] and trial["actual"] in ("0", "1", "2")
                  and trial["command"] in ("0", "1", "2", "3"), "R3C pairing")
            truth = LABELS[int(trial["actual"])]
            if method == methods[0]:
                identity[key[1:]] = (truth, end)
            check(identity.get(key[1:]) == (truth, end), "reference changed across methods")
            balance[subject, run, truth] += 1
            cued.append((truth, COMMANDS[int(trial["command"])]))
            commands = stream["commands"].split("|")
            check(len(commands) == 8 and stream["carry_in"] in ("True", "False"), "R3C segment")
            # Right edge cue+1280. Async grid starts at 1024 and advances by 128.
            first = end // 128 * 128 - 7 * 128
            check(first >= 1024, "segment before decoder warmup")
            delays = [(first + 128*i - (end-1280)) * 1000/512 for i in range(8)]
            row = episode(truth, commands, stream["carry_in"] == "True", delays)
            saved = stream["first_hit_ms"]
            check((row["hit_ms"] is None and saved == "") or
                  (row["hit_ms"] is not None and isclose(float(saved), row["hit_ms"], abs_tol=1e-6)),
                  "R3C first-hit mismatch")
            check(int(stream["entries"]) == row["starts"] and int(stream["active_hops"]) == row["active"]
                  and stream["opposite"] == str(row["opposite"])
                  and stream["correct_start"] == str(row["correct_start"]), "R3C segment mismatch")
            episodes.append(row)
        check(len(episodes) == 540 and len(balance) == 90 and set(balance.values()) == {6}
              and len(set(sources.values())) == 30, "incomplete or reused R3C recording")
        stats = summarize(episodes)
        stats["rest"].update(scored_s=360, active_s=stats["rest"]["active_decisions"] / 4)
        stats.update(decisions=540*8, rejected=sum(e["rejected"] for e in episodes))
        reports[method] = dict(cued=classify(cued, motor), asynchronous=stats)
    for recording in sources:
        ends = sorted(end for key, (_, end) in identity.items() if key[:2] == recording)
        check(all(b-a >= 1024 for a, b in zip(ends, ends[1:])), "overlapping score windows")
    return dict(mode="history61", hz=512, channels=61, history_not_blind=True, per_minute=None,
                split_declared=dict(train=[1, 2, 3, 4, 5, 6], select=[7, 8], test=[9, 10]),
                sha256=hashes, source_commit=audit["source_commit"], lock_sha256=audit["lock_sha256"],
                reports=reports, reference="embedded_posthoc", carry_source="segments.csv")


def packets(raw):
    """Strict neuralife.motor/1 decoder output. Do not treat heartbeats as decisions."""
    fixed = "v session side origin channels hz unit model".split()
    allowed = set(fixed + "seq tMs quality command prediction score decision reason c3 c4 cz power".split())
    commands, held, last = [], "REST", -1
    lines = raw.decode("utf-8-sig").splitlines()
    check(1 < len(lines) <= 24002, "packet count")
    for i, line in enumerate(lines):
        p = strict_json(line)
        if not i:
            head = p
            sim = p["origin"] == "synthetic"
            tick, warmup = (100, 1000) if sim else (125, 2000)
            check(p["v"] == "neuralife.motor/1" and p["side"] == "right" and
                  isinstance(p["session"], str) and p["session"].strip() == p["session"] != ""
                  and (p["channels"], p["hz"]) == ((32, 250) if sim else (61, 512))
                  and ((sim and p["model"] == "sim32" and p["unit"] == "uV") or
                       (p["origin"] == "recorded" and p["model"] in ("M1", "tangent")
                        and p["unit"] in ("uV", "GDF:0", "GDF:512"))), "R4 source/profile")
        stamp = p["tMs"]
        check(set(p) <= allowed and all(p[k] == head[k] for k in fixed) and
              type(p["seq"]) is int and p["seq"] == i and type(stamp) is int
              and last < stamp <= min(last+tick, 600000) and type(p["decision"]) is bool
              and (p["quality"] == "ok" or p["command"] == "STOP"),
              "packet gap, embedded label, loss or source change")
        if p["command"] == "STOP":
            check(i == len(lines)-1 and not p["decision"] and
                  ((p["quality"] == "ok" and p["reason"] in ("end", "duration")) or
                   (p["quality"] == "lost" and p["reason"] in ("invalid_signal", "flat_channel"))),
                  "invalid stop")
            if commands and (commands[-1][0]+24)//25 == (stamp+24)//25:
                commands.pop()
            check(commands, "no usable decisions")
            return head, commands, stamp, p["reason"]
        check(stamp == i*tick and p["decision"] == (stamp >= warmup and i % 2 == 0), "R4 cadence")
        if p["decision"]:
            score = p["score"]
            check(type(score) in (float, int) and 0 <= score <= 1 and p["prediction"] in LABELS,
                  "invalid prediction")
            held = p["prediction"] if score >= THRESHOLD else "REJECT"
            commands.append((stamp, held))
        check(p["command"] == held, "heartbeat or threshold mismatch")
        last = stamp
    raise ValueError("missing STOP")


def evaluate_r4(data, targets, kind, motor=None, offset_ms=0):
    check(type(offset_ms) is int and offset_ms >= 0, "invalid cue offset")
    head, commands, stop, stop_reason = packets(data)
    synthetic = head["origin"] == "synthetic"
    check(kind in ("synthetic", "annotation", "plan") and (kind == "synthetic") == synthetic,
          "R4 source and label provenance differ")
    markers = []
    for row in csv.reader(io.StringIO(targets.decode("utf-8-sig"), newline=""), strict=True):
        check(len(row) == 3 and row[0] == head["session"] and row[2] in (*LABELS, ""), "reference binding")
        t = int(row[1])
        check((markers[-1][0] if markers else -1) < t and
              (t < stop or t == stop and not row[2]), "reference clock")
        markers.append((t, row[2]))
    check(markers, "empty reference")
    truncated = stop_reason not in ("end", "duration")
    check(not truncated or (not markers[-1][1] and markers[-1][0] < stop),
          "loss before end of requested exposure")
    episodes, pairs, cursor = [], [], 0
    unobserved = 0
    for (start, truth), (end, _) in zip(markers, markers[1:] + [(stop, "")]):
        while cursor < len(commands) and commands[cursor][0] < start:
            cursor += 1
        first = cursor
        while cursor < len(commands) and commands[cursor][0] < end:
            cursor += 1
        if not truth:
            continue
        check(start >= offset_ms, "cue before recording")
        if first == cursor:
            unobserved += 1
            continue
        part = commands[first:cursor]
        pairs.extend((truth, p) for _, p in part)
        carry = first > 0 and commands[first-1][1] in ACTIONS
        episodes.append(episode(truth, [p for _, p in part], carry, [t-start+offset_ms for t, _ in part]))
    check(pairs, "no labelled decisions")
    report = dict(mode="demo" if synthetic else "recorded", model=head["model"], reference=kind,
                  channels=head["channels"], hz=head["hz"], threshold=THRESHOLD, cue_offset_ms=offset_ms,
                  stop_reason=stop_reason, truncated=truncated, stream_sha256=digest(data), targets_sha256=digest(targets),
                  decisions=len(commands), rejected=sum(p == "REJECT" for _, p in commands),
                  unlabelled=len(commands)-len(pairs), unobserved_intervals=unobserved,
                  labelled=classify(pairs, motor), asynchronous=summarize(episodes), per_minute=None)
    free = (len(markers) == 1 and markers[0] == (0, "REST") or markers == [(0, "REST"), (stop, "")])
    # Only a manifest can designate a complete unprompted recording as free rest.
    return report, episodes, (stop-commands[0][0] if free else 0), head["session"]


def sessions_report(inputs, kind, motor=None, offset_ms=0):
    reports, episodes, sessions, signatures, rows = [], [], set(), set(), []
    for stream, targets in inputs:
        data = stream.read_bytes()
        report, parts, _, session = evaluate_r4(data, targets.read_bytes(), kind, motor, offset_ms)
        fingerprint = replay_digest(data)
        check(session not in sessions and fingerprint not in signatures, "duplicate session or replay")
        sessions.add(session)
        signatures.add(fingerprint)
        check(not reports or reports[0]["model"] == report["model"], "model change")
        reports.append(report)
        episodes.extend(parts)
        for y, values in report["labelled"]["confusion"].items():
            for p, count in values.items():
                rows.extend([(y, p)] * count)
    if len(reports) == 1:
        return reports[0]
    return dict(mode=reports[0]["mode"], model=reports[0]["model"], reference=kind,
                labelled=classify(rows, motor), asynchronous=summarize(episodes),
                runs=reports, per_minute=None, cue_offset_ms=offset_ms)


def bind_ofner(report, paths):
    """Require the same R01–08 and decoder plus distinct R09/10 source files."""
    runs = report.get("runs", [report])
    check(len(paths) == len(runs) and report["reference"] == "annotation"
          and report["cue_offset_ms"] == 501, "Ofner audit count or label convention")
    shared, tests, files = None, [], []
    for run, path in zip(runs, paths):
        raw = path.read_bytes()
        doc = strict_json(raw)
        sources = doc["raw_sha256"]
        check(doc["schema"] == "ofner-reference/1"
              and doc["train"] == list(range(1, 7)) and doc["reserved"] == [7, 8]
              and doc["test"] in ([9], [10]) and doc["test"][0] not in tests
              and doc["cue_offset_ms"] == 501 and doc["historical"] is True
              and doc["stream_sha256"] == run["stream_sha256"]
              and doc["targets_sha256"] == run["targets_sha256"]
              and run["stop_reason"] == doc["stop"] and run["labelled"]["n"] == 144
              and set(sources) == {str(i) for i in [*range(1, 9), *doc["test"]]}
              and all(valid_hash(h) for h in sources.values())
              and len(set(sources.values())) == 9, "Ofner provenance mismatch")
        common = [sources[str(i)] for i in range(1, 9)], doc["modules"]
        check(shared is None or common == shared, "Ofner input or code changed across runs")
        shared = common
        tests.extend(doc["test"])
        files.append(sources[str(tests[-1])])
    check(len(set(files)) == len(files), "repeated Ofner raw file")
    report["ofner"] = dict(train=list(range(1, 7)), reserved=[7, 8], test=tests,
                           history_not_blind=True, test_sha256=files)


def replay_digest(data):
    commands = [(p["tMs"], p["prediction"], p["score"])
                for line in data.decode("utf-8-sig").splitlines() if (p := strict_json(line))["decision"]]
    return digest(json.dumps(commands).encode())


def study(lock_path, manifest_path, motor=None):
    """One fixed decoder per study. Treat dates and raw source hashes as declarations."""
    lock_bytes, manifest_bytes = lock_path.read_bytes(), manifest_path.read_bytes()
    lock, manifest = strict_json(lock_bytes), strict_json(manifest_bytes)
    check(lock["schema"] == "motor-freeze/1" and manifest["schema"] == "motor-study/1"
          and lock["threshold"] == THRESHOLD and lock["model"] in ("M1", "tangent")
          and valid_hash(lock["decoder_sha256"]) and manifest["lock_sha256"] == digest(lock_bytes),
          "study does not match the frozen protocol")
    frozen = date.fromisoformat(lock["frozen_on"])
    train, select = lock["train"], lock["select"]
    check(isinstance(train, list) and train and isinstance(select, list)
          and all(valid_hash(h) for h in train + select) and len(set(train + select)) == len(train + select),
          "invalid training/selection split")
    seen, sessions, stream_hashes = set(train+select), set(), set()
    days = defaultdict(list)
    base = manifest_path.resolve().parent

    def read(field, record):
        path = (base / record[field]).resolve()
        check(path.is_relative_to(base) and path.is_file(), "expected local study file")
        raw = path.read_bytes()
        check(digest(raw) == record[field+"_sha256"], "study file digest mismatch")
        return raw

    check(manifest["runs"], "empty study")
    for row in manifest["runs"]:
        day = date.fromisoformat(row["day"])
        check(day > frozen and row["phase"] in ("free-rest", "repeat")
              and row["decoder_sha256"] == lock["decoder_sha256"] and valid_hash(row["raw_sha256"])
              and row["raw_sha256"] not in seen,
              "not a new frozen test recording")
        seen.add(row["raw_sha256"])
        data = read("stream", row)
        fingerprint = replay_digest(data)
        check(fingerprint not in stream_hashes, "repeated decision sequence")
        stream_hashes.add(fingerprint)
        report, episodes, exposure, session = evaluate_r4(data, read("targets", row),
                                                          "annotation", motor)
        check(report["model"] == lock["model"] and session not in sessions
              and not report["truncated"] and report["unobserved_intervals"] == 0, "incomplete session or decoder mismatch")
        sessions.add(session)
        free = row["phase"] == "free-rest"
        check((free and exposure > 0) or (not free and any(e["truth"] in ACTIONS for e in episodes)),
              "free-rest must cover a whole recording, repeats must include movement")
        days[day].append((row["phase"], report, episodes, exposure))

    reports = []
    for day, runs in sorted(days.items()):
        free = [r for phase, r, _, _ in runs if phase == "free-rest"]
        ms = sum(t for phase, _, _, t in runs if phase == "free-rest")
        starts = sum(r["asynchronous"]["rest"]["entries"] for r in free)
        repeat = summarize([e for phase, _, rows, _ in runs if phase == "repeat" for e in rows])
        reports.append(dict(day=day.isoformat(), free_rest=dict(entries=starts, seconds=ms/1000,
                            per_minute=ratio(60000*starts, ms)), repeated=repeat,
                            has_both_tasks=bool(ms and all(repeat[y]["n"] >= 2 for y in ACTIONS)),
                            runs=[dict(phase=phase, **r) for phase, r, _, _ in runs]))
    return dict(mode="recorded_by_day", days=reports, freeze_sha256=digest(lock_bytes),
                study_sha256=digest(manifest_bytes), frozen_on=frozen.isoformat(),
                provenance="declared_not_independently_verified", prospective_acceptance=False)


def load_motor(path):
    """Code is loaded only at the operator's explicit request, never via a data file."""
    spec = importlib.util.spec_from_file_location("motor_rescore", path / "rescore.py")
    motor = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(motor)
    return motor


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    group = cli.add_mutually_exclusive_group(required=True)
    group.add_argument("--r3c", type=Path, help="external R3C retest directory")
    group.add_argument("--r4", nargs=2, action="append", type=Path, metavar=("STREAM", "TARGETS"))
    group.add_argument("--study", nargs=2, type=Path, metavar=("LOCK", "MANIFEST"))
    cli.add_argument("--ofner-audits", type=Path, nargs="+", help="ordered ofner_targets.py audits")
    cli.add_argument("--kind", choices=("synthetic", "annotation", "plan"))
    cli.add_argument("--cue-offset-ms", type=int, default=0, help="label start minus original cue time")
    cli.add_argument("--motor-review", type=Path, help="trusted checkout of Tools/MotorReview")
    cli.add_argument("--out", type=Path, required=True)
    args = cli.parse_args()
    if (args.cue_offset_ms or args.ofner_audits) and not args.r4:
        cli.error("--cue-offset-ms and --ofner-audits require --r4")
    if bool(args.kind) != bool(args.r4):
        cli.error("--kind is required with --r4 only")
    motor = load_motor(args.motor_review) if args.motor_review else None
    try:
        if args.r3c:
            result = recount_r3(args.r3c, motor)
        elif args.r4:
            result = sessions_report(args.r4, args.kind, motor, args.cue_offset_ms)
            if args.ofner_audits:
                bind_ofner(result, args.ofner_audits)
        else:
            result = study(*args.study, motor)
        report = dict(schema="motor-decision-audit/1", motor_review_crosscheck=motor is not None,
                      offline_only=True, **result)
        data = json.dumps(report, ensure_ascii=False, allow_nan=False, indent=2)
        with args.out.open("x", encoding="utf-8") as out:
            out.write(data+"\n")
    except (OSError, ValueError, KeyError, TypeError, csv.Error) as exc:
        cli.error(str(exc))


if __name__ == "__main__":
    main()
