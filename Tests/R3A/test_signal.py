"""No hardware or external sockets. Mock site headers and signals stay in memory."""
from pathlib import Path
import importlib.util
import tempfile
import unittest
from unittest.mock import Mock,patch
from types import SimpleNamespace

OPTIONAL=all(importlib.util.find_spec(p) for p in ("numpy","mne","sklearn","scipy"))
if OPTIONAL:
    import numpy as np
    from Tools.R3A import streams as s
    from Tools.R3A import live
    from Tools.R3A.contract import obj,lines
    from signal_connector import Decoder,SignalBlock


@unittest.skipUnless(OPTIONAL,"optional signal dependencies")
class Signals(unittest.TestCase):
    def setUp(self):
        self.temp=tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root=Path(self.temp.name)
        self.units=["uV"]*61
        self.ch=list(s.CHANNELS)
        self.cfg=dict(approved_read_only=True,source_id="mock",clock="mock_clock",
                      seconds=.05,channels=self.ch,units=self.units,hz=512,kind="EEG",
                      mapping_verified=False,operator_approval="mocked for tests only")
        self.header=Mock()
        self.header.uid.return_value="uid1"
        self.header.source_id.return_value="mock"
        self.header.type.return_value="EEG"
        self.header.nominal_srate.return_value=512
        self.inlet=Mock()
        self.inlet.info.return_value=self.header
        self.inlet.samples_available.return_value=0

    def test_guard(self):
        g=s.Guard("x")
        arr=np.zeros((61,2))
        self.assertEqual(g.observe("x",0,[1.,2.],arr),"ok")
        g.pending=True
        self.assertEqual(g.observe("x",0,[1.,2.],arr),"duplicate")
        self.assertFalse(g.pending)
        self.assertEqual(g.observe("x",0,[0],arr[:,:1]),"out_of_order")
        self.assertEqual(g.observe("x",2,[1.,1.5],arr),"clock_backwards")
        self.assertEqual(g.observe("x",2,[2.,3.],arr),"duplicate_timestamp")
        self.assertEqual(g.observe("x",2,[3.,np.inf],arr),"invalid_timestamp")
        self.assertEqual(g.observe("x",2,[3.,4.],arr,4096),"overflow")
        self.assertEqual(g.observe("y",2,[3.,4.],arr),"source_changed")
        self.assertEqual(g.observe("x",4,[5.,6.],arr),"sample_gap")
        self.assertEqual(g.observe("x",6,[],arr),"disconnect")
        arr[0,0]=np.nan
        self.assertEqual(g.observe("x",6,[7.,8.],arr),"nonfinite")
        self.assertEqual(g.report()["lost"],2)
        self.assertEqual(g.report()["valid_rate"],.25)
        self.assertNotEqual(s.Guard("x").session,g.session)

    def test_layout(self):
        self.assertIsNone(s.layout(self.ch,self.units,512))
        self.assertEqual(s.layout(self.ch[::-1],self.units,512),"channel_order")
        self.assertEqual(s.layout(self.ch,self.units,250),"sample_rate")
        self.assertEqual(s.layout(self.ch,["?"]*61,512),"unknown_unit")
        self.assertEqual(s.layout(self.ch,["V"]+self.units[1:],512),"mixed_units")
        gdf=["GDF:0/unspecified"]*61
        self.assertIsNone(s.layout(self.ch,gdf,512,historical=True))
        self.assertEqual(s.layout(self.ch,gdf,512),"unknown_unit")
        for choices in ([],[1,2]):
            with self.assertRaises(ValueError):
                s.choose(choices)

    def test_exclusive(self):
        with s.lease(self.root):
            with self.assertRaises(FileExistsError):
                with s.lease(self.root):
                    self.fail()
        self.assertFalse((self.root/"locks/lsl.lock").exists())

    def test_locked_template(self):
        with self.assertRaises(PermissionError):
            live.allowed(obj(Path(live.__file__).with_name("site.example.json")))
        live.allowed(self.cfg)

    def test_gap_recovery(self):
        pos=[(0,1024),(1024,1025),(1025,2048),(2048,2049)]
        def block(i,first,end):
            return SignalBlock(np.zeros((61,end-first)),first,i,512,tuple(self.ch),tuple(self.units),
                               "sim","synthetic","preset","gap" if i==2 else "ok",i==2)
        dec=Decoder(None,[1024,1025,2048,2049])
        with patch("signal_connector.prior.predict",return_value=[("REST",.8)]) as predict:
            rows=[v for i,(a,b) in enumerate(pos,1) for v in dec.feed(block(i,a,b))]
            self.assertEqual([r[3] for r in rows],["ok","gap","gap","ok"])
            self.assertEqual(predict.call_count,2)
            self.assertIsNone(rows[2][1])

    def test_read_only(self):
        with patch.object(live,"descriptor",return_value=(self.ch,self.units)):
            a=live.ReadOnly(self.inlet,self.header,self.cfg)
            self.assertEqual(a.issue,"electrodes_not_verified")
            def packet(start,n):
                return (np.zeros((n,61)),(np.arange(start,start+n)/512).tolist())
            self.inlet.pull_chunk.side_effect=[packet(0,100),packet(102,10),packet(112,1023),
                                               packet(1135,1),([],[])]
            blocks=a.blocks(1024)
            self.assertEqual(next(blocks).data.shape,(61,100))
            self.assertEqual(next(blocks).quality,"timestamp_gap")
            self.assertEqual(next(blocks).first,110)
            self.assertFalse(a.timestamps[-1]["window_ready"])
            self.assertIsNone(next(blocks).device_ns)
            self.assertTrue(a.timestamps[-1]["window_ready"])
            with self.assertRaises(TimeoutError):
                next(blocks)
            a.close()
            self.inlet.close_stream.assert_called_once()

    def test_montage_swap(self):
        self.inlet.pull_chunk.return_value=([[0]*61],[.1])
        with patch.object(live,"descriptor",side_effect=[(self.ch,self.units),(self.ch[::-1],self.units)]):
            a=live.ReadOnly(self.inlet,self.header,self.cfg)
            with self.assertRaisesRegex(ValueError,"channel_order"):
                next(a.blocks(1))

    def test_intent_only(self):
        cfg=dict(self.cfg,kind="Intent",channels=["command"],units=["class"],hz=0,seconds=1)
        self.header.type.return_value="Intent"
        self.header.nominal_srate.return_value=0
        self.header.hostname.return_value=live.socket.gethostname()
        lsl=Mock()
        lsl.resolve_streams.return_value=[self.header]
        lsl.StreamInlet.return_value=self.inlet
        self.inlet.pull_sample.side_effect=[(["CLOSE"],1.),(["HOLD"],1.1)]
        args=SimpleNamespace(config=None,cmd="live",out=self.root)
        with patch.object(live,"descriptor",return_value=(["command"],["class"])), \
             patch.object(live,"obj",return_value=cfg), \
             patch.object(live.time,"monotonic",side_effect=[0.,.1,.2,1.1]):
            x=live.inspect(lsl,args)
        self.assertEqual(x["compatibility"],"not_raw_eeg")
        self.assertFalse(x["model_enabled"])
        self.assertEqual([r["state"] for r in lines(self.root/"decisions.ndjson")],["requested","held"])
        self.assertFalse(x["raw_saved"])
