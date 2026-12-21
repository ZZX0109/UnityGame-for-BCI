"""Fast isolated client guard tests. The cross-process test runs separately in Unity."""
import json
from pathlib import Path
import tempfile
import unittest
from Examples.replay import replay, SCHEMA


class FileClientTests(unittest.TestCase):
    def setUp(self):
        area = tempfile.TemporaryDirectory()
        self.addCleanup(area.cleanup)
        self.path = Path(area.name)
        self.header = dict(schemaVersion=SCHEMA, sessionId=self.path.name)
        self.capability = dict(device="virtualHand", hardwareWrite=False, operations=["replay"])

    def issue(self):
        ticket = dict(header=self.header, capabilities=[self.capability])
        (self.path / "ready.json").write_text(json.dumps(ticket))

    def check_refused(self, expected=ValueError, data=""):
        with self.assertRaises(expected):
            replay(self.path, data, timeout=0)
        self.assertFalse((self.path / "request.json").exists())

    def test_no_host(self):
        self.check_refused(TimeoutError)

    def test_other_session(self):
        self.header["sessionId"] = "other"
        self.issue()
        self.check_refused()

    def test_schema(self):
        self.header["schemaVersion"] = "neuralife/99"
        self.issue()
        self.check_refused()

    def test_no_hardware_write_capability(self):
        self.capability["hardwareWrite"] = True
        self.issue()
        self.check_refused()

    def test_byte_limit(self):
        self.issue()
        self.check_refused(data="汉" * 50000)

    def test_client_collision(self):
        self.issue()
        (self.path / "client.lock").touch()
        self.check_refused(FileExistsError)

    def test_after_timeout_never_resubmit(self):
        self.issue()
        with self.assertRaises(TimeoutError):
            replay(self.path, "first", timeout=0)
        with self.assertRaises(FileExistsError):
            replay(self.path, "second", timeout=0)
        self.assertEqual(json.loads((self.path / "request.json").read_text())["csv"], "first")


if __name__ == "__main__":
    unittest.main()
