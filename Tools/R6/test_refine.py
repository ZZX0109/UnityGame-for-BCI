import unittest
import numpy as np
from gain_net import noncommand


class RefineTests(unittest.TestCase):
    def test_all_transitions(self):
        a, b = np.indices((8, 8))
        out = noncommand(a, b)
        for k in [0, 1, 2, 7]:
            np.testing.assert_array_equal(a == k, out == k)
        np.testing.assert_array_equal(out[3:7, 3:7], b[3:7, 3:7])
