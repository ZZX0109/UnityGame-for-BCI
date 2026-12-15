"""Offline synthetic checks for the bounded public OSF S2 fetcher."""
import hashlib
from io import BytesIO
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch
from urllib.error import HTTPError

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import uhd_fetch as fetch


PAYLOAD = b"0123456789"
META = ("dummy", len(PAYLOAD), hashlib.md5(PAYLOAD).hexdigest(), hashlib.sha256(PAYLOAD).hexdigest())


class TestUhdFetch(unittest.TestCase):
    def setUp(self):
        self.enterContext(patch.object(fetch, "print", create=True))

    def test_manifest_and_explicit_run_selection(self):
        self.assertEqual(set(fetch.FILES), set(range(1, 11)))
        self.assertEqual(sum(x[1] for x in fetch.FILES.values()), 2770697584)
        self.assertEqual(len({x[3] for x in fetch.FILES.values()}), 10)
        for key, _, md5, sha in fetch.FILES.values():
            self.assertRegex(key, r"^[a-z0-9]{5}$")
            self.assertRegex(md5, r"^[0-9a-f]{32}$")
            self.assertRegex(sha, r"^[0-9a-f]{64}$")
        self.assertEqual(fetch.runs("1-6,7,8"), list(range(1, 9)))
        self.assertEqual(fetch.runs("9,10"), [9, 10])
        for value in ("", "0", "1-11", "1-6,6", "4-2", "2-", "8,", "1.0", "S1", "../2"):
            with self.subTest(value=value), self.assertRaises(ValueError):
                fetch.runs(value)

    def test_strict_http_ranges_and_truncation(self):
        response = BytesIO(b"abcd")
        response.status = 206
        good = {"Content-Range": "bytes 4-7/10", "Content-Length": "4"}
        response.headers = good
        self.assertEqual(fetch.read_range(response, 4, 7, 10), b"abcd")
        with self.assertRaises(OSError):
            fetch.read_range(response, 4, 7, 10)
        for key, value in (("Content-Range", "bytes 3-6/10"), ("Content-Range", "bytes 4-7/20"),
                           ("Content-Length", "6"), ("Content-Encoding", "gzip")):
            response.headers = good | {key: value}
            with self.subTest(key=key), self.assertRaises(ValueError):
                fetch.read_range(response, 4, 7, 10)
        response.headers = good
        response.status = 200
        with self.assertRaises(ValueError):
            fetch.read_range(response, 4, 7, 10)

    def test_reject_nonstorage_or_insecure_redirects(self):
        for url in ("http://osf.io/download/", "https://other.invalid/r.mat",
                    "https://a.osf.io.example.org/", "https://osf.io:1234/x"):
            with self.subTest(url=url), self.assertRaises(ValueError):
                fetch.Redirect().redirect_request(None, None, 302, "", {}, url)

    def test_expiring_url_renews_from_public_endpoint(self):
        source = fetch.Source(1)
        source.total = len(PAYLOAD)
        source.cached = "https://storage.osf.io/expired"
        failure = HTTPError(source.cached, 403, "Expired", {}, None)
        with patch.object(fetch.time, "sleep"), patch.object(
                source, "open", side_effect=[failure, (PAYLOAD, "https://storage.osf.io/fresh")]) as op:
            self.assertEqual(source.fetch(0), PAYLOAD)
        self.assertEqual(op.call_args.args[0], "https://osf.io/download/n2wgu/")
        self.assertEqual(source.cached, "https://storage.osf.io/fresh")

    def test_last_chunk_and_transient_retries_preserve_exact_boundaries(self):
        source = fetch.Source(1)
        source.total = len(PAYLOAD)
        requests = []

        def read(url, start, end):
            requests.append((start, end))
            if len(requests) == 2:
                raise TimeoutError()
            return PAYLOAD[start:end+1], "https://storage.osf.io/file"

        with patch.object(fetch.time, "sleep"), patch.object(fetch, "CHUNK", 4), \
                patch.object(source, "open", side_effect=read):
            self.assertEqual(source.fetch(0), PAYLOAD)
        self.assertEqual(requests, [(0, 3), (4, 7), (4, 7), (8, 9)])

    def test_resume_reverify_and_never_overwrite_changed_file(self):
        with TemporaryDirectory() as temp, patch.dict(fetch.FILES, {1: META}), patch.object(fetch, "BLOCK", 4):
            out = Path(temp)
            cache = out / f".r1-{META[3][:16]}"
            cache.mkdir()
            (cache / "000000000.part").write_bytes(PAYLOAD[:4])
            (cache / "000000004.part").write_bytes(b"x")
            with patch.object(fetch.Source, "fetch", side_effect=lambda start: PAYLOAD[start:start+4]) as get:
                path = fetch.fetch_run(out, 1, workers=2)
                self.assertEqual(path.name, "S2_run1.mat")
                self.assertEqual(path.read_bytes(), PAYLOAD)
                self.assertEqual(sorted(call.args[0] for call in get.call_args_list), [4, 8])
                self.assertEqual(fetch.fetch_run(out, 1), path)
                path.write_bytes(PAYLOAD[::-1])
                with self.assertRaisesRegex(ValueError, "checksum"):
                    fetch.fetch_run(out, 1)
                self.assertEqual(path.read_bytes(), PAYLOAD[::-1])
                self.assertEqual(get.call_count, 2)

    def test_both_hashes_required_before_publishing(self):
        for k in (2, 3):
            bad = list(META)
            bad[k] = "0" * len(bad[k])
            with self.subTest(k=k), TemporaryDirectory() as temp, patch.dict(fetch.FILES, {1: bad}), \
                    patch.object(fetch.Source, "fetch", return_value=PAYLOAD):
                with self.assertRaisesRegex(ValueError, "checksum"):
                    fetch.fetch_run(Path(temp), 1)
                self.assertFalse((Path(temp)/"S2_run1.mat").exists())

    def test_montage_only_reuses_verified_file_and_preserves_changed_content(self):
        self.assertEqual(fetch.MONTAGE[:2], ("hvdq8", 3563))
        self.assertEqual(fetch.Source(None).url, "https://osf.io/download/hvdq8/")
        with TemporaryDirectory() as temp, patch.object(fetch, "MONTAGE", META), \
                patch.object(fetch.Source, "fetch", return_value=PAYLOAD) as get:
            args = ["--out", temp, "--montage"]
            fetch.main(args)
            path = Path(temp) / "montage_256_left_hemisphere.mat"
            self.assertEqual(path.read_bytes(), PAYLOAD)
            fetch.main(args)
            path.write_bytes(PAYLOAD[::-1])
            with self.assertRaisesRegex(ValueError, "checksum"):
                fetch.fetch_montage(Path(temp))
            self.assertEqual(path.read_bytes(), PAYLOAD[::-1])
            get.assert_called_once_with(0)
            self.assertEqual(list(Path(temp).glob("S2_run*.mat")), [])

    def test_montage_combines_with_explicit_runs_and_checks_length(self):
        with TemporaryDirectory() as temp, patch.object(fetch, "fetch_run") as get_run, \
                patch.object(fetch, "fetch_montage") as get_montage:
            fetch.main(["--out", temp, "--runs", "1,7,8", "--montage"])
            get_montage.assert_called_once_with(Path(temp))
            self.assertEqual([call.args[1] for call in get_run.call_args_list], [1, 7, 8])
        with TemporaryDirectory() as temp, patch.object(fetch.Source, "fetch", return_value=PAYLOAD):
            with self.assertRaisesRegex(ValueError, "length"):
                fetch.fetch_montage(Path(temp))
            self.assertFalse((Path(temp)/fetch.MONTAGE_NAME).exists())


if __name__ == "__main__":
    unittest.main()
