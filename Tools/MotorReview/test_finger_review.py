import unittest
from finger_review import blocks, intervals, METHODS


class Controls(unittest.TestCase):
    def setUp(self):
        self.y=list(range(5))*15
        self.choices=dict.fromkeys(METHODS,self.y)

    def test_chance_and_paired(self):
        self.choices["posterior_evoked"]=[0]*75
        row=blocks(self.y,self.choices)
        result=intervals([row,row],draws=100)
        self.assertEqual(result["rates"]["posterior_evoked"]["balanced_accuracy"],.2)
        self.assertEqual(result["paired_delta"]["precue"]["ci95"],[0,0])
        self.assertEqual(result["paired_delta"]["posterior_evoked"]["ci95"],[.8,.8])

    def test_same_order(self):
        for k in METHODS:
            self.choices[k]=self.y[:45]+[0]*30
        row=blocks(self.y,self.choices)
        x=intervals([row],draws=200)
        self.assertEqual(x,intervals([row],draws=200))
        self.assertEqual(x["paired_delta"]["precue"]["ci95"],[0,0])

    def test_bad_cues(self):
        for y in ([1]*75,self.y[:-5],self.y[:-1]+[False]):
            with self.assertRaises(ValueError):
                blocks(y,self.choices)

    def test_missing_control(self):
        with self.assertRaises(ValueError):
            blocks(self.y,dict(spatial=self.y,precue=self.y))
