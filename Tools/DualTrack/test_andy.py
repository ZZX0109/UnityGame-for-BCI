import math
import tempfile
import unittest
from pathlib import Path
from .andy import INFO, paired, read, trials, evaluate


class AndyTests(unittest.TestCase):
    events = [(0.,2.,1,1,30),(.02,3.,1,1,30),(.04,5.,1,1,30),
              (.10,4.,1,1,30),(.12,41.,1,1,30),(.14,4.,1,1,30)]
    frames = [(i/100, math.pi/2 if i<10 else 0, 0, -1) for i in range(18)]

    def test_first_entry_and_missing_trials(self):
        records = list(trials(self.events, self.frames))
        self.assertEqual(len(records),24)
        r = records[0]
        self.assertTrue(r['outside'] and r['interrupted'])
        self.assertAlmostEqual(r['move_s'],.08)
        self.assertAlmostEqual(r['x_deg'],90.)
        self.assertEqual(records[-1]['reason'],'missing_event')
        self.assertIsNone(records[-1]['move_s'])

    def test_no_extrapolation_or_target_change(self):
        self.assertEqual(next(trials(self.events,self.frames[8:]))['reason'],'no_coverage')
        with self.assertRaisesRegex(ValueError,'target_change'):
            next(trials(self.events+[(.2,4.,1,1,60)],self.frames))

    def test_balanced_pairs(self):
        sample = next(trials(self.events, self.frames))
        rows = [dict(sample, subject=1,group='A',trial=i,condition=c,move_s=.3 if c=='WE' else .4)
                for c in ('WE','NE1') for i in (2,8,14)]
        self.assertAlmostEqual(next(paired(rows))['move_s'],-.1)
        self.assertIsNone(next(paired(rows[1:]))['move_s'])
        self.assertIsNone(next(paired([dict(r, subject=1 if r['condition']=='WE' else 2)
                                       for r in rows]))['move_s'])

    def test_reject_bad_clock_units_partial_cohort(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            with self.assertRaisesRegex(ValueError,'incomplete_cohort'):
                evaluate(root,root/'new')
            for unit,t,error in [('[ms]',1,'units'),('[s]',0,'time'),('[s]',float('nan'),'time')]:
                file = root/'info.csv'
                file.write_text(','.join(INFO)+'\n'+unit+',[N/A],[N/A],[N/A],[mm]\n'
                                f'0,2,1,1,30\n{t},3,1,1,30\n',encoding='utf8')
                with self.assertRaisesRegex(ValueError,error):
                    list(read(file,INFO))
