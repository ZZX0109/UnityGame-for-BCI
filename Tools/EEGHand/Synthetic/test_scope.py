import unittest
import numpy as np
from eeg_simulator import synthesize, _packet
from monitor import Scope


class ScopeTests(unittest.TestCase):
    def source(self,fault=None):
        return synthesize(6.,250,42,1.,50.,0.,0.,2.,3.,fault=fault,snr_db=10.)

    def feed(self,scope,data,i):
        a,b=i*25,(i+1)*25
        from eeg_simulator import CHANNELS_32
        scope.ingest(_packet('s',i,a,250,list(CHANNELS_32),data[0][a:b],data[1][a:b]),i*.1)

    def test_spectrum_and_loss(self):
        scope=Scope()
        data=self.source()
        for i in range(10):
            self.feed(scope,data,i)
        state,freq,amp,psd=scope.view
        self.assertEqual(state,'REST')
        self.assertEqual(freq[np.argmax(amp[:,0])],10)
        self.assertAlmostEqual(psd[:,0].sum(),scope.history[:,0].var(),delta=6)
        self.feed(scope,data,11)
        self.assertEqual(scope.state,'GAP')
        self.assertIsNone(scope.view)
        scope.expire(2.)
        self.assertEqual(scope.state,'DISCONNECTED')

    def test_faults(self):
        for kind in ('flat','disconnect','clench','motion','cable'):
            scope=Scope()
            data=self.source(kind)
            observed=set()
            for i in range(45):
                self.feed(scope,data,i)
                observed.add(scope.state)
            self.assertTrue({'INVALID','FLAT'}&observed,kind)

    def test_invalid(self):
        s=Scope()
        s.ingest({'schema':None},0)
        self.assertEqual(s.state,'INVALID')
        with self.assertRaises(ValueError):
            self.source('missing')
