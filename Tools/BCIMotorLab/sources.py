"""All raw transports yield contiguous time-major blocks. No labels on this bus."""
from dataclasses import dataclass
import csv
import json
from pathlib import Path
from typing import Iterator, Protocol

import mne
import numpy as np

from .ofner_gdf import EEG, FS
from .synthetic import CHANNELS_32, SCHEMA, synthesize


def json_row(line):
    """Reject ambiguous JSON objects before interpreting any clock or command."""
    def unique(pairs):
        obj = {}
        for name,value in pairs:
            if name in obj:
                raise ValueError("duplicate JSON field "+name)
            obj[name] = value
        return obj

    def invalid(token):
        raise ValueError("non-finite JSON literal "+token)

    row = json.loads(line,object_pairs_hook=unique,parse_constant=invalid)
    if not isinstance(row,dict):
        raise ValueError("expected JSON object")
    return row


@dataclass(frozen=True)
class Block:
    origin: str
    seq: int                      # one-based transport index
    first: int                    # zero-based sample clock
    hz: int
    names: tuple[str, ...]
    unit: str
    data: np.ndarray
    valid: np.ndarray
    device_ns: int | None = None  # monotonic acquisition time of FIRST sample

    @property
    def stop(self):
        return self.first + len(self.data)


class Live(Protocol):
    def __iter__(self) -> Iterator[Block]: ...


def canonical(names):
    known = {n.casefold(): n for n in (*CHANNELS_32, *EEG)}
    result = tuple(known.get(n.strip().casefold(), n.strip()) for n in names)
    if not all(result) or len(set(n.casefold() for n in result)) != len(result):
        raise ValueError("duplicate or empty channel")
    return result


def checked(blocks, origin):
    identity = stamp = None
    first = 0
    for seq, b in enumerate(blocks, 1):
        if (type(b.seq) is not int or type(b.first) is not int or b.origin != origin or b.seq != seq or b.first != first or not 100 <= b.hz <= 4096
                or int(b.hz) != b.hz or b.unit not in ("uV", "V", "GDF:0", "GDF:512")
                or not 1 <= len(b.names) <= 256 or b.names != canonical(b.names)
                or not len(b.data) or b.data.shape != (len(b.data), len(b.names))
                or b.valid.shape != (len(b.data),) or not np.isin(b.valid, (0, 1)).all()):
            raise ValueError("invalid stream, clock, sequence, shape or units")
        current = (b.hz, b.names, b.unit)
        if identity and current != identity:
            raise ValueError("stream changed")
        if origin == "live":
            if (b.unit.startswith("GDF:") or type(b.device_ns) is not int or b.device_ns < 0
                    or (stamp is not None and (b.device_ns <= stamp or
                        abs((b.device_ns - anchor) * b.hz / 1e9 - first) > 1))):
                raise ValueError("unmapped or discontinuous acquisition clock")
            if stamp is None:
                anchor = b.device_ns
            stamp = b.device_ns
        identity, first = current, b.stop
        yield b
    if not first:
        raise ValueError("empty stream")


def arrays(values, valid, hz, names, origin, unit="uV", size=64):
    x = np.asarray(values, dtype=float)
    mask = np.asarray(valid)
    if x.ndim != 2 or mask.shape != (len(x),) or size <= 0:
        raise ValueError("bad samples")
    for seq, i in enumerate(range(0, len(x), size), 1):
        yield Block(origin, seq, i, hz, canonical(names), unit, x[i:i+size], mask[i:i+size])


def simulation(seconds=20, seed=42):
    if not 4 <= seconds <= 600:
        raise ValueError("duration outside 4..600 s")
    x, ok, _, _ = synthesize(seconds, 250, seed, 2, 50, 5, 0, 2, 2)
    return arrays(x, ok, 250, CHANNELS_32, "synthetic", size=25)


def gdf_signal(raw, path):
    # Ofner only. Ignore auxiliary channels and annotations at inference.
    names = canonical(raw.ch_names[:61])
    header = raw._raw_extras[0]
    if (names != tuple(EEG) or raw.info["sfreq"] != FS or raw.first_samp != 0
            or not np.all(np.asarray(header["n_samps"][:61]) == FS)):
        raise ValueError("unexpected GDF montage, sample rate or origin")
    with path.open("rb") as f:
        if not f.read(8).startswith(b"GDF 2."):
            raise ValueError("expected Ofner GDF 2.x")
        f.seek(256 + len(raw.ch_names)*(16+80+6))
        codes = np.frombuffer(f.read(122), dtype="<u2")
    if len(codes) != 61 or len(set(codes)) != 1 or codes[0] not in (0, 512, 4274, 4275):
        raise ValueError("mixed or unsupported GDF physical dimensions")
    unit = "V" if codes[0] in (4274, 4275) else f"GDF:{codes[0]}"
    return raw.get_data(picks=list(range(61))), unit


def recorded(path: Path, *, hz=None, origin="recorded"):
    if origin not in ("synthetic", "recorded"):
        raise ValueError("file is never live")
    ext = path.suffix.lower()
    if ext == ".npz":
        with np.load(path, allow_pickle=False) as f:
            yield from arrays(f["signal_uv"], f["valid"], f["sample_rate_hz"].item(),
                              f["channels"].tolist(), origin)
    elif ext == ".csv":
        if not hz:
            raise ValueError("CSV needs --hz and microvolts")
        with path.open(encoding="utf-8-sig", newline="") as f:
            rows = csv.reader(f)
            header = next(rows, [])
            if header[:2] != ["time_s", "valid"]:
                raise ValueError("expected time_s,valid,<ordered EEG channels in uV>")
            x, ok = [], []
            for i, (t, flag, *row) in enumerate(rows):
                if not abs(float(t)*hz-i) < .01 or flag not in ("0", "1"):
                    raise ValueError("invalid sample time or validity")
                x.append([float(v or "nan") for v in row])
                ok.append(int(flag))
            yield from arrays(x, ok, hz, header[2:], origin)
    elif ext == ".jsonl":
        with path.open(encoding="utf-8-sig") as f:
            session = None
            for line in f:
                row = json_row(line)
                synthetic = origin == "synthetic"
                if (row.get("schema") != (SCHEMA if synthetic else "neuralife.raw/1")
                        or row.get("synthetic") is not synthetic or not row.get("session_id")
                        or row["session_id"] != (session or row["session_id"])):
                    raise ValueError("not a single raw EEG stream")
                session = row["session_id"]
                yield Block(origin, row["sequence"]+1, row["first_sample"], row["sample_rate_hz"],
                            canonical(row["channel_names"]), "uV",
                            np.asarray(row["values_uv"], float), np.asarray(row["valid"]))
    elif ext == ".gdf" and origin == "recorded":
        with mne.io.read_raw_gdf(path, preload=False, verbose="ERROR") as raw:
            data, unit = gdf_signal(raw, path)
            yield from arrays(data.T, np.ones(data.shape[1], bool), FS, EEG, origin, unit)
    elif ext == ".edf" and origin == "recorded":
        with mne.io.read_raw_edf(path, preload=False, verbose="ERROR") as raw:
            if (any(raw._orig_units.get(n) not in ("µV", "uV", "V", "mV") for n in raw.ch_names)
                    or len(set(raw._raw_extras[0]["n_samps"][:len(raw.ch_names)])) != 1):
                raise ValueError("unknown units or mixed EDF rates")
            yield from arrays(raw.get_data().T, np.ones(raw.n_times, bool),
                              raw.info["sfreq"], raw.ch_names, origin, "V")
    else:
        raise ValueError("unsupported recording or origin")
