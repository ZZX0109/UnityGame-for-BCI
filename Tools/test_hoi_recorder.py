"""Counterexamples for the measured HOI recorder. No hardware data."""
import json
import tempfile
import unittest
from pathlib import Path
from hoi_metrics import run
from hoi_task_events import inspect


class RecorderTests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.path=Path(tmp.name)

    def emit(self,*records):
        with (self.path/'events.ndjson').open('w',encoding='utf8') as stream:
            for rec in records:
                stream.write(json.dumps(rec,separators=(',',':'))+'\n')

    def test_host_age(self):
        skin=dict(kind='skin',id=612,hand=0,source='SyntheticDesktop',valid=False)
        event=dict(RecordKind='grasp_transition',Hand=0,ObjectId=612,SourceType='MANUAL',
                   HasSourceObservation=True,GraspTransition='GraspCancelled',FixedStepIndex=12,
                   SourceTimestamp=10.0,DecisionTime=10.253)
        self.emit(skin,event,dict(event,FixedStepIndex=13,DecisionTime=10.25),
                  dict(event,FixedStepIndex=14,SourceType='REPLAY'))
        row=next(run(self.path))
        self.assertEqual(row['decision_n'],2)
        self.assertEqual(row['decision_ms_max'],253)
        self.assertEqual(row['cancellations_over_250ms'],'[12]')
        self.assertEqual(row['manual_ms_p95'],'N/A')
        self.emit(skin,dict(event,DecisionTime=9.0))
        with self.assertRaises(ValueError): next(run(self.path))

    def test_discontinuous_task(self):
        self.emit(dict(kind='task',step=42),dict(kind='task',step=44))
        with self.assertRaisesRegex(ValueError,'discontinuous'): inspect(self.path)

    def test_mixed_input_sources(self):
        row=dict(kind='skin',digit=0,hand=1,id=612,step=1,held=False)
        self.emit(dict(kind='task',step=1,task='CapPen',inserted=False,twoSupports=False),
                  dict(row,source='SyntheticDesktop'),dict(row,source='XR'))
        with self.assertRaisesRegex(ValueError,'mixed sources'): inspect(self.path)


if __name__=='__main__':
    unittest.main()
