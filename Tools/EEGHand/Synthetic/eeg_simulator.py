#!/usr/bin/env python3
"""Synthetic EEG source for transport, replay, and Unity integration tests.

The generated signal is intentionally synthetic.  Event truth is written to a
separate file and is never included in raw UDP packets.
"""

from __future__ import annotations

import argparse
import csv
import hashlib
import json
import math
import socket
import time
import uuid
from dataclasses import asdict, dataclass
from pathlib import Path

import numpy as np


SCHEMA = "neuralife.synthetic-eeg/1.0.0"
CHANNELS_32 = (
    "Fp1", "Fp2", "F7", "F3", "Fz", "F4", "F8", "FC5", "FC1", "FC2",
    "FC6", "T7", "C3", "Cz", "C4", "T8", "CP5", "CP1", "CP2", "CP6",
    "P7", "P3", "Pz", "P4", "P8", "PO9", "O1", "Oz", "O2", "PO10",
    "AFz", "CPz",
)
STATES = ("REST", "OPEN", "CLOSE")


@dataclass(frozen=True)
class Event:
    event_id: str
    state: str
    onset_s: float
    duration_s: float


def _sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as handle:
        for block in iter(lambda: handle.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def _schedule(duration_s: float, rest_s: float, action_s: float) -> list[Event]:
    if duration_s < rest_s + action_s:
        raise ValueError("duration must contain at least one rest/action pair")
    events: list[Event] = []
    cursor = 0.0
    index = 0
    while cursor < duration_s - 1e-9:
        state = "REST" if index % 2 == 0 else ("OPEN" if (index // 2) % 2 == 0 else "CLOSE")
        requested = rest_s if state == "REST" else action_s
        length = min(requested, duration_s - cursor)
        events.append(Event(f"E{index + 1:04d}", state, round(cursor, 9), round(length, 9)))
        cursor += length
        index += 1
    return events


def _state_vector(events: list[Event], sample_rate_hz: int, samples: int) -> np.ndarray:
    state = np.zeros(samples, dtype=np.int8)
    lookup = {name: value for value, name in enumerate(STATES)}
    for event in events:
        begin = int(round(event.onset_s * sample_rate_hz))
        end = min(samples, int(round((event.onset_s + event.duration_s) * sample_rate_hz)))
        state[begin:end] = lookup[event.state]
    return state


def _ar_noise(rng: np.random.Generator, samples: int, channels: int, rho: float = 0.96) -> np.ndarray:
    white = rng.normal(0.0, 1.0, (samples, channels))
    colored = np.empty_like(white)
    colored[0] = white[0]
    scale = math.sqrt(1.0 - rho * rho)
    for index in range(1, samples):
        colored[index] = rho * colored[index - 1] + scale * white[index]
    return colored


def _topography(names: tuple[str, ...], centre: str, spread: dict[str, float]) -> np.ndarray:
    values = np.full(len(names), 0.04, dtype=np.float64)
    for name, value in spread.items():
        values[names.index(name)] = value
    values[names.index(centre)] = 1.0
    return values


def synthesize(
    duration_s: float,
    sample_rate_hz: int,
    seed: int,
    noise_uv: float,
    line_hz: float,
    blink_rate_per_min: float,
    dropout_probability: float,
    rest_s: float,
    action_s: float,
    *, mu_hz=10., mu_uv=9., snr_db=None, fault=None,
) -> tuple[np.ndarray, np.ndarray, list[Event], dict]:
    if not np.isfinite([duration_s,mu_hz,mu_uv,line_hz,noise_uv,blink_rate_per_min,rest_s,action_s]).all():
        raise ValueError("nonfinite configuration")
    if (min(rest_s,action_s,duration_s,mu_hz,mu_uv)<=0 or min(noise_uv,line_hz,blink_rate_per_min)<0
            or max(mu_hz,line_hz)>=sample_rate_hz/2 or fault not in (None,"motion","flat","disconnect","clench","cable")):
        raise ValueError("invalid amplitude, frequency, timing or fault")
    if snr_db is not None and not -60<=snr_db<=60:
        raise ValueError("invalid SNR")
    if sample_rate_hz < 100:
        raise ValueError("sample rate must be at least 100 Hz")
    if not 0 <= dropout_probability <= 1:
        raise ValueError("dropout probability must be in [0, 1]")
    samples = int(round(duration_s * sample_rate_hz))
    rng = np.random.default_rng(seed)
    events = _schedule(duration_s, rest_s, action_s)
    state = _state_vector(events, sample_rate_hz, samples)
    t = np.arange(samples, dtype=np.float64) / sample_rate_hz

    noise = _ar_noise(rng, samples, len(CHANNELS_32))
    signal = np.zeros_like(noise)
    c3 = _topography(CHANNELS_32, "C3", {"FC1": 0.68, "CP1": 0.72, "Cz": 0.45, "FC5": 0.25, "CP5": 0.28})
    c4 = _topography(CHANNELS_32, "C4", {"FC2": 0.68, "CP2": 0.72, "Cz": 0.45, "FC6": 0.25, "CP6": 0.28})
    occipital = _topography(CHANNELS_32, "Oz", {"O1": 0.85, "O2": 0.85, "Pz": 0.35, "P3": 0.25, "P4": 0.25})

    # Baseline rhythms in microvolts.  Right-hand OPEN/CLOSE states produce
    # different synthetic left-motor ERD and low-frequency movement potentials.
    active = (state != 0).astype(np.float64)
    close = (state == STATES.index("CLOSE")).astype(np.float64)
    open_ = (state == STATES.index("OPEN")).astype(np.float64)
    mu_gain = 1.0 - 0.58 * active - 0.12 * close
    beta_gain = 1.0 - 0.38 * active - 0.10 * open_
    signal += (mu_uv * mu_gain * np.sin(2 * np.pi * mu_hz * t))[:, None] * c3[None, :]
    signal += (4.5 * beta_gain * np.sin(2 * np.pi * 20.0 * t + 0.3))[:, None] * c3[None, :]
    signal += (4.0 * np.sin(2 * np.pi * 11.0 * t + 1.1))[:, None] * c4[None, :]
    signal += (7.0 * np.sin(2 * np.pi * 10.5 * t + 0.5))[:, None] * occipital[None, :]
    signal += ((-4.0 * close + 2.5 * open_) * np.sin(2 * np.pi * 0.8 * t))[:, None] * c3[None, :]
    # Specify SNR against the clean neural component before line and artifact injection.
    if snr_db is not None:
        noise_uv = np.linalg.norm(signal) / max(np.linalg.norm(noise),1e-12) * 10**(-snr_db/20)
    signal += noise * noise_uv
    line_phase = rng.uniform(0, 2 * np.pi, len(CHANNELS_32))
    signal += 1.2 * np.sin(2 * np.pi * line_hz * t[:, None] + line_phase[None, :])
    signal += (0.35 * np.sin(2 * np.pi * 0.08 * t))[:, None]

    # Reproducible ocular and muscle artifacts make transport tests less idealized.
    blink_count = rng.poisson(blink_rate_per_min * duration_s / 60.0)
    blink_centres = rng.uniform(0.5, max(0.51, duration_s - 0.5), blink_count)
    frontal = np.array([1.0 if name.startswith("Fp") else 0.5 if name in {"AFz", "Fz", "F3", "F4"} else 0.03 for name in CHANNELS_32])
    for centre in blink_centres:
        pulse = 90.0 * np.exp(-0.5 * ((t - centre) / 0.09) ** 2)
        signal += pulse[:, None] * frontal[None, :]
    emg = rng.normal(0, 1, samples) * active * 2.5
    temporal = np.array([1.0 if name in {"T7", "T8", "F7", "F8"} else 0.03 for name in CHANNELS_32])
    signal += emg[:, None] * temporal[None, :]

    valid = np.ones(samples, dtype=np.bool_)
    dropout_count = 0
    chunk_samples = max(1, sample_rate_hz // 10)
    for begin in range(0, samples, chunk_samples):
        if rng.random() < dropout_probability:
            end = min(samples, begin + chunk_samples)
            valid[begin:end] = False
            signal[begin:end] = np.nan
            dropout_count += 1

    window = (t>=duration_s*.5) & (t<duration_s*.5+1)
    if fault=="flat":
        signal[window,CHANNELS_32.index("C3")] = 0.
    elif fault=="motion":
        signal[window] += (220*np.sin(2*np.pi*2*t[window]))[:,None]*frontal
    elif fault=="disconnect":
        valid[t>=duration_s*.5]=False
        signal[~valid]=np.nan
    elif fault=="clench":
        signal[window] += rng.normal(0,70,(window.sum(),1))*temporal
    elif fault=="cable":
        signal[window,CHANNELS_32.index("C4")] += 300.
    quality = {
        "fault":fault, "mu_hz":mu_hz, "mu_uv":mu_uv, "clean_snr_db":snr_db,
        "applied_noise_scale":float(noise_uv),
        "blink_count": int(blink_count),
        "dropout_chunks": dropout_count,
        "valid_sample_fraction": float(valid.mean()),
        "units": "microvolts",
    }
    return signal.astype(np.float32), valid, events, quality


def write_dataset(args: argparse.Namespace) -> Path:
    output = Path(args.out).resolve()
    output.mkdir(parents=True, exist_ok=True)
    signal, valid, events, quality = synthesize(
        args.duration, args.sample_rate, args.seed, args.noise_uv, args.line_hz,
        args.blink_rate, args.dropout_probability, args.rest_seconds, args.action_seconds,
        mu_hz=getattr(args,"mu_hz",10.),mu_uv=getattr(args,"mu_uv",9.),
        snr_db=getattr(args,"snr_db",None),fault=getattr(args,"fault",None),
    )
    channels=getattr(args,"channels",None)
    names=channels.split(",") if channels else list(CHANNELS_32)
    if len(names)!=len(set(names)) or not set(names)<=set(CHANNELS_32):
        raise ValueError("invalid or duplicate EEG channel")
    signal=signal[:,[CHANNELS_32.index(c) for c in names]]
    session_id = args.session or f"synthetic-{uuid.uuid4().hex[:12]}"
    npz_path = output / "signal.npz"
    np.savez_compressed(
        npz_path,
        signal_uv=signal,
        valid=valid,
        sample_rate_hz=np.int32(args.sample_rate),
        channels=np.asarray(names),
        session_id=np.asarray(session_id),
    )
    with (output / "events.jsonl").open("w", encoding="utf-8", newline="\n") as handle:
        for event in events:
            handle.write(json.dumps({"schema": SCHEMA, **asdict(event), "source": "synthetic_truth"}, ensure_ascii=False) + "\n")
    with (output / "oracle_predictions.jsonl").open("w", encoding="utf-8", newline="\n") as handle:
        intent = {"REST": "rest", "OPEN": "left", "CLOSE": "right"}
        for event in events:
            handle.write(json.dumps({
                "version": 1,
                "time": event.onset_s,
                "duration": event.duration_s,
                "intent": intent[event.state],
                "confidence": 1.0,
                "source": "prediction",
                "subject": "SYNTHETIC_DO_NOT_SCORE",
                "run": session_id,
            }, separators=(",", ":")) + "\n")
    if args.csv:
        with (output / "signal.csv").open("w", encoding="utf-8", newline="") as handle:
            writer = csv.writer(handle)
            writer.writerow(("time_s", "valid", *names))
            for index, row in enumerate(signal):
                writer.writerow((f"{index / args.sample_rate:.9f}", int(valid[index]), *["" if not np.isfinite(x) else f"{float(x):.6f}" for x in row]))
    metadata = {
        "schema": SCHEMA,
        "session_id": session_id,
        "synthetic": True,
        "clinical_use": False,
        "algorithm_evidence": False,
        "description": "Synthetic transport and replay fixture. Not a physiological recording.",
        "sample_rate_hz": args.sample_rate,
        "channel_names": names,
        "sample_count": int(signal.shape[0]),
        "duration_s": args.duration,
        "seed": args.seed,
        "states": list(STATES),
        "parameters": {
            "noise_uv": args.noise_uv,
            "line_hz": args.line_hz,
            "blink_rate_per_min": args.blink_rate,
            "dropout_probability_per_chunk": args.dropout_probability,
            "rest_seconds": args.rest_seconds,
            "action_seconds": args.action_seconds,
        },
        "quality": quality,
        "files": {
            "signal_npz": "signal.npz",
            "event_truth": "events.jsonl",
            "unity_oracle_fixture": "oracle_predictions.jsonl",
        },
    }
    if args.csv:
        metadata["files"]["signal_csv"] = "signal.csv"
    (output / "metadata.json").write_text(json.dumps(metadata, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    metadata["sha256"] = {name: _sha256(output / name) for name in metadata["files"].values()}
    (output / "metadata.json").write_text(json.dumps(metadata, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return output


def _packet(session_id: str, sequence: int, first_sample: int, sample_rate: int, channels: list[str], values: np.ndarray, valid: np.ndarray) -> dict:
    return {
        "schema": SCHEMA,
        "synthetic": True,
        "session_id": session_id,
        "sequence": sequence,
        "first_sample": first_sample,
        "sample_rate_hz": sample_rate,
        "channel_names": channels,
        "valid": valid.astype(int).tolist(),
        "values_uv": np.nan_to_num(values, nan=0.0).round(5).tolist(),
    }


def stream_dataset(args: argparse.Namespace) -> None:
    source = Path(args.input).resolve()
    with np.load(source, allow_pickle=False) as data:
        signal = data["signal_uv"]
        valid = data["valid"]
        sample_rate = int(data["sample_rate_hz"])
        channels = [str(x) for x in data["channels"]]
        session_id = str(data["session_id"])
    if args.speed<0 or not np.isfinite(args.speed) or (args.chunk_samples is not None and args.chunk_samples<=0):
        raise ValueError("invalid stream speed or packet size")
    chunk = args.chunk_samples or max(1, sample_rate // 10)
    destination = (args.host, args.port)
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    started = time.perf_counter()
    playback_id = uuid.uuid4().hex
    sequence = 0
    try:
        for begin in range(0, len(signal), chunk):
            end = min(len(signal), begin + chunk)
            packet = _packet(session_id, sequence, begin, sample_rate, channels, signal[begin:end], valid[begin:end])
            packet["playback_id"] = playback_id
            payload = json.dumps(packet, separators=(",", ":")).encode("utf-8")
            if len(payload) > 60_000:
                raise ValueError("UDP packet exceeds safe size; reduce --chunk-samples")
            sock.sendto(payload, destination)
            sequence += 1
            if args.speed > 0:
                target = (end / sample_rate) / args.speed
                remaining = target - (time.perf_counter() - started)
                if remaining > 0:
                    time.sleep(remaining)
    finally:
        sock.close()


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(description="Neuralife synthetic EEG source")
    commands = parser.add_subparsers(dest="command", required=True)
    generate = commands.add_parser("generate", help="create a deterministic synthetic session")
    generate.add_argument("--out", required=True)
    generate.add_argument("--session")
    generate.add_argument("--duration", type=float, default=60.0)
    generate.add_argument("--sample-rate", type=int, default=250)
    generate.add_argument("--seed", type=int, default=42)
    generate.add_argument("--mu-hz",type=float,default=10.)
    generate.add_argument("--mu-uv",type=float,default=9.)
    generate.add_argument("--snr-db",type=float,help="Clean full montage SNR, overrides noise scale")
    generate.add_argument("--channels",help="Ordered subset, e.g. C3,C4,Cz")
    generate.add_argument("--fault",choices=("motion","flat","disconnect","clench","cable"))
    generate.add_argument("--noise-uv", type=float, default=3.0)
    generate.add_argument("--line-hz", type=float, choices=(50.0, 60.0), default=50.0)
    generate.add_argument("--blink-rate", type=float, default=12.0)
    generate.add_argument("--dropout-probability", type=float, default=0.005)
    generate.add_argument("--rest-seconds", type=float, default=2.0)
    generate.add_argument("--action-seconds", type=float, default=3.0)
    generate.add_argument("--csv", action="store_true")
    generate.set_defaults(func=lambda value: print(write_dataset(value)))
    stream = commands.add_parser("stream", help="stream signal.npz as raw UDP chunks")
    stream.add_argument("--input", required=True)
    stream.add_argument("--host", default="127.0.0.1")
    stream.add_argument("--port", type=int, default=9001)
    stream.add_argument("--speed", type=float, default=1.0, help="0 sends without real-time pacing")
    stream.add_argument("--chunk-samples", type=int)
    stream.set_defaults(func=stream_dataset)
    return parser


def main() -> None:
    args = build_parser().parse_args()
    args.func(args)


if __name__ == "__main__":
    main()
