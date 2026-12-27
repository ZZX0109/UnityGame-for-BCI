"""R07. Verify an Ofner MI R4 replay before exporting post-hoc reference CSV."""
import argparse
from collections import Counter
import csv
import hashlib
import io
import json
import math
from pathlib import Path
import sys

from decision_audit import check, digest, packets, strict_json


def targets(session, events, commands, stop):
    names = {1540: "CLOSE", 1541: "OPEN", 1542: "REST"}
    rows, previous = [], -1
    for sample, code in events:
        if code not in names:
            continue
        # Native 512 Hz (cue+.5,cue+2.5] mapped exactly onto integer-ms timestamps.
        start = sample*1000//512 + 501
        end = start + 2000
        check(start > previous and end < stop
              and sum(start <= stamp < end for stamp, _ in commands) == 8, "incomplete Ofner exposure")
        rows.extend(((session, start, names[code]), (session, end, "")))
        previous = end
    check(Counter(value for _, _, value in rows if value) == Counter(dict.fromkeys(names.values(), 6)),
          "expected six independent cues per class")
    text = io.StringIO(newline="")
    csv.writer(text).writerows(rows)
    return text.getvalue().encode("utf-8")


def verify_stream(original, regenerated):
    """R4 streams lack raw-file identity. Re-decode, checking every decision and heartbeat."""
    for line, expected in zip(original.decode("utf-8-sig").splitlines(), regenerated, strict=True):
        actual = strict_json(line)
        for field in ("tMs", "seq", "decision", "quality", "reason", "command", "prediction",
                      "session", "origin", "model", "hz", "channels", "unit", "v", "side"):
            check(actual[field] == expected[field], "R4 replay packet mismatch")
        score = expected["score"]
        check(actual["score"] == score or (type(score) in (float, int)
              and type(actual["score"]) in (float, int)
              and math.isclose(actual["score"], score, rel_tol=0, abs_tol=1e-9)), "R4 score mismatch")


def sha(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def export(args):
    # Only import a user-specified, trusted checkout. Data files cannot select modules.
    sys.path.insert(0, str(args.r4.resolve()))
    import mne
    from threadpoolctl import threadpool_limits
    from Tools.BCIMotorLab import ofner_gdf, decoder, protocol, sources

    modules = [ofner_gdf, decoder, protocol, sources]
    check(all(Path(m.__file__).resolve().is_relative_to(args.r4.resolve()) for m in modules),
          "wrong R4 checkout")
    files = [ofner_gdf.discover(folder, args.subject, "MI")
             for folder in (args.train, args.reserved, args.gdf)]
    check(set(files[0]) == set(range(1, 7)) and set(files[1]) == {7, 8}
          and args.gdf.is_file() and set(files[2]) in ({9}, {10}), "expected disjoint R01–06/07–08/09 or 10")
    paths = {n: path for group in files for n, path in group.items()}
    hashes = {n: sha(p) for n, p in paths.items()}
    check(len(set(hashes.values())) == 9, "reused run")
    data = args.stream.read_bytes()
    head, commands, stop, reason = packets(data)
    check(head["origin"] == "recorded", "recorded stream required")
    with threadpool_limits(1):
        model = decoder.train(args.train, args.subject, head["model"], args.gdf)
        replay = protocol.decode(sources.recorded(args.gdf), "recorded", model, session=head["session"])
        verify_stream(data, replay)
    with mne.io.read_raw_gdf(args.gdf, preload=False, verbose="ERROR") as raw:
        check(raw.info["sfreq"] == 512, "wrong sampling rate")
        events = ofner_gdf.cue_events(raw, set(raw.annotations.description))
    data_csv = targets(head["session"], events, commands, stop)
    check(hashes == {n: sha(p) for n, p in paths.items()} and args.stream.read_bytes() == data,
          "source changed during verification")
    audit = dict(schema="ofner-reference/1", train=sorted(files[0]), reserved=sorted(files[1]),
                 test=sorted(files[2]), raw_sha256=hashes, stream_sha256=digest(data), stop=reason,
                 targets_sha256=digest(data_csv), cue_offset_ms=501, historical=True,
                 modules={m.__name__: sha(Path(m.__file__)) for m in modules})
    with args.out.open("xb") as output:
        output.write(data_csv)
    return audit


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    for name in ("r4", "train", "reserved", "gdf", "stream", "out"):
        cli.add_argument("--"+name, required=True, type=Path)
    cli.add_argument("--subject", required=True, type=int)
    args = cli.parse_args()
    print(json.dumps(export(args), indent=2))


if __name__ == "__main__":
    main()
