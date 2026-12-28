"""No network or dataset required."""
from dataclasses import replace
from pathlib import Path
from unittest import TestCase, mock
import json
import tempfile
import numpy as np

import r2_reconcile as reconcile
import r2_signal_audit as audit
import r2_stream as stream
from signal_connector import Decoder, File, ReplayStream, Synthetic, FS, CHANNELS


class SignalTests(TestCase):
    def test_same_signal_and_metadata_across_chunks(self):
        source = Synthetic(1650)
        x, y = [list(source.blocks(n)) for n in (17,256)]
        def concat(blocks):
            return np.concatenate([b.data for b in blocks],axis=1)
        np.testing.assert_array_equal(concat(x),concat(y))
        self.assertEqual(x[-1].stop,1650)
        self.assertEqual(y[0].origin,'synthetic')
        self.assertEqual(y[0].channels,CHANNELS)

    def test_pacing_from_absolute_sample_clock(self):
        clock = [1000000]
        def sleep(s):
            clock[0] += round(s*1e9)
        source = ReplayStream(Synthetic(1025),lambda:clock[0],sleep)
        for block in source.blocks(100):
            self.assertEqual(clock[0]-source.start_ns,round(block.stop*1e9/FS))
            clock[0] += 100000  # simulate processing, must not accumulate

    def test_intra_chunk_corruption(self):
        record = File.__new__(File)
        record.units = ('unspecified',)*61
        record.data = np.zeros((61,100))
        record.data[3,70] = np.nan
        blocks = list(record.blocks(1024))
        self.assertEqual([(b.first,b.stop,b.gap) for b in blocks],
                         [(0,70,False),(70,71,True),(71,100,False)])

    def test_reject_overlaps_and_changed_montage(self):
        a,b = Synthetic(1024).blocks(512)
        decoder = Decoder(None)
        list(decoder.feed(a))
        for bad in (a, replace(b,hz=500),replace(b,channels=CHANNELS[::-1]),
                    replace(b,clock='other'),replace(b,units=('mV',)*61)):
            with self.assertRaises(ValueError):
                list(decoder.feed(bad))

    @mock.patch('signal_connector.prior.predict',return_value=[('REST',.61)])
    def test_gap_resets_and_requires_a_new_full_window(self,predict):
        a,b,c,d = Synthetic(2048).blocks(512)
        decoder = Decoder(None,[1024,1536,2048])
        outputs = []
        for block in (a,replace(b,quality='invalid',gap=True),c,d):
            outputs.extend(decoder.feed(block))
        self.assertEqual([r[-1] for r in outputs],['gap','gap','ok'])
        predict.assert_called_once()

    @mock.patch('signal_connector.prior.predict',return_value=[('REST',.61)])
    def test_missing_chunk_invalidates_decision(self,predict):
        a,_,c = Synthetic(1536).blocks(512)
        decoder = Decoder(None,[1024,1536])
        list(decoder.feed(a))
        self.assertEqual([r[-1] for r in decoder.feed(c)],['gap','gap'])
        predict.assert_not_called()

    def test_no_future_in_same_block(self):
        a = next(Synthetic(1600).blocks(1600))
        b = a.data.copy()
        b[:,1024:] = 1e3
        def windows(block):
            with mock.patch('signal_connector.prior.predict',return_value=[('REST',.61)]) as pred:
                list(Decoder(None,[1024,1536]).feed(block))
                return [c.args[1] for c in pred.call_args_list]
        first, second = windows(a),windows(replace(a,data=b))
        np.testing.assert_array_equal(first[0],second[0])
        self.assertFalse(np.array_equal(first[1],second[1]))

    def test_no_truth_or_signal_in_wire(self):
        row = dict(actual='CLOSE', data='secret',sample=1024,quality='ok',score=.43,
                   prediction='OPEN',command='REJECT')
        msg = stream.wire(row,'s','009-001',1,'cued')
        self.assertFalse(set(msg)&{'prediction','data','actual','label','file'})
        self.assertEqual(len(msg),20)
        row['quality'] = 'gap'
        with self.assertRaises(ValueError):
            stream.wire(row,'s','009-001',1,'cued')

    def test_rejections_in_denominator(self):
        rows = [dict(actual=y,command=c) for y,c in zip(audit.LABELS,['CLOSE','REJECT','OPEN'])]
        m = audit.metrics(rows,'command')
        self.assertAlmostEqual(m['coverage'],2/3)
        self.assertEqual(m['balanced_accuracy'],1/3)
        self.assertEqual(m['rest_entries'],1)

    def test_tampered_record_and_wrong_subject(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp)/'motorimagination_subject2_run9.gdf'
            path.write_bytes(b'invalid')
            (path.parent/'provenance.json').write_text(json.dumps(dict(
                session='MI',subject='S02',files=[dict(key=path.name,sha256='0'*64)])))
            for subject in (1,2):
                with self.assertRaises(ValueError):
                    File(path,subject,9)

    def test_duplicate_or_missing_log_rejected(self):
        meta = dict(hz=512,clock='gdf_samples',origin='historical',nature='measured',
                    model={'threshold':.60},mode='cued')
        for rows in ([], [dict(trial='bad')]*18):
            with self.assertRaisesRegex(ValueError,'trial coverage'):
                reconcile.validate(meta,rows)
