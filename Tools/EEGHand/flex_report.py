"""Package verified Miller ECoG scores and held-out trajectories in a standalone HTML page."""
import argparse
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
from flex_score import SLOTS, STEP, check_selection, load, summarize
from score import read_object


def pack_trial(rows):
    trial = {k: rows[0][k] for k in ("trial", "cue", "predicted", "base_predicted")}
    trial["frames"] = [{k: r[k] for k in ("stop", "raw", "ref", "copy")} for r in rows]
    return trial


def build(root):
    path = root / "scores.json"
    scores = read_object(path.read_text(encoding="utf-8-sig"), path)
    if scores.get("dataset") != "Miller fingerflex" or scores.get("modality") != "ECoG":
        raise ValueError(f"{path}: expected Miller fingerflex ECoG scores")
    paths = sorted(root.glob("*/test.jsonl"))
    hashes = {}
    records = {p.parent.name: load(p, hashes) for p in paths}
    if not records or hashes != scores.get("sha256"):
        raise ValueError(f"{root}: missing, extra or changed test records since scoring")
    check_selection(root, records)
    by_record = {name: summarize(trials) for name, trials in records.items()}
    pooled = summarize([trial for group in records.values() for trial in group])
    if by_record != scores.get("by_record") or pooled != scores.get("pooled"):
        raise ValueError(f"{path}: metrics disagree with held-out records")
    return dict(step_ms=STEP, slots=SLOTS, by_record=by_record, pooled=pooled,
                records={k: [pack_trial(t) for t in trials] for k, trials in records.items()})


def generate(root):
    data = build(root)
    template = Path(__file__).with_name("flex_view.html").read_text(encoding="utf-8")
    # File names may contain HTML delimiters. Keep them inside the JSON script element.
    payload = json.dumps(data, ensure_ascii=True, allow_nan=False, separators=(",", ":"))
    html = template.replace("__FLEX_DATA__", payload.replace("<", "\\u003c"))
    output = root / "index.html"
    output.write_text(html, encoding="utf-8")
    return output


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    args = parser.parse_args()
    try:
        print(generate(args.root))
    except (ValueError, OSError, OverflowError) as exc:
        parser.error(str(exc))
