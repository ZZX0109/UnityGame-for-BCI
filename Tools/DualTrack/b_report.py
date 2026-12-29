"""Rebuildable local results viewer. Only allow-listed aggregate and synthetic fields."""
import csv
import json
from pathlib import Path
import sys
from .common import ROOT, require


def viewer(base,out,extra=None):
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
    if extra is not None:
        def fields(path,n,keys):
            with (extra/path).open(encoding='utf-8-sig') as f:
                data=[{k:r[k] for k in keys.split()} for r in csv.DictReader(f)]
            require(len(data)==n and all(not any(c in v for c in '<>&"') for r in data for v in r.values()),'invalid_summary')
            return data
        report.update(follow=fields('observed/trials.csv',510,
                      'group strength policy complete assist_ms seed first_ms failure slip_mm'),
            offsets=fields('mount/mount_groups.csv',4,'split condition clash paths false_touch missed tested gap_mm strap_mm'),
            grid=fields('grid/palm.csv',3150,'gesture method frame x_mm z_mm reference tested false_touch missed nonconverged'))
    html=Path(__file__).with_name('b_review.html').read_text(encoding='utf8')
    out.write_text(html.replace('/*DATA*/',json.dumps(report,ensure_ascii=False,allow_nan=False,
        separators=(',',':')).replace('<',r'\u003c')),encoding='utf8')


if __name__=='__main__':
    viewer(*map(Path,sys.argv[1:]))
