import itertools
import unittest
from .b_events import FAULTS, FIELDS, META, Index, synthetic, experiment, EPOCHS


class HandoffTests(unittest.TestCase):
    def test_all_faults(self):
        baseline,_=experiment([])
        self.assertEqual(baseline['result'],'complete')
        for n in (1,2):
            for faults in itertools.combinations(FAULTS,n):
                result,gate=experiment(faults)
                self.assertIsNone(result['result'])
                self.assertEqual(result['post_stop'],0)
                self.assertIsNotNone(result['detected_ms'])
                self.assertIsNone(gate.step(500,[synthetic(500,'observer')]))

    def test_missing_fields(self):
        for source in FIELDS:
            for key in META+FIELDS[source]:
                row=synthetic(0,source);del row[key]
                gate=Index('paired',EPOCHS)
                gate.step(0,[row])
                self.assertIsNotNone(gate.stopped)
                self.assertFalse(gate.requests)

    def test_no_assist_no_parking(self):
        for stand in (True,False):
            gate=Index('paired',EPOCHS,standalone=stand)
            for t in range(0,200,10):
                gate.step(t,[synthetic(t,'observer')],training=False)
            self.assertEqual(gate.requests,0)
            self.assertEqual(len(gate.rows),20 if stand else 0)
            self.assertTrue(all(r['applied'] is None and r['requested']==0 for r in gate.rows))

    def test_regrasp_invalidates_previous_release(self):
        for old in (True,False):
            gate=Index('paired',EPOCHS,True)
            for t in (0,10,20,30):
                h=2 if t<20 else 3
                opened=t%20==10
                gate.step(t,[synthetic(t,'observer'),synthetic(t,'A',holdId=h,
                    phase='release' if opened else 'begin',supported=opened,explicitOpen=opened)])
            gate.step(40,[synthetic(40,'D',holdId=2 if old else 3)])
            self.assertEqual(gate.result,None if old else 'complete')

    def test_stale_and_same_tick_abort(self):
        for change in (dict(session='previous'),dict(epoch=16),dict(fresh=False),dict(driveLocked=False)):
            gate=Index('paired',EPOCHS)
            gate.step(0,[synthetic(0,'C'),synthetic(0,'observer'),synthetic(0,'A')])
            gate.step(10,[synthetic(10,'D'),synthetic(10,'A',phase='release',supported=True,
                              explicitOpen=True),synthetic(10,'C',**change)])
            self.assertIsNone(gate.result)
            self.assertIsNotNone(gate.stopped)
        gate=Index('new-session',EPOCHS)
        gate.step(0,[synthetic(0,'observer'),synthetic(0,'C')])
        self.assertEqual(gate.stopped[1],'stale_session')
