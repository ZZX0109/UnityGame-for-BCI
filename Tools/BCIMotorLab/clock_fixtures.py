"""Generated test streams only. Recorded-format inputs end before any model decision."""
from fractions import Fraction

import numpy as np

from .decoder import Model
from .ofner_gdf import EEG, FS
from .protocol import decode
from .sources import arrays


def terminal_cases():
    # Cross decoder block boundaries in the input reader as well. Include
    # half-ms ties both before and after an odd number of full 125 ms blocks.
    data = np.random.default_rng(1301).normal(size=(3*64,len(EEG)))
    for lost in (False,True):
        for n in range(1,len(data)+1):
            valid = np.ones(n,bool)
            valid[-1] = not lost
            source = arrays(data[:n],valid,FS,EEG,"recorded",size=37)
            rows = list(decode(source,"recorded",Model("M1",None),show_scope=True,session="test-only"))
            expected = round(Fraction(n*1000,FS)) + int(not lost and n%64==0)
            reason = "invalid_signal" if lost else "end"
            assert rows[-1]["reason"]==reason and rows[-1]["tMs"]==expected
            yield reason,n,rows
