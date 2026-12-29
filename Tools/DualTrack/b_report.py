"""Rebuildable local results viewer. Only allow-listed aggregate and synthetic fields."""
import csv
import json
from pathlib import Path
import sys
from .common import ROOT, require


def viewer(base,out):
    require(not out.resolve().is_relative_to(ROOT) and not out.exists(),'new_local_file')
    def rows(path):
        with (base/path).open(encoding='utf-8-sig') as f:
            return list(csv.DictReader(f))
    fit=rows('B2b/static.csv')
    seat=rows('B7seat/reach.csv')
    treatment=rows('B4b/groups.csv')
    hand=rows('B6/per_digit.csv')
    require([len(a) for a in [fit,seat,treatment,hand]]==[2106,300,42,160],'incomplete')
    report=dict(fit=[{k:r[k] for k in ('config','side','size','pose','mechanism','shift_mm','tilt_rad','guide_mm',
                'clearance_mm','human_mm','joints','web_gap_mm','palm_gap_mm','cuff_rest_mm','additional_clash')} for r in fit],
                seat=seat,assist=treatment,hand=hand,
                solver=json.loads((base/'B7mj/summary.json').read_text()),
                faults=rows('B7events/faults.csv'),
                windows=rows('B4b/original_windows.csv'))
    html=Path(__file__).with_name('b_review.html').read_text(encoding='utf8')
    out.write_text(html.replace('/*DATA*/',json.dumps(report,ensure_ascii=False,allow_nan=False,
        separators=(',',':')).replace('<',r'\u003c')),encoding='utf8')


if __name__=='__main__':
    viewer(Path(sys.argv[1]),Path(sys.argv[2]))
