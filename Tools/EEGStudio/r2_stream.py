"""Replay an Ofner MI run with the frozen S02-selected tangent recipe."""
import argparse
import hashlib
import ipaddress
import json
from pathlib import Path
import socket
from concurrent.futures import ThreadPoolExecutor
from threading import Event
import time
import uuid

import mne
import numpy as np
from threadpoolctl import threadpool_limits

import mi_validation as prior
import ofner_gdf as gdf
from signal_connector import Decoder, File, ReplayStream, FS, THRESHOLD

BUILD = 'b05-v1'


def events(path):
    # Privileged evaluation/scheduling sidecar. Never passed into predict().
    with mne.io.read_raw_gdf(path, preload=False, verbose='ERROR') as raw:
        return gdf.cue_events(raw, set(raw.annotations.description))


def fit(root, subject):
    paths = gdf.discover(root, subject, 'MI')
    records, signatures = {}, {}
    for run in prior.TRAIN:
        record = File(paths[run], subject, run)
        if record.sha256 in signatures.values():
            raise ValueError("duplicate training recording")
        signatures[run] = record.sha256
        records[run] = gdf.extract(gdf.EEG, record.data, FS, events(paths[run]), run, {})
        if len(records[run].trials) != 18:
            raise ValueError("incomplete training run")
    model = prior.fit_model('tangent', records, prior.TRAIN)
    _, pipe, whitening = model
    h = hashlib.sha256()
    for a in (whitening, pipe[0].mean_, pipe[0].scale_, pipe[1].coef_, pipe[1].intercept_):
        h.update(np.ascontiguousarray(a, dtype='<f8').tobytes())
    return model, dict(method='tangent', seed=42, threshold=THRESHOLD, train=signatures,
                       training_subject=subject, classes=pipe.classes_.tolist(), weights_sha256=h.hexdigest())


def schedule(path, run):
    """Same privileged hand-trial timing as historical regression. Strip classes."""
    return {s+5*FS//2: f'{run:03}-{i:03}' for i, (s, c) in enumerate(events(path), 1)
            if c in gdf.ACTIONS}


def decisions(record, model, stops, chunk, realtime, stats):
    stream = ReplayStream(record) if realtime else record
    decoder = Decoder(model, stops)
    stats.update(blocks=0, samples=0, invalid_samples=0, interruptions=[], chunk=chunk,
                 speed='1x' if realtime else 'unpaced', origin='historical', nature='measured',
                 first=0, hz=FS, channels=gdf.EEG, units=record.units, clock='gdf_samples',
                 device_ns=None, sha256=record.sha256)
    start = time.perf_counter_ns()
    for block in stream.blocks(chunk):
        received = time.perf_counter_ns()
        if realtime:
            start = stream.start_ns
        stats['blocks'] += 1
        stats['samples'] += block.stop-block.first
        if block.gap or block.quality != 'ok':
            stats['invalid_samples'] += block.stop-block.first
            stats['interruptions'].append([block.first, block.stop, block.quality])
        before = received
        for stop, label, score, quality in decoder.feed(block):
            done = time.perf_counter_ns()
            if realtime and received-start < round(stop * 1e9 / FS):
                raise ValueError("early data release")
            command = label if quality == 'ok' and score >= THRESHOLD else 'REJECT'
            yield dict(sample=stop, prediction=label, score=score, quality=quality, command=command,
                       block_end=block.stop, available_s=stop/FS, arrived_ns=received,
                       computed_ns=done, compute_ms=(done-before)/1e6,
                       release_lag_ms=((received-start)/1e6-stop*1000/FS) if realtime else None)
            before = time.perf_counter_ns()
    stats.update(elapsed_s=(time.perf_counter_ns()-start)/1e9, duration_s=stats['samples']/FS)
    if stops is not None and decoder.next is not None:
        raise ValueError("missing samples at end of recording")


def wire(row, session, trial, seq, mode):
    if row['quality'] != 'ok':
        raise ValueError("bad data cannot become intent")
    return dict(v=1, session=session, trial=trial, device='ofner-gdf', build=BUILD,
                side='right', clock='gdf_samples', sample=row['sample'], hz=FS,
                mono_ns=time.perf_counter_ns(), seq=seq, unit='score01', quality='ok',
                origin='historical', nature='inferred', assist='none', source='PRED',
                mode=mode, command=row['command'], score=row['score'])


def drain(sock, stream, finished):
    # Receiving on the decoder loop would bias RTT by the inter-trial interval.
    while not finished.is_set():
        try:
            data = sock.recv(8192)
        except socket.timeout:
            continue
        received = time.perf_counter_ns()
        ack = json.loads(data)
        print(json.dumps(dict(ack=ack, received_ns=received)), file=stream, flush=True)


def replay(args):
    if args.port and not args.realtime:
        raise ValueError("network replay requires --realtime")
    if args.port and not ipaddress.IPv4Address(args.host).is_loopback and not args.allow_peer:
        raise ValueError("remote Unity requires explicit --allow-peer")
    if args.chunk < 1 or args.chunk > FS or args.subject < 1 or args.run not in (9, 10):
        raise ValueError("expected subject, historical R09/R10 and chunk in [1,512]")
    training = args.train_subject or args.subject
    model, frozen = fit(args.train_root or args.root, training)
    path = gdf.discover(args.root, args.subject, 'MI')[args.run]
    record = File(path, args.subject, args.run)
    if record.sha256 in frozen['train'].values():
        raise ValueError("train/test leak")
    stops = schedule(path, args.run) if args.mode == 'cued' else None
    if stops is not None and len(stops) != 18:
        raise ValueError("incomplete hand trials")
    session = uuid.uuid4().hex
    stats = dict(session=session, subject=args.subject, run=args.run, model=frozen,
                 mode=args.mode, host=args.host if args.port else None, build=BUILD)
    args.out.mkdir(parents=True, exist_ok=False)
    with (args.out/'pred.jsonl').open('x') as pred, (args.out/'acks.jsonl').open('x') as acks, \
            ThreadPoolExecutor(max_workers=1) as workers, socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        finished = Event()
        if args.port:
            sock.connect((args.host,args.port))
            sock.settimeout(.1)
            reader = workers.submit(drain, sock, acks, finished)
        for seq, row in enumerate(decisions(record, model, stops, args.chunk, args.realtime, stats), 1):
            trial = stops[row['sample']] if stops is not None else f'win-{seq}'
            if row['quality'] != 'ok':
                print(json.dumps(dict(**row, session=session, seq=seq, trial=trial, sent=False)),
                      file=pred, flush=True)
                continue
            msg = wire(row, session, trial, seq, args.mode)
            if args.port:
                sock.send(json.dumps(msg, allow_nan=False, separators=(',',':')).encode())
            print(json.dumps({**row, **msg, 'sent':bool(args.port)}, allow_nan=False), file=pred, flush=True)
        if args.port:
            time.sleep(.5)
            finished.set()
            reader.result()
    (args.out/'manifest.json').write_text(json.dumps(stats, indent=2), encoding='utf8')
    print(session, stats['samples'], stats['elapsed_s'], flush=True)


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('root', type=Path)
    p.add_argument('out', type=Path)
    p.add_argument('--subject', type=lambda s:int(s.upper().removeprefix('S')), required=True)
    p.add_argument('--run', type=lambda s:int(s.upper().removeprefix('R')), required=True)
    p.add_argument('--train-root', type=Path)
    p.add_argument('--train-subject', type=int)
    p.add_argument('--mode', choices=['cued','async'], default='cued')
    p.add_argument('--chunk', type=int, default=32)
    p.add_argument('--realtime', action='store_true', help='1x source clock')
    p.add_argument('--port', type=int, help='Unity PRED UDP receiver, disabled by default')
    p.add_argument('--host', default='127.0.0.1')
    p.add_argument('--allow-peer', action='store_true')
    with threadpool_limits(1), mne.use_log_level('ERROR'):
        replay(p.parse_args())
