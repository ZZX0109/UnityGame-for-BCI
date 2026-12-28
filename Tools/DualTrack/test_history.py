import unittest
from .history import historical
from .experiment import run


class TestHistory(unittest.TestCase):
    data=[['R2_INTENT','0','PRED'],['0','0','CLOSE'],['1','100','HOLD'],['2','200','REST'],
          ['3','300','OPEN'],['4','400','OPEN'],['5','500','STOP']]
    events=[dict(seq=0,playback_ms=0,command='CLOSE'),dict(seq=1,playback_ms=300,command='OPEN')]

    def test_heartbeat_and_stop(self):
        frames=tuple(historical(self.data,self.events))
        for mode in 'RT':
            result=run(frames,mode)
            self.assertEqual(2,result['summary']['commands'])
            self.assertEqual('STOP',result['summary']['reason'])
            self.assertEqual(500,result['summary']['first_ms'])
            self.assertIsNone(result['frames'][22]['target'])
            self.assertIsNone(result['frames'][-1]['measured'])

    def test_missing_duplicate_wrong_decision(self):
        for data,events in [(self.data[:-1],self.events),(self.data,self.events*2),
                            (self.data,self.events[1:]),(self.data[:2]+self.data[3:],self.events),
                            (self.data,[self.events[0],dict(self.events[1],command='CLOSE')])]:
            with self.assertRaises(ValueError):
                tuple(historical(data,events))
