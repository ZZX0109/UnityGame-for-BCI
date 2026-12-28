import hashlib
import json
import unittest
from r2_intent import historical, synth, build, main, TASKS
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


class PredOnlyTests(unittest.TestCase):
    def setUp(self):
        folder=TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root=Path(folder.name)
        self.out=self.root/'clips'
        self.csv=('group,run,model,trial,available_s,prediction,score,subject,session,source\n'
                  'historical,10,tangent,010-002,15.5,CLOSE,0.60,S03,MI,PRED\n'
                  'historical,10,tangent,010-007,22.625,OPEN,0.59,S03,MI,PRED\n')
        self.report=dict(selected='tangent',subject=3,session='MI',
            split=dict(train=list(range(1,7)),validation=[7,8],historical=[9,10]),
            sha256={'MI-10':'b'*64},
            results=dict(validation=dict(tangent=dict(balanced_accuracy=.5,recall=dict(CLOSE=.5))),
                         historical=dict(tangent=dict(by_run={'10':dict(n=2)}))))
        self.write(self.csv)

    def write(self,text,**changes):
        data=text.encode('utf8')
        (self.root/'predictions.csv').write_bytes(data)
        report=dict(self.report,predictions_sha256=hashlib.sha256(data).hexdigest())
        report.update(changes)
        (self.root/'summary.json').write_text(json.dumps(report),encoding='utf8')

    def export(self):
        build(None,self.root,self.out,run=10,subject=3,pred_only=True)

    def test_cli_without_kit_labels_or_execution_session(self):
        main(['--pred-only','--subject','S03','--run','R10',str(self.root),str(self.out)])
        self.assertEqual({p.name for p in self.out.iterdir()},{'PRED','provenance.json'})
        manifest=json.loads((self.out/'provenance.json').read_text())
        self.assertEqual((manifest['subject'],manifest['run'],manifest['source']),('S03','10','PRED'))
        self.assertEqual(manifest['display_hold_ms'],2000)
        self.assertIsNone(manifest['inference_latency_ms'])
        self.assertEqual([(d['trial'],d['available_s'],d['playback_ms'],d['command'])
                          for d in manifest['decisions']],
                         [('010-002',15.5,1000,'CLOSE'),('010-007',22.625,8200,'REJECT')])
        for i,name in enumerate(TASKS):
            lines=(self.out/'PRED'/(name+'.csv')).read_text().splitlines()
            self.assertEqual(lines[0],f'R2_INTENT,{i},PRED')
            self.assertEqual((lines[11],lines[12],lines[31],lines[83]),
                             ('10,1000,CLOSE','11,1100,HOLD','30,3000,REST','82,8200,REJECT'))
            self.assertTrue(lines[-1].endswith(',STOP'))

    def test_actual_column_cannot_change_pred(self):
        self.export()
        def clips():
            return {p.name:p.read_bytes() for p in (self.out/'PRED').glob('*.csv')}
        expected=clips()
        self.write(self.csv.replace('source\n','source,actual\n').replace('PRED\n','PRED,INVALID\n'))
        self.export()
        self.assertEqual(clips(),expected)
        self.assertNotIn('INVALID',(self.out/'provenance.json').read_text())

    def test_mismatched_report_or_unbound_csv(self):
        for change in (dict(subject=2),dict(session='ME'),dict(selected='permutation_control'),
                       dict(selected='unknown'),dict(sha256={}),dict(predictions_sha256='0'*64),
                       dict(split=dict(self.report['split'],train=[1,2,3,4,5,10]))):
            with self.subTest(change=change),self.assertRaises(ValueError):
                self.write(self.csv,**change)
                self.export()
        self.assertFalse(self.out.exists())

    def test_selection_uses_only_validation_and_ignores_controls(self):
        validation=self.report['results']['validation']
        best=dict(balanced_accuracy=.5,recall=dict(CLOSE=.75))
        validation['tangent_drift_control']=best
        self.write(self.csv)
        self.export()
        validation['M1']=best
        self.write(self.csv)
        with self.assertRaisesRegex(ValueError,'disagrees with validation'):
            self.export()

    def test_invalid_rows_abort_before_replacing_files(self):
        self.export()
        sentinel=self.out/'PRED'/'CarryTray.csv'
        sentinel.write_text('preserve')
        for old,new in [('010-007','010-002'),('010-007','009-007'),('010-007','010-001'),
                        ('historical','validation'),('tangent','M1'),('S03','S02'),('MI','ME'),
                        ('PRED','CUE'),('0.59','nan'),('OPEN','INVALID'),('22.625','inf'),
                        ('score','trial')]:
            with self.subTest(old=old,new=new),self.assertRaises(ValueError):
                self.write(self.csv.replace(old,new,1))
                self.export()
        self.assertEqual(sentinel.read_text(),'preserve')

    def test_never_mix_pred_only_and_legacy_sources(self):
        (self.out/'CUE').mkdir(parents=True)
        with self.assertRaisesRegex(ValueError,'separate PRED'):
            self.export()
        self.assertFalse((self.out/'PRED').exists())
