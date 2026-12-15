"""Fetch selected ME recordings from Graz by ZIP member and verify Zenodo MD5."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
from http.client import HTTPException
import io
import json
from pathlib import Path
import re
import ssl
import struct
import sys
from tempfile import TemporaryDirectory
import time
from urllib.parse import urlsplit
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parent))
from fetch_ofner import connection, LOCAL
from ofner_verify import archive_members, copy_checked


INITIAL = (1, 3, 4)
CANDIDATES = INITIAL + (5, 6, 7, 8, 9)
DOI = "10.5281/zenodo.834976"
MAX_BYTES = 3_600_000_000
STAGES = {"pilot": (1,), "screen": (1, 2), "train": (3, 4, 5, 6), "val": (7, 8), "test": (9, 10)}
CHUNK = 2 * 1024 * 1024


def manifest(metadata, subject):
    record = json.loads(metadata.read_text(encoding="utf-8-sig"))
    if subject not in CANDIDATES or record["doi"] != DOI:
        raise ValueError("Expected Ofner 2017 and a predeclared candidate")
    expected = {f"motorexecution_subject{subject}_run{n}.gdf": n for n in range(1, 11)}
    rows = {}
    for row in record["files"]:
        if row["key"] not in expected:
            continue
        n = expected[row["key"]]
        if (n in rows or type(row["size"]) is not int or not 0 < row["size"] < 128*1024**2
                or not re.fullmatch("md5:[a-f0-9]{32}", row["checksum"])):
            raise ValueError("Invalid Zenodo metadata")
        rows[n] = row
    if len(rows) != 10:
        raise ValueError("Incomplete recording manifest")
    return rows


def verify(path, row):
    if path.is_symlink() or path.name != row["key"] or path.stat().st_size != row["size"]:
        raise ValueError(f"Unexpected file: {path}")
    with path.open("rb") as stream:
        digest = hashlib.file_digest(stream, "md5").hexdigest()
    if f"md5:{digest}" != row["checksum"]:
        raise ValueError(f"Bad Zenodo checksum for {path}")


def request(subject, proxy, start, end, expected=None):
    for attempt in range(6):
        conn = connection(proxy)
        try:
            headers = {"Range": f"bytes={start}-{end}", "Accept-Encoding": "identity",
                       "Connection": "close"}
            if expected:
                headers["If-Range"] = expected[1]
            conn.request("GET", f"/~bci/database/001-2017/S{subject:02}_ME.zip", headers=headers)
            with conn.getresponse() as r:
                m = re.fullmatch(rf"bytes {start}-{end}/(\d+)", r.getheader("Content-Range", ""))
                tag = r.getheader("ETag", "")
                if r.status in (408, 429, 500, 502, 503, 504):
                    raise OSError(f"HTTP {r.status}")
                if (r.status != 206 or not m or not tag or tag.startswith("W/")
                        or r.getheader("Content-Length") != str(end-start+1)):
                    raise ValueError(f"Bad range response, HTTP {r.status}")
                entity = int(m[1]), tag
                if end >= entity[0] or (expected and entity != expected):
                    raise ValueError("Unexpected archive size or version")
                data = r.read()
                if len(data) != end-start+1:
                    raise OSError("Truncated response")
                return entity, data
        except ssl.SSLCertVerificationError:
            raise
        except (OSError, HTTPException) as exc:
            if attempt == 5:
                raise
            print(f"Retry {start}-{end}: {exc}", flush=True)
            time.sleep(2**attempt)
        finally:
            conn.close()
            LOCAL.conn = None


class PartialZip(io.RawIOBase):
    """Address only the central directory and the explicitly requested member."""
    def __init__(self, size, directory):
        self.size = size
        self.directory = directory
        self.offset = self.pos = 0
        self.part = b""

    def seekable(self):
        return True

    def seek(self, offset, whence=0):
        self.pos = (0, self.pos, self.size)[whence] + offset
        return self.pos

    def tell(self):
        return self.pos

    def read(self, size=-1):
        end = self.size if size < 0 else min(self.size, self.pos+size)
        start = self.size - len(self.directory)
        if self.pos >= start:
            data = self.directory[self.pos-start:end-start]
        elif self.offset <= self.pos and end <= self.offset + len(self.part):
            data = self.part[self.pos-self.offset:end-self.offset]
        else:
            raise ValueError("Refusing access outside requested ZIP member")
        self.pos += len(data)
        return data


def fetch(data, metadata, subject, stage, proxy=None, workers=8):
    rows = manifest(metadata, subject)
    data.mkdir(parents=True, exist_ok=True)
    need = []
    for n in STAGES[stage]:
        path = data / rows[n]["key"]
        if path.exists():
            verify(path, rows[n])
        else:
            need.append(n)
    if not need:
        return
    usage = sum(p.stat().st_size for p in data.rglob("*") if p.is_file())
    if usage + sum(rows[n]["size"] for n in need) > MAX_BYTES:
        raise ValueError("Cohort storage budget exceeded")
    (size, tag), head = request(subject, proxy, 0, 3)
    if head != b"PK\x03\x04" or not 22 < size < 600_000_000:
        raise ValueError("Unexpected ME archive")
    get = lambda start, end: request(subject, proxy, start, end, (size, tag))[1]
    tail = get(size-22, size-1)
    signature, _, _, _, _, count, start, comment = struct.unpack("<4s4H2IH", tail)
    if signature != b"PK\x05\x06" or comment or start+count+22 != size or count > 65536:
        raise ValueError("Unsupported ZIP directory")
    # zipfile probes for a ZIP64 locator 20 bytes before the end record.
    src = PartialZip(size, get(start, size-23) + tail)
    with zipfile.ZipFile(src) as archive, ThreadPoolExecutor(max_workers=workers) as pool:
        members = archive_members(archive, {r["key"]: r for r in rows.values()})
        offsets = sorted([m.header_offset for m in archive.infolist()] + [start])
        for n in need:
            row = rows[n]
            name = row["key"]
            info = members[name]
            src.offset = info.header_offset
            stop = offsets[offsets.index(src.offset)+1]
            if not 0 <= src.offset < stop <= start or stop-src.offset > 128*1024**2:
                raise ValueError("Invalid ZIP member offset")
            print(f"{name} fetching [{src.offset}, {stop}) {tag}", flush=True)
            pieces = range(src.offset, stop, CHUNK)
            blocks = []
            for i, block in enumerate(pool.map(lambda p: get(p, min(stop, p+CHUNK)-1), pieces), 1):
                blocks.append(block)
                if i % 4 == 0:
                    print(f"{name} {i}/{len(pieces)}", flush=True)
            src.part = b"".join(blocks)
            with TemporaryDirectory(dir=data) as tmp:
                target = Path(tmp) / name
                with archive.open(info) as stream:
                    digest = copy_checked(stream, target, row)
                target.rename(data / name)
            print(f"{name} verified {row['checksum']} sha256:{digest['sha256']}", flush=True)
            src.part = b""


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", type=Path, default=Path("../EEG-Data/GloveCohort"))
    parser.add_argument("--metadata", type=Path, default=Path("../EEG-Data/metadata.json"))
    parser.add_argument("--out", type=Path, default=Path("../EEG-Evidence/M3b/GloveCohort"))
    parser.add_argument("--subject", type=int, choices=CANDIDATES, required=True)
    parser.add_argument("--stage", choices=STAGES, required=True)
    parser.add_argument("--proxy")
    args = parser.parse_args()
    proxy = urlsplit(args.proxy) if args.proxy else None
    if proxy and (proxy.scheme != "http" or not proxy.hostname or not proxy.port or proxy.username):
        parser.error("Expected an HTTP CONNECT proxy")
    from glove_cohort import previous
    history = previous(args.out, args.subject, args.stage)
    if args.stage == "test":
        lock = json.loads((args.out / "selection.json").read_text(encoding="utf-8"))
        if lock != dict(subject=f"S{args.subject:02}", frozen=history):
            raise ValueError("Test download requires matching frozen validation")
    fetch(args.data, args.metadata, args.subject, args.stage, proxy)


if __name__ == "__main__":
    main()
