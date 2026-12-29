"""Run the original R6 solver on paired toe vs follow conditions, in a new directory."""
import hashlib
import json
import platform
import sys
from importlib.metadata import version
from pathlib import Path
from .common import ROOT,require,save,table


def suite(out):
    sys.path.insert(0,str(ROOT/'Tools/R6'))
    from corner_study import single
    from cradle import worker
    from trial import revision
    require(not out.is_relative_to(ROOT),'external_only')
    out.mkdir()
    cfg={cond:['toe','follow'] for cond in ['slick','reduced']}
    h=hashlib.sha256(json.dumps(cfg,sort_keys=True).encode()).hexdigest()
    sha=revision()
    save(out/'version.json',dict(sha=sha,python=platform.python_version(),numpy=version('numpy'),
                                  pybullet=version('pybullet'),config=cfg))
    rows=[]
    for seed in [132056,132134,132004,131008,131013,131039,131000,131001,131002,131003,131004]:
        worker((out,seed,sha,cfg,h,single))
        for pair in json.loads((out/f'{seed}.json').read_text())['rows']:
            rows.extend(pair)
    table(out/'pairs.csv',rows)
    print(len(rows),'individual records')


if __name__=='__main__':
    suite(Path(sys.argv[1]).resolve())
