"""Chunk-invariant historical decoder. Never sends commands to Unity or a physical device."""
import argparse
from pathlib import Path
from time import perf_counter_ns

import mne
import numpy as np
from scipy.signal import sosfilt
from threadpoolctl import threadpool_limits

from . import personal as p
from .compare_personal import signatures
from .contract import csv_write, fresh, obj, sha, write_json
from .diagnose import verify
from .experiment import TEST, TRAIN, File, old


class ReplayDecoder:
    """One instance per recording. Cued mode takes exclusive sample boundaries, never classes."""

    def __init__(self, models, plan, ends=None):
        self.models = models
        self.cued = ends is not None
        self.family = plan["cued" if self.cued else "stream"]
        self.confirm = p.Confirm(1 if self.cued else plan["count"])
        self.ends = iter(ends) if self.cued else None
        self.next = next(self.ends, None) if self.cued else p.WINDOW
        if self.next is not None and self.next < p.WINDOW:
            raise ValueError("early sample")
        self.identity = None
        self.stop = self.sequence = 0
        self.reset()

    def reset(self):
        self.confirm.clear()
        self.state = [np.zeros((len(sos), n, 2)) for sos, n in zip(p.FILTERS, (61, 21))]
        self.tail = [np.empty((n, 0)) for n in (61, 21)]

    def append(self, piece):
        x = np.ascontiguousarray(piece)
        x = x-x.mean(axis=0, keepdims=True)
        for j, signal in enumerate((x, x[old.prior.INDEX])):
            y, self.state[j] = sosfilt(p.FILTERS[j], signal, axis=1, zi=self.state[j])
            self.tail[j] = np.concatenate((self.tail[j], y), axis=1)[:, -p.WINDOW:]

    def feed(self, block):
        ident = (block.clock, block.origin, block.nature, block.units)
        if (block.hz != p.FS or tuple(block.channels) != tuple(old.gdf.EEG)
                or len(block.units) != 61 or block.data.ndim != 2 or block.data.shape[0] != 61
                or block.data.shape[1] == 0 or block.first < self.stop
                or block.sequence <= self.sequence or self.identity not in (None, ident)):
            self.reset()
            raise ValueError("changed or reordered recording")
        self.identity = ident
        clean = block.quality == "ok" and not block.gap and np.isfinite(block.data).all()
        if not clean or block.first != self.stop or block.sequence != self.sequence+1:
            self.reset()
        self.stop, self.sequence = block.stop, block.sequence
        pos = block.first
        result = []
        while self.next is not None and self.next <= block.stop:
            if clean and self.next > pos:
                self.append(block.data[:, pos-block.first:self.next-block.first])
                pos = self.next
            if not clean or self.tail[0].shape[1] < p.WINDOW:
                self.confirm.clear()
                result.append((self.next, "REJECT", None, 0))
            else:
                start = perf_counter_ns()
                scores = p.predict(self.models, self.tail[0][None], self.tail[1][None])[self.family][0]
                index = int(scores.argmax())
                command = self.confirm.step(self.next, p.LABELS[index], float(scores[index]))
                result.append((self.next, command, scores, perf_counter_ns()-start))
            prev = self.next
            self.next = next(self.ends, None) if self.cued else prev+p.HOP
            if self.next is not None and self.next <= prev:
                raise ValueError("nonmonotone decisions")
        if clean and pos < block.stop and self.next is not None:
            self.append(block.data[:, pos-block.first:])
        return result


def verify_run(root, subject, k, models, plan, chunks):
    r = p.read_run(root, subject, k)
    path = old.gdf.discover(root, subject, "MI")[k]
    record = File(path, subject, k)
    verify(record.sha256 == r.digest and record.sha256 not in plan["files"].values(), "digest mismatch")
    for kind in ("stream", "cued"):
        cued = kind == "cued"
        ends = r.ends if cued else np.arange(p.WINDOW, r.fast.shape[1]+1, p.HOP)
        expected = p.batches(r, models, ends)[plan[kind]]
        control = p.stream(ends, expected, 1 if cued else plan["count"], p.THRESHOLD)
        for chunk in chunks:
            decoder = ReplayDecoder(models, plan, ends if cued else None)
            got = [row for block in record.blocks(chunk) for row in decoder.feed(block)]
            rejected = [r for r in got if r[2] is None]
            verify(all(cmd == "REJECT" and end > r.fast.shape[1] for end, cmd, _, _ in rejected),
                   "invalid window accepted")
            usable = [row for row in got if row[2] is not None]
            verify([(end, cmd) for end, cmd, _, _ in usable] == control, "command or sample mismatch")
            delta = float(np.max(np.abs(expected - np.stack([row[2] for row in usable]))))
            verify(delta < 1e-9, "changed score")
            elapsed = np.asarray([row[3] for row in usable])/1e6
            yield dict(subject=subject, run=k, mode=kind, chunk=chunk, model=plan[kind],
                       verified=len(usable), invalid=len(rejected), max_delta=delta,
                       median_inference_ms=float(np.median(elapsed)),
                       p95_inference_ms=float(np.percentile(elapsed, 95)), source_sha256=r.digest)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("s1", "s2", "s4", "plan", "out"):
        parser.add_argument("--"+field, required=field != "s4", type=Path)
    a = parser.parse_args()
    settings = obj(a.plan)
    verify(settings["sources"] == signatures() and settings["threshold"] == p.THRESHOLD, "stale code")
    out = fresh(a.out)
    rows = []
    with mne.use_log_level("ERROR"), threadpool_limits(1):
        for subject, root in ((1, a.s1), (2, a.s2), (4, a.s4)):
            if root is None:
                continue
            plan = settings["plans"][str(subject)]
            train = {k: p.read_run(root, subject, k) for k in TRAIN}
            verify(all(r.digest == plan["files"][str(k)] for k, r in train.items()), "training input")
            models = p.fit(train)
            del train
            verify(p.identities(models) == plan["weights"], "weights")
            for k in TEST:
                rows.extend(verify_run(root, subject, k, models, plan, (32, 157)))
                print(subject, k, "verified", flush=True)
    csv_write(out/"chunks.csv", list(rows[0]), rows)
    summary = dict(plan=sha(a.plan), origin="historical_replay", conditions=len(rows),
                   cued=sum(r["verified"] for r in rows if r["mode"] == "cued"),
                   grid=sum(r["verified"] for r in rows if r["mode"] == "stream"),
                   invalid=sum(r["invalid"] for r in rows), max_delta=max(r["max_delta"] for r in rows))
    write_json(out/"replay.json", summary)
    print(summary)


if __name__ == "__main__":
    main()
