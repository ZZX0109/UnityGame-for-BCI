import json
import unittest
from r2_intent import historical, synth, build, TASKS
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

    def test_historical_must_fit_unity_clock(self):
        for t in ('3.92','600'):
            with self.assertRaises(ValueError):
                list(historical([self.row,dict(self.row,available_s='3.91'),dict(self.row,available_s=t)],'PRED'))
        with self.assertRaises(ValueError):
            list(historical([self.row],'PRED',threshold=-1))

    def test_validate_all_sources_before_export(self):
        with TemporaryDirectory() as folder:
            root=Path(folder)
            out=root/'clips'
            report=dict(selected='tangent',subject=3,split=dict(historical=[9]),
                        results=dict(historical=dict(tangent=dict(by_run={'9':dict(n=1)}))))
            (root/'summary.json').write_text(json.dumps(report))
            predictions=root/'predictions.csv'
            csv='group,run,model,trial,available_s,prediction,actual,score\nhistorical,9,tangent,a,3.9,CLOSE,OPEN,0.9\n'
            predictions.write_text(csv)
            for mode in ('normal','fault'):
                path=root/'runs'/mode
                path.mkdir(parents=True)
                for task,name in enumerate(TASKS):
                    text=f'SYNTHETIC_R2,{task},5\n0,0,0,0\n'
                    text+=''.join(f'{i},{i*200},{int(mode=="normal" or i!=2)},0\n' for i in range(1,91))
                    (path/(name+'.csv')).write_text(text)
            build(root,root,out)
            manifest=json.loads((out/'provenance.json').read_text())
            self.assertEqual((manifest['subject'],manifest['trials']),('S03',1))
            with self.assertRaises(ValueError):
                build(root,root,out,run='7')
            predictions.write_text(csv+csv.splitlines()[1]+'\n')
            with self.assertRaises(ValueError):
                build(root,root,out)
            predictions.write_text(csv)
            sentinel=out/'SIM'/'PourMilk.csv'
            sentinel.write_text('preserve')
            fault=path/'CarryTray.csv'
            fault.write_text((path.parent/'normal'/fault.name).read_text())
            with self.assertRaisesRegex(ValueError,'no fault'):
                build(root,root,out)
            self.assertEqual(sentinel.read_text(),'preserve')

    def test_drift_compensation_is_causal_and_resets_between_runs(self):
        import numpy as np
        from r2_ofner import compensate_drift
        x=np.array([[7.,8.],[4.,9.],[2.,4.]])
        center=np.array([0.,1.])
        full=compensate_drift(x,center)
        np.testing.assert_array_equal(full[0],x[0])
        np.testing.assert_array_equal(full[1],[3.,8.])
        np.testing.assert_array_equal(full[:2],compensate_drift(x[:2],center))
        np.testing.assert_array_equal(compensate_drift(x[1:],center)[0],x[1])
        x[0,0]=np.nan
        with self.assertRaises(ValueError):compensate_drift(x,center)

    def test_confusion(self):
        samples=[dict(actual=x,prediction='OPEN') for x in ('CLOSE','OPEN','REST')]
        self.assertEqual(summary(samples)['matrix'][0],[0,1,0])
