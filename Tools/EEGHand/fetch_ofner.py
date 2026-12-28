"""Resume official Ofner archives (default S02) without changing any existing sequential downloads.

Example (from Game04):
    python Tools/EEGHand/fetch_ofner.py --out ../EEG-Data --workers 8

Only the public ME / MI data of BNCI 001-2017 is requested. After download
use ofner_verify.py with Zenodo record 834976 to check individual recordings.
"""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
from http.client import HTTPException, HTTPSConnection
from pathlib import Path
import re
import ssl
import threading
import time
from urllib.parse import urlsplit
import zipfile


HOST = "lampz.tugraz.at"
CHUNK = 4 * 1024 * 1024
LOCAL = threading.local()


def connection(proxy):
    if getattr(LOCAL, "conn", None) is None:
        if proxy:
            conn = HTTPSConnection(proxy.hostname, proxy.port, timeout=45)
            conn.set_tunnel(HOST, 443)
        else:
            conn = HTTPSConnection(HOST, timeout=45)
        LOCAL.conn = conn
    return LOCAL.conn


def request(session, proxy, start, end, expected=None, subject=2):
    """Fail closed on full-body responses, stale entities or truncated ranges."""
    for attempt in range(6):
        conn = connection(proxy)
        try:
            # The server can close idle tunnels before another range arrives.
            headers = {"Range": f"bytes={start}-{end}", "Accept-Encoding": "identity",
                       "Connection": "close"}
            if expected:
                headers["If-Range"] = expected[1]
            conn.request("GET", f"/~bci/database/001-2017/S{subject:02d}_{session}.zip", headers=headers)
            with conn.getresponse() as response:
                cr = response.getheader("Content-Range", "")
                match = re.fullmatch(rf"bytes {start}-{end}/(\d+)", cr)
                etag = response.getheader("ETag", "")
                if response.status in (408, 429, 500, 502, 503, 504):
                    raise OSError(f"HTTP {response.status}")
                if (response.status != 206 or not match or not etag or etag.startswith("W/")
                        or response.getheader("Content-Length") != str(end - start + 1)):
                    raise ValueError(f"{session}: invalid HTTP {response.status} range {cr!r}")
                entity = int(match[1]), etag
                if end >= entity[0] or (expected and entity != expected):
                    raise ValueError(f"{session}: archive changed, restart to resume new version")
                block = response.read()
                if len(block) != end - start + 1:
                    raise OSError("truncated range")
                return entity, block
        except ssl.SSLCertVerificationError:
            raise
        except (OSError, HTTPException) as exc:
            conn.close()
            LOCAL.conn = None
            if attempt == 5:
                raise
            print(f"{session} {start}-{end}: {exc}, retry {attempt + 1}", flush=True)
            time.sleep(2 ** attempt)


def download(session, out, proxy, workers, subject=2):
    final = out / f"S{subject:02d}_{session}.chunked.zip"
    entity, head = request(session, proxy, 0, 63, subject=subject)
    total, etag = entity
    if not head.startswith(b"PK\x03\x04"):
        raise ValueError(f"{session}: expected ZIP header")
    if final.exists():
        if final.stat().st_size != total:
            raise ValueError(f"{final}: existing archive has wrong size, choose another output")
        with zipfile.ZipFile(final) as archive:
            if archive.testzip() is not None:
                raise ValueError(f"{final}: existing ZIP failed CRC validation")
        print(f"{session}: already complete {final}", flush=True)
        return
    # Legacy Graz_ME.zip and Graz_MI.zip are partial S02 downloads only.
    prefix = out / (f"Graz_{session}.zip" if subject == 2 else f"S{subject:02d}_{session}.zip")
    try:
        with prefix.open("rb") as existing:
            use_prefix = existing.read(len(head)) == head
            prefix_size = existing.seek(0, 2)
    except OSError:
        use_prefix = False
    version = hashlib.sha256(f"{total}/{etag}/{CHUNK}".encode()).hexdigest()[:16]
    parts = out / f"S{subject:02d}_{session}.parts-{version}"
    parts.mkdir(parents=True, exist_ok=True)
    starts = list(range(0, total, CHUNK))
    print(f"{session}: {total} bytes, ETag {etag}, {len(starts)} chunks, "
          f"{workers} workers, use existing prefix={use_prefix}", flush=True)

    def piece(start):
        end = min(start + CHUNK, total) - 1
        length = end - start + 1
        target = parts / f"{start:010}.part"
        if target.exists() and target.stat().st_size == length:
            return "cached"
        block = None
        if use_prefix:
            try:
                with prefix.open("rb") as existing:
                    if existing.seek(0, 2) > end:
                        existing.seek(start)
                        block = existing.read(length)
            except OSError:
                block = None
        if block is not None and len(block) == length:
            source = "prefix"
        else:
            _, block = request(session, proxy, start, end, entity, subject=subject)
            source = "network"
        temp = target.with_suffix(".tmp")
        temp.write_bytes(block)
        temp.replace(target)
        return source

    # Snapshot complete prefix blocks before a separate download can restart.
    if use_prefix:
        for start in starts:
            if start + CHUNK > prefix_size:
                break
            piece(start)
    # Fetch the tail first while an existing sequential download fills the front.
    counts = {"network": 0, "cached": 0, "prefix": 0}
    with ThreadPoolExecutor(max_workers=workers) as pool:
        for n, source in enumerate(pool.map(piece, reversed(starts)), 1):
            counts[source] += 1
            if n % 5 == 0 or n == len(starts):
                print(f"{session}: {n}/{len(starts)} {counts}", flush=True)

    stage = final.with_suffix(".assembling")
    sha = hashlib.sha256()
    with stage.open("wb") as stream:
        for start in starts:
            payload = (parts / f"{start:010}.part").read_bytes()
            if len(payload) != min(CHUNK, total - start):
                raise ValueError(f"{session}: invalid cached block {start}")
            sha.update(payload)
            stream.write(payload)
    with zipfile.ZipFile(stage) as archive:
        bad = archive.testzip()
        if bad is not None:
            raise ValueError(f"{session}: ZIP CRC failure in {bad}, check {parts}")
    stage.rename(final)
    print(f"{session}: completed {final} SHA256 {sha.hexdigest()}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--proxy", help="Optional HTTP CONNECT proxy, e.g. http://127.0.0.1:7897")
    parser.add_argument("--subject", type=int, choices=range(1, 16), default=2, help="Ofner subject, default 2")
    parser.add_argument("--session", choices=["ME", "MI", "both"], default="both")
    parser.add_argument("--workers", type=int, choices=range(1, 9), default=6)
    args = parser.parse_args()
    proxy = urlsplit(args.proxy) if args.proxy else None
    if proxy and (proxy.scheme != "http" or not proxy.hostname or not proxy.port or proxy.username):
        parser.error("Use an HTTP proxy URL with host and port")
    args.out.mkdir(parents=True, exist_ok=True)
    sessions = ("ME", "MI") if args.session == "both" else (args.session,)
    for session in sessions:
        download(session, args.out, proxy, args.workers, args.subject)


if __name__ == "__main__":
    main()
