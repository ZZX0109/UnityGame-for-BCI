"""Fetch only pinned CMU captures into an external folder. Refuse stale files."""

from concurrent.futures import ThreadPoolExecutor
import hashlib, json, re, sys
from pathlib import Path
from urllib.parse import quote
from urllib.request import urlopen
from trial import ROOT, DOC


def materialize(folder, verify=False):
    root = Path(folder).resolve()
    if root.is_relative_to(ROOT):
        raise ValueError("cache outside the checkout")
    if not verify:
        root.mkdir(parents=True, exist_ok=True)
    jobs = {}
    for name in ("cmu-split.json", "cmu-additional.json"):
        doc = json.loads((DOC / "R61" / name).read_text())
        if doc[
            "repository"
        ] != "sxaxmz/CMU-Dataset-Partially-Labelled" or not re.fullmatch(
            "[0-9a-f]{40}", doc["commit"]
        ):
            raise ValueError("unexpected source")
        for key, v in doc["files"].items():
            if (
                not re.fullmatch(r"[0-9]{2}(?:\.asf|_[0-9]{2}\.amc)", key)
                or key in jobs
                or not v["path"].startswith("Rotations/")
                or ".." in v["path"].split("/")
            ):
                raise ValueError(key)
            url = (
                "https://raw.githubusercontent.com/"
                + doc["repository"]
                + "/"
                + doc["commit"]
                + "/"
                + quote(v["path"])
            )
            jobs[key] = (url, v)

    def fetch(key):
        path = root / key
        url, v = jobs[key]
        if path.is_symlink():
            raise ValueError(key)
        missing = not path.exists()
        if missing and not verify:
            with urlopen(url, timeout=60) as resp:
                body = resp.read(v["size"] + 1)
        else:
            body = path.read_bytes()
        if len(body) != v["size"] or hashlib.sha256(body).hexdigest() != v["sha256"]:
            raise ValueError("size or SHA256 mismatch " + key)
        if missing:
            with path.open("xb") as f:
                f.write(body)
        return len(body)

    with ThreadPoolExecutor(3) as pool:
        sizes = list(pool.map(fetch, jobs))
    print(len(sizes), "verified captures/skeletons", sum(sizes), "bytes")


if __name__ == "__main__":
    if len(sys.argv) != 3 or sys.argv[1] not in ("fetch", "verify"):
        raise SystemExit("fetch_motion.py fetch|verify EXTERNAL_FOLDER")
    materialize(sys.argv[2], sys.argv[1] == "verify")
