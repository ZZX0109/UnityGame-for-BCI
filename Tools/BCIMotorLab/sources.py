"""All raw transports yield contiguous time-major blocks. No labels on this bus."""
from dataclasses import dataclass, replace
import csv
import json
from numbers import Real
from pathlib import Path
from typing import Iterator, Protocol

import mne
import numpy as np

from .ofner_gdf import EEG, FS
from .synthetic import CHANNELS_32, SCHEMA, synthesize


# Same exclusive numeric limit as MotorGate.Valid. Not a clinical threshold.
WIRE_LIMIT = 1e16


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
    if isinstance(names, str):
        raise ValueError("expected channel names")
    names = tuple(names)
    if not all(isinstance(n, str) for n in names):
        raise ValueError("expected channel names")
    known = {n.casefold(): n for n in (*CHANNELS_32, *EEG)}
    result = tuple(known.get(n.strip().casefold(), n.strip()) for n in names)
    if not all(result) or len(set(n.casefold() for n in result)) != len(result):
        raise ValueError("duplicate or empty channel")
    return result


def _valid_rate(hz):
    return isinstance(hz, Real) and 100 <= hz <= 4096 and int(hz) == hz


def decode_step(hz):
    return 25 if hz == 250 else 64


def _clock(seq, first, hz, expected_seq, expected_first):
    # JSON booleans compare equal to 0/1 and become integers after +1.
    # Validate the wire values before changing the sequence numbering.
    if (type(seq) is not int or seq != expected_seq or type(first) is not int
            or first != expected_first or not _valid_rate(hz)):
        raise ValueError("invalid stream clock or sequence")


def _measurements(data):
    """Do not expose the underlying value of a masked electrode."""
    if data.dtype.kind not in "iuf":
        raise ValueError("expected real-valued EEG measurements")
    if np.ma.isMaskedArray(data):
        return data.astype(float, copy=False).filled(np.nan)
    return np.asarray(data, dtype=float)


def checked(blocks, origin):
    identity = stamp = anchor = None
    first = 0
    for seq, b in enumerate(blocks, 1):
        _clock(b.seq, b.first, b.hz, seq, first)
        if (b.origin != origin or b.unit not in ("uV", "V", "GDF:0", "GDF:512")
                or not isinstance(b.names, tuple) or not 1 <= len(b.names) <= 256 or b.names != canonical(b.names)
                or not isinstance(b.data, np.ndarray) or b.data.ndim != 2 or not len(b.data)
                or b.data.shape[1] != len(b.names) or not isinstance(b.valid, np.ndarray)
                or b.valid.shape != (len(b.data),) or b.valid.dtype.kind not in "biuf"
                or np.ma.is_masked(b.valid) or not np.isin(b.valid, (0, 1)).all()):
            raise ValueError("invalid stream, clock, sequence, shape or units")
        current = (b.hz, b.names, b.unit)
        if identity and current != identity:
            raise ValueError("stream changed")
        if origin == "live":
            if b.unit.startswith("GDF:") or type(b.device_ns) is not int or b.device_ns < 0:
                raise ValueError("unmapped or discontinuous acquisition clock")
            if stamp is None:
                anchor = b.device_ns
            else:
                # A shift can be small relative to the first block yet span
                # two samples relative to the last one. Compare in integer
                # nanoseconds times Hz to avoid rounding long timestamps.
                ns = 1_000_000_000
                hz = int(b.hz)
                total = (b.device_ns - anchor) * hz - first * ns
                local = (b.device_ns - stamp) * hz - previous_size * ns
                # At exactly -1 the first sample repeats the previous last.
                if abs(total) > ns or not -ns < local <= ns:
                    raise ValueError("discontinuous acquisition clock")
            stamp, previous_size = b.device_ns, len(b.data)
        # Validate the entire transport block before interpreting sample loss.
        data = _measurements(b.data)
        identity, first = current, b.stop
        yield b if data is b.data else replace(b, data=data)
    if not first:
        raise ValueError("empty stream")


def arrays(values, valid, hz, names, origin, unit="uV", size=64):
    # Preserve masks through slicing. A later block must not supersede a
    # terminal event in a block that has already been consumed.
    x = np.asanyarray(values)
    mask = np.asanyarray(valid)
    if x.ndim != 2 or mask.shape != (len(x),) or size <= 0:
        raise ValueError("bad samples")
    for seq, i in enumerate(range(0, len(x), size), 1):
        yield Block(origin, seq, i, hz, canonical(names), unit, _measurements(x[i:i+size]), mask[i:i+size])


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


def _raw_jsonl(lines, origin):
    synthetic = origin == "synthetic"
    schema = SCHEMA if synthetic else "neuralife.raw/1"
    session, first = None, 0
    for seq, line in enumerate(lines):
        row = json_row(line)
        sid = row.get("session_id")
        if (row.get("schema") != schema or row.get("synthetic") is not synthetic
                or not isinstance(sid, str) or not sid.strip() or (session is not None and sid != session)):
            raise ValueError("not a single raw EEG stream")
        session = sid
        hz = row.get("sample_rate_hz")
        _clock(row.get("sequence"), row.get("first_sample"), hz, seq, first)
        if not all(isinstance(row.get(k), list) for k in ("channel_names", "values_uv", "valid")):
            raise ValueError("missing raw EEG arrays")
        names = canonical(row["channel_names"])
        # Validate JSON types before NumPy can turn true into 1.0 or
        # "NaN" into a missing sample. Only null denotes absent data.
        for sample in row["values_uv"]:
            if (not isinstance(sample, list) or len(sample) != len(names) or
                    any(v is not None and type(v) not in (int, float) for v in sample)):
                raise ValueError("malformed raw EEG arrays")
        try:
            data = np.asarray(row["values_uv"], dtype=float)
            valid = np.asarray(row["valid"])
        except (TypeError, OverflowError, ValueError) as exc:
            raise ValueError("malformed raw EEG arrays") from exc
        yield Block(origin, seq+1, first, hz, names, "uV", data, valid)
        first += len(data)


def _lines(path):
    # TextIO decodes ahead. Defer UTF-8 errors until the affected line is
    # consumed, while retaining BOM handling and universal newlines.
    with path.open(encoding="utf-8-sig", errors="surrogateescape", newline="") as f:
        for line in f:
            if not line.isascii():
                line.encode("utf-8")  # strict check rejects escaped invalid bytes
            yield line


def _raw_csv(lines, hz, origin):
    if not _valid_rate(hz):
        raise ValueError("CSV needs --hz and microvolts")
    rows = csv.reader(lines, strict=True)
    header = next(rows, [])
    if header[:2] != ["time_s", "valid"] or len(header) < 3:
        raise ValueError("expected time_s,valid,<ordered EEG channels in uV>")
    names = canonical(header[2:])
    seq, first, step = 1, 0, decode_step(hz)
    x, ok = [], []
    for i, row in enumerate(rows):
        if (len(row) != len(header) or not abs(float(row[0])*hz-i) < .01
                or row[1] not in ("0", "1")):
            raise ValueError("invalid CSV sample time, validity or width")
        values = [float(v or "nan") for v in row[2:]]
        x.append(values)
        ok.append(int(row[1]))
        # Let the decoder decide whether to stop before requesting another
        # record. Direct readers may still consume the remaining rows.
        if (i+1) % step == 0 or not ok[-1] or not all(abs(v) < WIRE_LIMIT for v in values):
            yield Block(origin, seq, first, hz, names, "uV", np.asarray(x), np.asarray(ok))
            seq, first = seq+1, i+1
            x, ok = [], []
    if x:
        yield Block(origin, seq, first, hz, names, "uV", np.asarray(x), np.asarray(ok))


def recorded(path: Path, *, hz=None, origin="recorded"):
    if origin not in ("synthetic", "recorded"):
        raise ValueError("file is never live")
    ext = path.suffix.lower()
    if ext == ".npz":
        with np.load(path, allow_pickle=False) as f:
            yield from arrays(f["signal_uv"], f["valid"], f["sample_rate_hz"].item(),
                              f["channels"].tolist(), origin)
    elif ext == ".csv":
        try:
            yield from _raw_csv(_lines(path), hz, origin)
        except csv.Error as exc:
            raise ValueError("malformed raw EEG CSV") from exc
    elif ext == ".jsonl":
        yield from _raw_jsonl(_lines(path), origin)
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
