"""P02. Frozen input and model settings control a replay. Scores are read only by the auditor."""
import json
import tempfile
import unittest
from pathlib import Path
from .__main__ import PRESETS, repeat
from .experiment import pair, run, script


class ReplayTests(unittest.TestCase):
    def test_reverse_order_across_all_presets(self):
        with tempfile.TemporaryDirectory() as d:
            for name, policy, strength, fault in PRESETS:
                with self.subTest(case=name):
                    path=Path(d)/name
                    original=pair(path,tuple(script(fault=fault)),'test',policy,strength,fault=fault)
                    # Scoring and trajectory results are intentionally unavailable on recalculation.
                    for mode in 'RT':
                        (path/(mode+'.json')).write_text('invalid',encoding='utf8')
                    frames,settings=repeat(path)
                    for i in (1,0):
                        other=run(frames,'RT'[i],**settings)
                        self.assertEqual(other['frames'],original[i]['frames'])
                        self.assertEqual(other['summary']['terminal'],original[i]['summary']['terminal'])
                        self.assertEqual(other['summary']['strength'],strength if i==0 else None)

    def test_wrong_settings_and_different_input(self):
        with tempfile.TemporaryDirectory() as d:
            path=Path(d)/'a'
            pair(path,tuple(script()),'test')
            second=Path(d)/'b'
            pair(second,tuple(script(fault='stream')),'test')
            f=path/'settings.json'
            settings=json.loads(f.read_text())
            settings['strength']=0.1
            f.write_text(json.dumps(settings),encoding='utf8')
            with self.assertRaisesRegex(ValueError,'settings_hash'):
                repeat(path)
            f.write_bytes((second/'settings.json').read_bytes())
            with self.assertRaisesRegex(ValueError,'settings_hash'):
                repeat(path)
