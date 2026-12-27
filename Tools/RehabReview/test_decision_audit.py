"""Synthetic-only fixtures. Native packet shapes do not represent human recordings."""
import csv
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import decision_audit as audit
import ofner_targets as ofner


def stream(session="a", seq=("REST", "OPEN", "OPEN", "REJECT", "CLOSE", "OPEN"), sim=False):
    tick, warm = (100, 1000) if sim else (125, 2000)
    events = []
    last, pred, score = "REST", None, None
    for i in range(warm//tick + 2*len(seq)):
        stamp = i*tick
        decision = stamp >= warm and i % 2 == 0
        if decision:
            last = seq[(stamp-warm)//(2*tick)]
            pred, score = ("OPEN", .59) if last == "REJECT" else (last, .6)
        events.append(dict(v="neuralife.motor/1", origin="synthetic" if sim else "recorded",
                           session=session, side="right", model="sim32" if sim else "tangent",
                           unit="uV", hz=250 if sim else 512, channels=32 if sim else 61,
                           seq=i, tMs=stamp, prediction=pred, score=score, command=last,
                           quality="ok", decision=decision, reason=""))
    events.append(dict(events[-1], seq=len(events), tMs=stamp+tick, decision=False, command="STOP",
                       score=None, prediction=None, reason="end"))
    return events


def raw(events):
    return "\n".join(json.dumps(r) for r in events).encode()


def synthetic_r3(folder, change=None):
    tables = {"trials.csv": [], "segments.csv": []}
    for method in ("original", "upstream"):
        for s in range(1, 16):
            for run in (9, 10):
                digest = audit.digest(f"{s}/{run}".encode())
                for trial in range(18):
                    y = trial % 3
                    key = dict(subject=s, run=run, trial=trial, actual=y, source_sha256=digest, method=method)
                    tables["trials.csv"].append(dict(key, sample=2560+2048*trial, command=(3, 1, 2)[y]))
                    commands = (["REJECT"]*8, ["CLOSE", "REJECT", "OPEN"]+["REST"]*5,
                                ["OPEN"]+["REST"]*7)[y]
                    tables["segments.csv"].append(dict(
                        key, carry_in=y == 2, commands="|".join(commands), first_hit_ms=("", 1250, 1000)[y],
                        opposite=y == 1, entries=(0, 2, 0)[y], correct_start=y == 1, active_hops=(0, 2, 1)[y]))
    if change:
        change(tables)
    hashes = {}
    for name, rows in tables.items():
        with (folder/name).open("w", newline="") as out:
            writer = csv.DictWriter(out, fieldnames=rows[0].keys())
            writer.writeheader()
            writer.writerows(rows)
        hashes[name] = audit.digest((folder/name).read_bytes())
    (folder/"audit.json").write_text(json.dumps(dict(split=[9, 10], records=30, history_not_blind=True,
        preview_only=True, lock_sha256="a"*64, source_commit="b"*40, cued_per_method=540,
        segments_per_method=540, outputs=hashes)))


class DecisionAuditTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)

    def test_r3_pairing_and_carry(self):
        synthetic_r3(self.folder)
        result = audit.recount_r3(self.folder)
        self.assertIsNone(result["per_minute"])
        for report in result["reports"].values():
            self.assertEqual(report["cued"]["rejected"], 180)
            stats = report["asynchronous"]
            self.assertEqual(stats["rest"]["entries"], 0)
            self.assertEqual(stats["rest"]["affected"], 180)
            self.assertEqual(stats["rest"]["active_s"], 45)
            self.assertEqual(stats["OPEN"]["p95_ms"], 1250)
            self.assertIsNone(stats["CLOSE"]["p95_ms"])
            self.assertEqual(stats["motion"]["opposite"], 180)
        with (self.folder/"segments.csv").open("ab") as output:
            output.write(b"\n")
        with self.assertRaisesRegex(ValueError, "digest"):
            audit.recount_r3(self.folder)

    def test_r3_bad_exports_even_if_rehashed(self):
        for mutate in (lambda t: t["segments.csv"].pop(),
                       lambda t: t["trials.csv"][0].update(run=7),
                       lambda t: t["trials.csv"][1].update(sample=4609),
                       lambda t: t["segments.csv"][1].update(entries=1),
                       lambda t: t["segments.csv"][1].update(trial=2),
                       lambda t: t["segments.csv"][1].update(commands="REST")):
            synthetic_r3(self.folder, mutate)
            with self.assertRaises(ValueError):
                audit.recount_r3(self.folder)

    def test_r4_half_open_carry_and_rejection(self):
        data = raw(stream())
        targets = b"a,2100,OPEN\na,2500,REST\na,3250,CLOSE"
        result = audit.evaluate_r4(data, targets, "annotation", offset_ms=501)[0]
        self.assertEqual(result["unlabelled"], 1)
        self.assertEqual(result["labelled"]["n"], 5)
        self.assertEqual(result["labelled"]["rejected"], 1)
        self.assertIsNone(result["per_minute"])
        stats = result["asynchronous"]
        self.assertEqual(stats["rest"]["entries"], 1)
        self.assertEqual(stats["rest"]["carry_in"], 1)
        self.assertEqual(stats["rest"]["active_decisions"], 2)
        self.assertEqual(stats["OPEN"]["median_ms"], 651)
        self.assertEqual(stats["CLOSE"]["opposite"], 1)
        self.assertEqual(stats["motion"]["missed"], 1)
        self.assertIsNone(stats["CLOSE"]["p95_ms"])
        self.assertAlmostEqual(audit.quantile([1, 2, 3, 4], .95), 3.85)

    def test_r4_stop_and_bad_tail(self):
        events = stream()
        events[-1].update(tMs=events[-2]["tMs"]+1, quality="lost", reason="invalid_signal")
        result = audit.evaluate_r4(raw(events), b"a,2100,OPEN\na,3000,", "annotation")[0]
        self.assertTrue(result["truncated"])
        with self.assertRaisesRegex(ValueError, "loss"):
            audit.evaluate_r4(raw(events), b"a,2100,OPEN", "annotation")

    def test_bad_packet_or_target(self):
        for change in (dict(label="OPEN"), dict(joints=[]), dict(decision=1), dict(tMs=999),
                       dict(channels=32), dict(seq=0), dict(quality="lost"), dict(command="CLOSE")):
            packets = stream()
            packets[1].update(change)
            with self.assertRaises(ValueError):
                audit.packets(raw(packets))
        for targets in (b"b,0,REST", b"a,0,REST\na,0,OPEN", b"a,0,UNKNOWN", b"0,OPEN", b"a,3530,OPEN"):
            with self.assertRaises(ValueError):
                audit.evaluate_r4(raw(stream()), targets, "annotation")
        with self.assertRaises(ValueError):
            audit.evaluate_r4(raw(stream(sim=True)), b"a,0,REST", "annotation")
        demo = audit.evaluate_r4(raw(stream(sim=True)), b"a,0,REST", "synthetic")[0]
        self.assertEqual(demo["mode"], "demo")
        self.assertIsNone(demo["per_minute"])
        with self.assertRaises(ValueError):
            audit.strict_json('{"a":1,"a":2}')

    def test_duplicate_replay(self):
        inputs = []
        for name in ("a", "b"):
            data, targets = self.folder/name, self.folder/(name+".csv")
            data.write_bytes(raw(stream(name)))
            targets.write_text(f"{name},0,REST")
            inputs.append((data, targets))
        with self.assertRaisesRegex(ValueError, "duplicate"):
            audit.sessions_report(inputs, "annotation")

    def test_ofner_markers_and_stream_mismatch(self):
        cues = [(5120+2048*i, 1540+i%3) for i in range(18)]
        grid = [(t, "REST") for t in range(2000, 90000, 250)]
        csv_data = ofner.targets("a", cues, grid, 90000)
        self.assertEqual(csv_data.splitlines()[:2], [b"a,10501,CLOSE", b"a,12501,"])
        with self.assertRaises(ValueError):
            ofner.targets("a", cues, grid[40:], 90000)
        packets = stream()
        other = stream()
        ofner.verify_stream(raw(packets), other)
        other[-2]["score"] = .99
        with self.assertRaises(ValueError):
            ofner.verify_stream(raw(packets), other)

    def test_b19_rates_require_complete_frozen_runs(self):
        lock = self.folder/"lock.json"
        manifest = self.folder/"study.json"
        lock.write_text(json.dumps(dict(schema="motor-freeze/1", frozen_on="2026-05-01",
            train=["a"*64], select=["b"*64], decoder_sha256="c"*64, threshold=.6, model="tangent")))
        runs = []
        for name, phase, seq, targets in (
                ("a", "free-rest", ["OPEN", "CLOSE", "REJECT", "OPEN"]+["REST"]*236, "a,0,REST"),
                ("b", "repeat", ["OPEN", "CLOSE"]*2, "b,2000,OPEN\nb,2250,CLOSE\nb,2500,OPEN\nb,2750,CLOSE")):
            data = raw(stream(name, seq))
            (self.folder/name).write_bytes(data)
            (self.folder/(name+".csv")).write_text(targets, newline="")
            runs.append(dict(phase=phase, decoder_sha256="c"*64, day="2026-05-02",
                             raw_sha256=audit.digest(name.encode()), stream=name, stream_sha256=audit.digest(data),
                             targets=name+".csv", targets_sha256=audit.digest(targets.encode())))

        def run(rows):
            manifest.write_text(json.dumps(dict(schema="motor-study/1", lock_sha256=audit.digest(lock.read_bytes()),
                                                runs=rows)))
            return audit.study(lock, manifest)["days"][0]
        result = run(runs)
        self.assertEqual(result["free_rest"], dict(entries=2, seconds=60, per_minute=2))
        self.assertTrue(result["has_both_tasks"])
        self.assertIsNone(run(runs[1:])["free_rest"]["per_minute"])
        for updates in (dict(day="2026-05-01"), dict(decoder_sha256="x"*64),
                        dict(raw_sha256="b"*64), dict(targets_sha256="c"*64), dict(phase="free-rest")):
            with self.assertRaises(ValueError):
                run([runs[0], dict(runs[1], **updates)])

    def test_ofner_lineage(self):
        report = dict(reference="annotation", cue_offset_ms=501, runs=[])
        paths = []
        for n in (9, 10):
            source = {str(i): audit.digest(str(i).encode()) for i in [*range(1, 9), n]}
            bindings = dict(stream_sha256=audit.digest(f"s{n}".encode()), targets_sha256=audit.digest(f"t{n}".encode()))
            report["runs"].append(dict(**bindings, stop_reason="end", labelled={"n": 144}))
            doc = dict(**bindings, schema="ofner-reference/1", train=list(range(1, 7)), reserved=[7, 8],
                       test=[n], cue_offset_ms=501, historical=True, stop="end", raw_sha256=source,
                       modules={"decoder": "a"*64})
            paths.append(self.folder/str(n))
            paths[-1].write_text(json.dumps(doc))
        audit.bind_ofner(report, paths)
        self.assertEqual(report["ofner"]["test"], [9, 10])
        with self.assertRaises(ValueError):
            audit.bind_ofner(report, paths[::-1])
        doc["raw_sha256"]["1"] = "b"*64
        paths[-1].write_text(json.dumps(doc))
        with self.assertRaisesRegex(ValueError, "changed"):
            audit.bind_ofner(report, paths)
