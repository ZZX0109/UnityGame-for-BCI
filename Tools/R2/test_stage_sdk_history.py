"""Discover with unittest for synthetic fixtures. Optional positional path for a verified root."""
import json
from pathlib import Path
import shutil
import sys
import tempfile
import unittest
from unittest.mock import patch
import stage_sdk_history as stage

SOURCE = None

class Package(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.dest = self.root/'Replays'
        if SOURCE is None:
            import runpy
            fixture = runpy.run_path(str(Path(__file__).resolve().parents[1]/'BCIMotorLab/regression.py'))['fixture']
            for n in (9, 10):
                fixture(self.root, n)
            return
        for n in (9, 10):
            for item in ('reconcile.json','unity.jsonl','export/provenance.json','export/PRED/PourMilk.csv',
                         'experiment/predictions.csv','experiment/summary.json'):
                path = Path('run'+str(n))/item
                (self.root/path).parent.mkdir(exist_ok=True,parents=True)
                shutil.copyfile(SOURCE/path,self.root/path)

    def test_changed_provenance_fails_before_publish(self):
        for f in ('run10/export/provenance.json', 'run9/reconcile.json'):
            p = self.root/f
            old = p.read_bytes()
            data = json.loads(old)
            data['test_only'] = not data.get('test_only', False)
            p.write_text(json.dumps(data))
            with self.assertRaisesRegex(ValueError, 'Mixed provenance'):
                stage.stage(self.root, self.dest)
            self.assertFalse(self.dest.exists())
            p.write_bytes(old)

    def test_preflight(self):
        for item in ('export/provenance.json','export/PRED/PourMilk.csv','unity.jsonl','experiment/summary.json'):
            path = self.root/'run10'/item
            original = path.read_bytes()
            for mutation in (None, (self.root/'run9'/item).read_bytes(), original.replace(b'REST',b'OPEN',1) if original.startswith(b'R2') else b'{}'):
                if mutation == original: continue
                with self.subTest(item=item):
                    if mutation is None: path.unlink()
                    else: path.write_bytes(mutation)
                    with self.assertRaises((OSError,KeyError,ValueError)):
                        stage.stage(self.root,self.dest)
                    self.assertFalse(self.dest.exists())
                    path.write_bytes(original)
        p=self.root/'run10/reconcile.json'
        proof=json.loads(p.read_bytes())
        proof['session']='stale'
        p.write_text(json.dumps(proof))
        with self.assertRaisesRegex(ValueError,'Stale'): stage.stage(self.root,self.dest)
        self.assertFalse(self.dest.exists())

    def test_atomic(self):
        stage.stage(self.root,self.dest)
        stage.verify(self.dest)
        for n in (9,10):
            meta = json.loads((self.dest/f'R{n:02}.json').read_bytes())
            original = json.loads((self.root/f'run{n}/export/provenance.json').read_bytes())
            self.assertIs(meta.get('test_only', False), original.get('test_only', False))
            self.assertTrue(all(d['has_score'] and 0 <= d['score'] <= 1 for d in meta['decisions']))
        with self.assertRaises(FileExistsError): stage.stage(self.root,self.dest)
        with patch.object(stage,'verify',side_effect=OSError('interrupted')):
            with self.assertRaises(OSError): stage.stage(self.root,self.root/'new')
        self.assertFalse((self.root/'new').exists())
        self.assertFalse(list(self.root.glob('.stage-*')))
        stage.verify(self.dest)
        (self.dest/'R10.csv').write_bytes(b'bad')
        with self.assertRaises(ValueError): stage.verify(self.dest)

    @unittest.skipUnless(sys.platform=='win32','Windows sharing semantics')
    def test_locked(self):
        import ctypes
        from ctypes.wintypes import HANDLE
        open_handle=ctypes.windll.kernel32.CreateFileW
        open_handle.restype=HANDLE
        handle=HANDLE(open_handle(str(self.root/'run10/unity.jsonl'),0x80000000,0,None,3,0,None))
        self.assertNotEqual(handle.value,HANDLE(-1).value)
        try:
            with self.assertRaises(PermissionError): stage.stage(self.root,self.dest)
            self.assertFalse(self.dest.exists())
        finally:
            ctypes.windll.kernel32.CloseHandle(handle)
        stage.stage(self.root,self.dest)

if __name__=='__main__':
    if len(sys.argv)>1 and not sys.argv[1].startswith("-"):
        SOURCE=Path(sys.argv.pop(1))
    unittest.main()
