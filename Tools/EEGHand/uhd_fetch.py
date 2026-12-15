"""Fetch explicitly selected Lee 2022 S2 scalp EEG recordings from public OSF storage."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
from http.client import HTTPException, HTTPSConnection
from pathlib import Path
import re
import ssl
from tempfile import NamedTemporaryFile
import threading
import time
from urllib.error import HTTPError
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, Request, build_opener, getproxies


# Source: https://api.osf.io/v2/nodes/4dwjt/files/osfstorage/658a346f034461381468f5ff/
# Lee et al., https://doi.org/10.3389/fnins.2022.1009878
# OSF public file ID, original byte count, MD5 and SHA-256 from attributes.extra.hashes.
FILES = {
    1: ("n2wgu", 274737232, "ded87abe1cba9a346c5719796699cbb6",
        "e7004f6393b477e413a5f9f467fb560b60ff0b0ac7a21e8f08fc0f2368f61645"),
    2: ("5z92u", 275401840, "0f7239195863beb1dc51cfb7c48c4880",
        "e1c86620f6ce4c1de609830c14ef7863344b21948096f31ee87f0f8c76b70a1a"),
    3: ("vn64p", 273791920, "4b157cab686836ea2a8bd6492d3526bd",
        "1d8772317c79432707e087945de855d54d04b487bee72f7e65ca990495831b58"),
    4: ("98hzm", 281108800, "ccd614bb44420fae58e4a93ed929422c",
        "80a4a3028c95551a9103e5596a29c13c1dd027c488e066a6f1a7bc56c8a6ba3d"),
    5: ("ue35a", 277300720, "54ae5643543dc96e4ccc35f024101ba1",
        "9f464d502b070d60ae4ec8e4e5eafbe51c7958c41411cee4b80eeb94074944ae"),
    6: ("df6ab", 277579360, "5f37dd211aff99664c6c55380748533e",
        "6ba925c9b5d6b055898682730f7a3897b8797a8637aada234a14d3669bda3f08"),
    7: ("tfs54", 274739296, "155dcb4cc9bcaa3b9392c19460d68581",
        "4018492e7fb9529d488ea866a919761ea0675f1f2c1b44c60d21730a3234a902"),
    8: ("3qebs", 282384352, "edd192be43412d648389c993ca1a429d",
        "f96c697c30059f5cf7f3c642772cb13df0ce30b147f50d42a68550cd264030f8"),
    9: ("2bers", 272215024, "f49e92a0c96b491a15969ff570b6bf4f",
        "d5d2a4f130dd6c49a8d0ac50baf4f6a2bc0349259ac4472cf5f1e7d6cd5dae8e"),
    10: ("2dnmy", 281439040, "1ed3c79ce34ed0160547167ed5866fe1",
         "c552ec1e77450816668fbbf5e1fc709b499d655a31abcfbbc02a58d3b333d642"),
}
# https://osf.io/download/hvdq8/ is the left-hemisphere montage used for right-hand S2.
MONTAGE_NAME = "montage_256_left_hemisphere.mat"
MONTAGE = ("hvdq8", 3563, "774ba87f6f552b24d062aa921686be4a",
           "3a639170e485bb03cd131d68a0b212a5cc0233f2e567cba5d36fa0d6ebe67063")
BLOCK = 4 * 1024 * 1024
CHUNK = 512 * 1024


def runs(spec):
    selected = []
    for part in spec.split(","):
        if not re.fullmatch(r"(?:[1-9]|10)(?:-(?:[1-9]|10))?", part):
            raise ValueError("Select runs 1..10, e.g. 1-6,7,8")
        a, _, b = part.partition("-")
        if b and int(b) < int(a):
            raise ValueError("Reversed interval")
        selected.extend(range(int(a), int(b or a)+1))
    if len(set(selected)) != len(selected):
        raise ValueError("Repeated run")
    return selected


def verify(path, run):
    _, size, md5, sha256 = MONTAGE if run is None else FILES[run]
    if path.is_symlink() or not path.is_file() or path.stat().st_size != size:
        raise ValueError(f"{path}: unexpected file or length")
    a, b = hashlib.md5(), hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024**2), b""):
            a.update(chunk)
            b.update(chunk)
    if (a.hexdigest(), b.hexdigest()) != (md5, sha256):
        raise ValueError(f"{path}: OSF checksum mismatch")
    return b.hexdigest()


class Redirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        endpoint = urlsplit(newurl)
        host = endpoint.hostname or ""
        if (endpoint.scheme != "https" or endpoint.username is not None or endpoint.port not in (None, 443)
                or not (host == "osf.io" or host.endswith((".osf.io", ".oraclecloud.com")))):
            raise ValueError("Unexpected OSF storage redirect")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def read_range(response, start, end, total):
    length = end - start + 1
    whole = response.status == 200 and start == 0 and length == total and "Content-Range" not in response.headers
    exact = response.status == 206 and response.headers.get("Content-Range") == f"bytes {start}-{end}/{total}"
    if (not (whole or exact)
            or response.headers.get("Content-Length") != str(length)
            or response.headers.get("Content-Encoding", "identity") != "identity"):
        raise ValueError(f"Bad OSF byte range starting at {start}")
    data = response.read(length+1)
    if len(data) != length:
        raise OSError("Truncated OSF response")
    return data


class Source:
    """Keep short-lived OSF redirects in memory only and renew after expiry."""
    def __init__(self, run):
        key, self.total, _, _ = MONTAGE if run is None else FILES[run]
        self.url = f"https://osf.io/download/{key}/"
        self.cached = None
        self.lock = threading.Lock()
        self.local = threading.local()
        self.proxy = urlsplit(getproxies().get("https", ""))

    def open(self, url, start, end):
        headers = {"Range": f"bytes={start}-{end}", "Accept-Encoding": "identity"}
        target = urlsplit(url)
        if not target.hostname.endswith(".oraclecloud.com") or (
                self.proxy.hostname and (self.proxy.scheme != "http" or self.proxy.username)):
            with build_opener(Redirect).open(Request(url, headers=headers), timeout=25) as response:
                return read_range(response, start, end, self.total), response.geturl()
        # Reuse a worker's TLS connection across adjacent byte ranges, preserving the system proxy.
        conn = getattr(self.local, "conn", None)
        if conn is None or self.local.host != target.hostname:
            if conn is not None:
                conn.close()
            if self.proxy.hostname:
                conn = HTTPSConnection(self.proxy.hostname, self.proxy.port or 80, timeout=25)
                conn.set_tunnel(target.hostname, 443)
            else:
                conn = HTTPSConnection(target.hostname, timeout=25)
            self.local.conn, self.local.host = conn, target.hostname
        try:
            conn.request("GET", target.path + ("?" + target.query if target.query else ""), headers=headers)
            with conn.getresponse() as response:
                if response.status >= 400:
                    raise HTTPError(self.url, response.status, "Storage error", {}, None)
                return read_range(response, start, end, self.total), url
        except (OSError, HTTPException, ValueError):
            conn.close()
            self.local.conn = None
            raise

    def fetch(self, start):
        stop = min(start + BLOCK, self.total)
        return b"".join(self.chunk(pos, min(pos+CHUNK, stop)-1) for pos in range(start, stop, CHUNK))

    def chunk(self, start, end):
        for attempt in range(15):
            current = self.cached
            try:
                if not current:
                    with self.lock:
                        current = self.cached
                        if not current:
                            chunk, self.cached = self.open(self.url, start, end)
                            return chunk
                return self.open(current, start, end)[0]
            except ssl.SSLCertVerificationError:
                raise
            except HTTPError as exc:
                exc.close()
                problem = f"HTTP {exc.code}"
                if exc.code in (401, 403) and current:
                    with self.lock:
                        if self.cached == current:
                            self.cached = None
                elif exc.code not in (408, 429, 500, 502, 503, 504):
                    raise OSError(f"OSF HTTP {exc.code}") from None
            except (OSError, HTTPException) as exc:
                reason = getattr(exc, "reason", None)
                problem = type(reason if isinstance(reason, Exception) else exc).__name__
            if attempt in (1, 5, 10, 14):
                print(f"Block {start}, attempt {attempt+1}: {problem}", flush=True)
            if attempt < 14:
                time.sleep(min(10, 2**attempt))
        raise OSError(f"Failed OSF block starting at {start}")


def fetch_run(out, run, workers=6):
    if type(run) is not int or run not in FILES or not 1 <= workers <= 16:
        raise ValueError("Expected S2 run 1..10 and 1..16 workers")
    return _fetch(out, run, workers)


def fetch_montage(out):
    return _fetch(out, None, 1)


def _fetch(out, run, workers):
    out.mkdir(parents=True, exist_ok=True)
    path = out / (MONTAGE_NAME if run is None else f"S2_run{run}.mat")
    if path.exists() or path.is_symlink():
        verify(path, run)
        return path
    _, size, _, digest = MONTAGE if run is None else FILES[run]
    tag = "montage" if run is None else f"r{run}"
    parts = out / f".{tag}-{digest[:16]}"
    if parts.is_symlink():
        raise ValueError("Unexpected link at block directory")
    parts.mkdir(exist_ok=True)
    source = Source(run)
    starts = list(range(0, size, BLOCK))

    def fetch(start):
        target = parts / f"{start:09}.part"
        if target.is_symlink():
            raise ValueError("Refusing linked block")
        if target.is_file() and target.stat().st_size == min(BLOCK, size-start):
            return target
        block = source.fetch(start)
        with NamedTemporaryFile(dir=parts, delete=False) as tmp:
            tmp.write(block)
        Path(tmp.name).replace(target)
        return target

    print(f"{path.name}: {size:,} bytes", flush=True)
    with ThreadPoolExecutor(max_workers=workers) as pool:
        blocks = []
        for block in pool.map(fetch, starts):
            blocks.append(block)
            if len(blocks) % 8 == 0:
                print(f"{path.name}: {len(blocks)}/{len(starts)}", flush=True)
    with NamedTemporaryFile(dir=parts, delete=False) as stream:
        temp = Path(stream.name)
        for block in blocks:
            stream.write(block.read_bytes())
    try:
        verify(temp, run)
        if path.exists() or path.is_symlink():
            raise FileExistsError(path)
        temp.rename(path)
    finally:
        temp.unlink(missing_ok=True)
    for block in blocks:
        block.unlink()
    return path


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--runs", type=runs, default=[], help="explicit run list, e.g. 1-6 or 7,8")
    parser.add_argument("--montage", action="store_true", help="include the S2 left-hemisphere montage")
    parser.add_argument("--workers", type=int, choices=range(1, 17), default=6)
    args = parser.parse_args(argv)
    if not (args.montage or args.runs):
        parser.error("Specify --runs or --montage")
    try:
        if args.montage:
            print("Verified", fetch_montage(args.out), MONTAGE[3], flush=True)
        for run in args.runs:
            path = fetch_run(args.out, run, args.workers)
            print("Verified", path, FILES[run][3], flush=True)
    except (ValueError, OSError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
