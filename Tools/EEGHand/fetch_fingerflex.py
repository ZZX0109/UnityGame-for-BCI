"""Fetch the Stanford fingerflex archive outside the project. No other tasks or software."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
from http.client import HTTPException, HTTPSConnection
from pathlib import Path
import ssl
import time
from urllib.parse import urlsplit
import zipfile

HOST = "stacks.stanford.edu"
RESOURCE = "/file/druid:zk881ps0522/fingerflex.zip"
# Stanford Digital Repository: https://purl.stanford.edu/zk881ps0522.xml
LENGTH = 580522436
MD5 = "8e44fef2a12ef42868b01a031f5b6350"
SHA1 = "83acfe25c27da197db0feaf742d9c5f3f9ee99bf"
SIZE = 4 * 1024 * 1024


def verify(path):
    if path.stat().st_size != LENGTH:
        raise ValueError("Not the expected Stanford archive size")
    for algorithm, expected in (("md5", MD5), ("sha1", SHA1)):
        with path.open("rb") as stream:
            if hashlib.file_digest(stream, algorithm).hexdigest() != expected:
                raise ValueError(f"Archive {algorithm} mismatch")
    with zipfile.ZipFile(path) as z:
        if z.testzip() is not None:
            raise ValueError("Failed CRC check")


def block(start, proxy):
    end = min(LENGTH, start + SIZE) - 1
    for attempt in range(5):
        conn = HTTPSConnection(proxy.hostname, proxy.port, timeout=50) if proxy else HTTPSConnection(HOST, timeout=50)
        try:
            if proxy:
                conn.set_tunnel(HOST, 443)
            conn.request("GET", RESOURCE, headers={"Range": f"bytes={start}-{end}", "Accept-Encoding": "identity"})
            with conn.getresponse() as res:
                if res.status in (408, 429, 500, 502, 503, 504):
                    raise OSError(f"HTTP {res.status}")
                if res.status != 206 or res.getheader("Content-Range") != f"bytes {start}-{end}/{LENGTH}":
                    raise ValueError(f"Unexpected range starting at {start}, status {res.status}")
                data = res.read(end-start+2)
                if len(data) != end-start+1:
                    raise OSError("Incomplete block")
                return data
        except ssl.SSLCertVerificationError:
            raise
        except (HTTPException, OSError):
            if attempt == 4:
                raise
            time.sleep(2**attempt)
        finally:
            conn.close()


def download(out, proxy=None, workers=4):
    if proxy and (proxy.scheme != "http" or not proxy.hostname or not proxy.port or proxy.username):
        raise ValueError("Expected an HTTP CONNECT proxy host and port")
    out.mkdir(parents=True, exist_ok=True)
    archive = out/"fingerflex.zip"
    if archive.exists():
        verify(archive)
        return archive
    parts = out/("blocks-"+SHA1[:10])
    parts.mkdir(exist_ok=True)

    def fetch(start):
        path = parts/f"{start:09}.part"
        if not path.exists() or path.stat().st_size != min(SIZE, LENGTH-start):
            path.write_bytes(block(start, proxy))
        return path

    with ThreadPoolExecutor(max_workers=workers) as pool:
        paths = []
        for path in pool.map(fetch, range(0, LENGTH, SIZE)):
            paths.append(path)
            if len(paths) % 10 == 0:
                print(f"{len(paths) * SIZE / LENGTH:.0%}", flush=True)
    temp = parts/"assembled.partial"
    with temp.open("wb") as stream:
        for path in paths:
            stream.write(path.read_bytes())
    verify(temp)
    if archive.exists():
        raise FileExistsError(archive)
    temp.rename(archive)
    return archive


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--workers", type=int, choices=range(1, 9), default=4)
    parser.add_argument("--proxy")
    args = parser.parse_args()
    print(download(args.out, urlsplit(args.proxy) if args.proxy else None, args.workers))
