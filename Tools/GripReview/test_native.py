import json
from pathlib import Path
import shutil
import subprocess
from tempfile import TemporaryDirectory
import unittest

import benchmark


@unittest.skipUnless(shutil.which("g++"), "D05 requires a C++17 compiler")
class NativeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        temp=TemporaryDirectory()
        cls.addClassCleanup(temp.cleanup)
        cls.binary=Path(temp.name)/"events"
        cls.input=Path(temp.name)/"test.tsv"
        benchmark.compile_cpp(cls.binary,"-O0")

    def invoke(self,payload):
        self.input.write_text(payload)
        return subprocess.run([self.binary,self.input,"1"],capture_output=True,text=True)

    def test_both_versions_agree_with_python(self):
        bench=benchmark.benchmark(benchmark.HERE/"synthetic.ndjson",2,3)
        self.assertEqual((bench["fullRelease"],bench["stillHeld"]),(10,2))
        for build in bench["builds"].values():
            self.assertEqual((build["events"],build["rows"],build["gaps"]),(12,36,2))
            self.assertLessEqual(build["medianMs"],build["p95Ms"])

    def test_handoff_and_epoch_and_dual_release(self):
        p=self.invoke(benchmark.HEADER+
            "1\t1\t0\t0\t-1\n1\t2\t0\t1\t-1\n1\t3\t0\t0\t1\n1\t4\t1\t-1\t-1\n")
        self.assertEqual(p.returncode,0,p.stderr)
        self.assertEqual(p.stdout,"1\t2\t1\t2\t0\n1\t4\t3\t0\t1\n")
        self.assertEqual(json.loads(p.stderr)["events"],2)

    def test_malformed_rejected_without_partial_events(self):
        ok=benchmark.HEADER+"1\t1\t0\t0\t-1\n1\t2\t0\t-1\t-1\n"
        for payload in ["","bad\n",benchmark.HEADER]+[ok+s for s in (
            "1\t2\t0\t0\t-1","1\t1\t0\t0\t-1","1\t3\t0\t0\t0","1\t3\t0\t-1\t1",
            "1\t3\t0\t2\t-1","1\t3\t0\t0","1\t3\t0\t0\t-1\tx","3\t1\t0\t1\t-1",
            "1\t3.5\t0\t0\t1","1\t3\t-1\t0\t1","1\t9223372036854775808\t0\t0\t1")]:
            with self.subTest(payload=payload):
                p=self.invoke(payload)
                self.assertNotEqual(p.returncode,0)
                self.assertEqual(p.stdout,"")
