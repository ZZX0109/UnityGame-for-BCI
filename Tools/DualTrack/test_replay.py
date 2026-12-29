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

    def test_clutch_no_backlog_and_fresh_motion(self):
        for case in ('clutch', 'clutch_resume'):
            frames=tuple(script(fault=case))
            self.assertEqual([f.ms for f in frames if f.clutch],list(range(2050,2875,25)))
            data=run(frames,'T','need_slew',.55,fault=case)
            trace,s=data['frames'],data['summary']
            self.assertEqual(s['takeovers'],1)
            self.assertEqual(len(trace),550)
            for row in trace[205:288]:
                self.assertEqual(row['target'],trace[204]['target'])
                self.assertTrue(row['owner'])
            self.assertNotEqual(trace[245]['raw'],trace[204]['raw'])
            self.assertEqual(trace[288]['source_ms'],2875)
            self.assertEqual(trace[288]['target'],trace[287]['model'])
            self.assertEqual(trace[288]['model'],trace[287]['model'])
            self.assertEqual(trace[289]['target'],trace[288]['target'])
            self.assertEqual(s['completed'],case=='clutch_resume')
            if case=='clutch':
                self.assertEqual(s['reason'],'incomplete_after_lift')
                self.assertLess(max(r['position'][0] for r in trace),.001)
            else:
                self.assertEqual(trace[288]['raw'][2],.006)
                self.assertGreater(dict(s['events'])['carry'],trace[288]['ms'])
                self.assertEqual(len(s['events']),10)
                self.assertGreaterEqual(trace[-1]['settle_ms'],400)
                self.assertTrue(run(frames,'R','need_slew',.55,fault=case)['summary']['completed'])

    def test_release_frame_cannot_command_fingers_on_second_tick(self):
        from dataclasses import replace
        from .experiment import Follower
        rows=tuple(script(fault='clutch_resume'))
        plant=Follower(rows[0].wrist)
        plant.step(rows[82],.01)
        sample=rows[115]
        self.assertFalse(sample.clutch)
        hold=plant.step(sample,.01)
        self.assertEqual(hold[0][3:],[0.]*5)
        self.assertEqual(plant.step(replace(sample),.01),hold)
        self.assertNotEqual(plant.step(rows[116],.01)[0],hold[0])
