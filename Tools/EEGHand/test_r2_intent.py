import unittest
from r2_intent import historical, synth
from pathlib import Path
from tempfile import TemporaryDirectory
from r2_ofner import fit, summary


class IntentTests(unittest.TestCase):
    def setUp(self):
        self.row=dict(group='historical',run='9',model='tangent',available_s='3.9',
                      prediction='CLOSE',actual='OPEN',score='0.9')

    def test_prediction_never_uses_label(self):
        del self.row['actual']
        decisions=dict(historical([self.row],'PRED'))
        self.assertEqual(decisions[900],'REST')
        self.assertEqual(decisions[1000],'CLOSE')
        self.assertEqual(decisions[1100],'HOLD')
        self.assertEqual(decisions[3000],'REST')
        self.assertEqual(decisions[max(decisions)],'STOP')

    def test_reject_and_cue(self):
        self.row['score']='0.59'
        self.assertEqual(dict(historical([self.row],'PRED'))[1000],'REJECT')
        self.assertEqual(dict(historical([self.row],'CUE'))[1000],'OPEN')

    def test_group_integrity(self):
        for row in (self.row,dict(self.row,run='10'),dict(self.row,score='nan',available_s='6')):
            with self.assertRaises(ValueError): list(historical([self.row,row],'PRED'))
        with self.assertRaises(ValueError): fit({r:None for r in range(1,8)})

    def test_decoder_warmup(self):
        with TemporaryDirectory() as folder:
            fixture=Path(folder)/'fault.csv'
            fixture.write_text('SYNTHETIC_R2,0,5\n0,0,0,0\n1,1000,1,1\n2,1200,0,0\n')
            it=synth(fixture,0,'FAULT')
            self.assertEqual([next(it) for _ in range(7)],
                [(t,'REST') for t in range(0,1000,200)]+[(1000,'CLOSE'),(1200,'STOP')])
            with self.assertRaises(ValueError): next(it)

    def test_confusion(self):
        samples=[dict(actual=x,prediction='OPEN') for x in ('CLOSE','OPEN','REST')]
        self.assertEqual(summary(samples)['matrix'][0],[0,1,0])
