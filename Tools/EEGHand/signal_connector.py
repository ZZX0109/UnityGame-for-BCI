"""Signal sources and sample-clocked decoding. No labels or actuator access here."""
from dataclasses import dataclass
from typing import Iterator, Protocol
import hashlib
import json
import time

import mne
import numpy as np
from scipy.signal import butter, sosfilt

import ofner_gdf as gdf
import mi_validation as prior

FS = gdf.FS
CHANNELS = tuple(gdf.EEG)
WINDOW = FS * 2
THRESHOLD = .60


@dataclass(frozen=True)
class SignalBlock:
    data: np.ndarray                 # channels x time, never serialized to Unity
    first: int
    sequence: int
    hz: float
    channels: tuple[str, ...]
    units: tuple[str, ...]
    clock: str
    origin: str
    nature: str
    quality: str = "ok"
    gap: bool = False
    device_ns: int | None = None     # original device time, if actually available

    @property
    def stop(self):
        return self.first + self.data.shape[1]


class SignalConnector(Protocol):
    def blocks(self, size: int) -> Iterator[SignalBlock]: ...


class Live(Protocol):
    """Extension contract only. A site adapter must supply its own device clock."""
    def blocks(self, size: int) -> Iterator[SignalBlock]: ...
    def close(self) -> None: ...


def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def verify_record(path, subject, run):
    match = gdf.FILENAME.fullmatch(path.name)
    if not match or (match[1].lower(), int(match[2]), int(match[3])) != ('imagination', subject, run):
        raise ValueError("wrong MI subject or run")
    sha = digest(path)
    meta = path.parent / 'provenance.json'
    if meta.exists():
        info = json.loads(meta.read_text(encoding='utf-8-sig'))
        matches = [r['sha256'] for r in info['files'] if r['key'] == path.name]
        if (info['session'] != 'MI' or info['subject'] != f'S{subject:02}'
                or matches != [sha]):
            raise ValueError("recording provenance mismatch")
    return sha


class File:
    """Ofner GDF. Keep cues out of blocks. Expose every sample, including bad padding."""
    def __init__(self, path, subject, run):
        self.sha256 = verify_record(path, subject, run)
        with mne.io.read_raw_gdf(path, preload=False, verbose='ERROR') as raw:
            names = raw.ch_names[:len(CHANNELS)]
            if ([n.strip().casefold() for n in names] != [n.casefold() for n in CHANNELS]
                    or raw.info['sfreq'] != FS or raw.first_samp != 0):
                raise ValueError("unexpected montage, sample rate or origin")
            # GDF 2.x variable header, physical dimension code. Code 0 is
            # unspecified even when the MNE EEG default would suggest volts.
            with path.open('rb') as f:
                if not f.read(8).startswith(b'GDF 2.'):
                    raise ValueError("expected Ofner GDF 2.x")
                f.seek(256 + len(raw.ch_names) * (16 + 80 + 6))
                codes = np.frombuffer(f.read(2 * len(names)), dtype='<u2')
            self.units = tuple({0:'GDF:0/unspecified', 512:'1', 4274:'V', 4275:'V'}.get(
                int(c), f'GDF:{c}') for c in codes)
            self.data = raw.get_data(picks=list(range(len(names))))
        self.data.setflags(write=False)

    def blocks(self, size):
        if size <= 0:
            raise ValueError("positive chunk size required")
        seq = 0
        for i in range(0, self.data.shape[1], size):
            part = self.data[:, i:i+size]
            ok = np.isfinite(part).all(axis=0)
            # A corrupt sample must not invalidate the preceding part of a chunk.
            edges = [0, *(np.flatnonzero(ok[1:] != ok[:-1]) + 1).tolist(), len(ok)]
            for a, b in zip(edges, edges[1:]):
                seq += 1
                yield SignalBlock(part[:, a:b], i+a, seq, FS, CHANNELS, self.units,
                                  'gdf_samples', 'historical', 'measured',
                                  'ok' if ok[a] else 'nonfinite', not ok[a])


class Synthetic:
    def __init__(self, samples, seed=42):
        self.samples, self.seed = samples, seed

    def blocks(self, size):
        if size <= 0 or self.samples < 1:
            raise ValueError("bad size")
        rng = np.random.default_rng(self.seed)
        for seq, i in enumerate(range(0, self.samples, size), 1):
            n = min(size, self.samples-i)
            data = rng.normal(size=(n, len(CHANNELS))).T
            yield SignalBlock(data, i, seq, FS, CHANNELS, ('uV',)*len(CHANNELS),
                              'synthetic_samples', 'synthetic', 'preset')


class ReplayStream:
    """1x. Release a block only after its last sample. Never rebase a decision."""
    def __init__(self, source: SignalConnector, now=time.perf_counter_ns, sleep=time.sleep):
        self.source, self.now, self.sleep = source, now, sleep
        self.start_ns = None

    def blocks(self, size):
        self.start_ns = self.now()
        for block in self.source.blocks(size):
            target = self.start_ns + round(block.stop * 1e9 / block.hz)
            while (remaining := target-self.now()) > 0:
                self.sleep(remaining / 1e9)
            yield block


class Decoder:
    """Single run, single source. Ends are exclusive. No cues in async mode."""
    def __init__(self, model, ends=None, hop=FS//4):
        self.model = model
        self.hop = hop
        if hop < 1:
            raise ValueError("invalid hop")
        self.ends = None if ends is None else iter(ends)
        self.next = WINDOW if ends is None else next(self.ends, None)
        if self.next is not None and self.next < WINDOW:
            raise ValueError("incomplete first decision")
        self.end, self.seq, self.identity = 0, 0, None
        self.sos = butter(4, [8.,30.], fs=FS, btype='bandpass', output='sos')
        self.clear()

    def clear(self):
        self.zi = np.zeros((len(self.sos), len(CHANNELS), 2))
        self.history = np.empty((len(CHANNELS), 0))

    def feed(self, block):
        x = block.data
        identity = (block.clock, block.origin, block.nature, block.units)
        if (block.hz != FS or block.channels != CHANNELS or len(block.units) != len(CHANNELS)
                or x.ndim != 2 or x.shape[0] != len(CHANNELS) or not x.shape[1]
                or block.first < self.end or block.sequence <= self.seq
                or self.identity not in (None, identity)):
            raise ValueError("incompatible, overlapping or reordered block")
        self.identity = identity
        if (block.gap or block.quality != 'ok' or block.first != self.end
                or block.sequence != self.seq+1):
            self.clear()
        valid = block.quality == 'ok' and not block.gap
        if valid and not np.isfinite(x).all():
            raise ValueError("unflagged signal corruption")
        self.end, self.seq = block.stop, block.sequence
        pos = block.first
        # Split at every decision, including ones inside a large packet.
        while True:
            boundary = self.end if self.next is None else min(self.next, self.end)
            if valid and boundary > pos:
                # An adapter may supply time-major storage. Use the same
                # channel reduction order as the GDF batch for both layouts.
                part = np.ascontiguousarray(x[:, pos-block.first:boundary-block.first])
                filtered, self.zi = sosfilt(self.sos, part-part.mean(axis=0, keepdims=True),
                                            axis=1, zi=self.zi)
                self.history = np.concatenate((self.history, filtered), axis=1)[:, -WINDOW:]
                pos = boundary
            if boundary != self.next:
                break
            if self.history.shape[1] < WINDOW or boundary < block.first:
                yield boundary, None, None, 'gap'
            else:
                label, score = prior.predict(self.model, self.history[None, :, :])[0]
                if label not in gdf.ACTIONS.values() or not 0 <= score <= 1:
                    raise ValueError("invalid model output")
                yield boundary, label, score, 'ok'
            self.next = boundary + self.hop if self.ends is None else next(self.ends, None)
            if self.next is not None and self.next <= boundary:
                raise ValueError("non-increasing decision times")
