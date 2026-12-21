"""r3/1 invariants. Never sort a single stream to hide a rollback."""
from pathlib import Path
from collections import Counter, defaultdict
import csv
import hashlib
import json
import math

VERSION = "r3/1"
METHOD = "R3A.1"
ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / "Tests/R3A/fixtures"
FIELDS = "session trial task hand source assist metric value unit valid reason n_valid n_total method".split()


def obj(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False, allow_nan=False), encoding="utf8")


def lines(path):
    with Path(path).open(encoding="utf-8-sig") as f:
        return [json.loads(line) for line in f]


def dump(path, rows):
    with path.open("w", encoding="utf8", newline="\n") as f:
        for row in rows:
            print(json.dumps(row, ensure_ascii=False, allow_nan=False), file=f)


def csv_write(path, fields, rows):
    with path.open("w", encoding="utf8", newline="") as f:
        out = csv.DictWriter(f, fieldnames=fields)
        out.writeheader()
        out.writerows(rows)


def sha(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f,'sha256').hexdigest()


def fresh(path):
    path = Path(path)
    path.mkdir(parents=True, exist_ok=True)
    if any(path.iterdir()):
        raise FileExistsError(f"Use a new or empty output directory: {path}")
    return path


def key(r):
    return (r["session"],r["trial"],r["stream"],r["seq"])


def finite(x):
    return type(x) in (float,int) and math.isfinite(x)


def point(p):
    return isinstance(p,list) and len(p)==3 and all(map(finite,p))


def check(r):
    if not isinstance(r,dict) or r.get("v") != VERSION:
        raise ValueError("schema")
    if not all(isinstance(r.get(k),str) and r[k].strip() for k in
               ("session","trial","stream","clock","assist","kind")):
        raise ValueError("missing_identifier")
    for k in ("seq","t_us"):
        if type(r.get(k)) != int or r[k] < 0:
            raise ValueError(k)
    if (r.get("source") not in ("live","sim","replay") or
            r.get("nature") not in ("measured","estimated","preset") or
            r.get("hand") not in ("R","L","both","none") or
            type(r.get("valid")) != bool or "ref" not in r):
        raise ValueError("provenance")
    if r["kind"] == "decision":
        if r.get("preview_only") is not True or not r.get("ref") or not r.get("decision_id"):
            raise ValueError("preview_only")
    elif r["kind"] == "event":
        if not r.get("name"):
            raise ValueError("missing_event_name")
    elif r["kind"] == "intent":
        if r.get("command") not in ("CLOSE","HOLD","OPEN","REST","STOP","REJECT"):
            raise ValueError("unknown_intent")
        if r.get("score") is not None and not finite(r["score"]):
            raise ValueError("invalid_score")
    elif r["kind"]=="gaze" and r.get("target_id") is not None and not isinstance(r["target_id"],str):
        raise ValueError("invalid_target")
    elif r["kind"] not in ("gaze","motion"):
        raise ValueError("unknown_kind")


def audit(rows):
    if not rows:
        raise ValueError("empty_input")
    seen, prev, flags = set(), {}, defaultdict(list)
    last_point = {}
    for row in rows:
        check(row)
        k = key(row)
        if k in seen:
            raise ValueError("duplicate_key")
        seen.add(k)
        seq,t = prev.get(k[:3],(-1,-1))
        if row["seq"] != seq+1:
            flags[k].append("sequence_gap" if row["seq"] > seq else "sequence_reversal")
        if row["kind"]=="motion":
            track=(*k[:3],row["hand"],row.get("point"))
            if row["t_us"]==last_point.get(track):
                flags[k].append("nonincreasing_motion_time")
            last_point[track]=row["t_us"]
        if row["t_us"] < t:
            flags[k].append("clock_backwards")
        if not row["valid"]:
            flags[k].append(row.get("reason") or "invalid_sample")
        if row["kind"]=="motion" and row.get("point")=="wrist" and not point(row.get("p_m")):
            flags[k].append("missing_position")
        prev[k[:3]] = (row["seq"],row["t_us"])
    return dict(flags)


def aligned(rows):
    return (len({r["clock"] for r in rows}) == 1 and
            len({r["source"] for r in rows}) == 1 and
            all(r["clock"].lower() not in ("unknown","unmapped","unsynced") and
                r.get("aligned",True) is not False and
                r.get("alignment") not in ("unknown","none_unaligned","unsynced","unmapped","unaligned") and
                (r.get("alignment")!="single_stream" or len({p["stream"] for p in rows})==1)
                for r in rows))


def detail(rows,flags):
    missing=Counter()
    for r in rows:
        for name in ("raw_time","raw_unit","raw_clock"):
            if r.get(name) is None:
                missing[name]+=1
    return dict(n_valid=len(rows)-len(flags),n_invalid=len(flags),n_total=len(rows),
                missing_fields=dict(missing),reasons=dict(Counter(e for rr in flags.values() for e in rr)))


def group(rows):
    result=defaultdict(list)
    for r in rows:
        result[r["session"],r["trial"]].append(r)
    return list(result.values())
