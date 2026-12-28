"""Independently join synthetic replay traces by trial, frame and source time."""
import argparse
import csv
import json
import math
from pathlib import Path
from verify_record import require


def xyz(row, field, i):
    point = row[field][i]['position']
    return [point[k] for k in 'xyz']


def right(path):
    lines = [json.loads(s) for s in path.read_text(encoding='utf-8-sig').splitlines()]
    require(len(lines) == 480, 'expected 240 input pairs')
    for i in range(0, 480, 2):
        a, b = lines[i:i+2]
        require(a['side'] == 'Left' and b['side'] == 'Right', 'side order')
        require(a['frame'] == b['frame'] == i//2 and a['time'] == b['time'], 'paired frame')
        yield b


def compare(folder):
    data = []
    with (folder / 'shared-g2.csv').open(encoding='utf-8-sig') as f:
        g2 = list(csv.DictReader(f))
    require(len(g2) == 240, 'expected 240 G2 frames')
    for src, hand, cmd in zip(right(folder / 'shared-input.jsonl'),
                              right(folder / 'shared-hand.csv.jsonl'), g2):
        frame = src['frame']
        require(frame == hand['frame'] == int(cmd['frame']), f'frame mismatch {frame}')
        require(src['trial'] == cmd['trial'] == 'shared-240', 'trial')
        require(src['source'] == cmd['source'] == 'SYNTHETIC_CONTACT', 'source')
        require(abs(src['time'] - hand['time']) < 1e-7 and abs(src['time'] - float(cmd['time'])) < 1e-7, 'time')
        require(src['valid'] == hand['valid'] and all(src['valid']), 'mask')
        require(hand['modelVisible'], 'hidden right hand')
        err = max(math.dist(xyz(src, 'tracked', i), xyz(hand, 'tracked', i)) for i in range(26))
        err = max(err, math.dist(xyz(src, 'tracked', 10), [float(cmd['tip_'+k]) for k in 'xyz']))
        require(err < 1e-6, f'input drift {frame}')
        hand_gap = math.dist(xyz(hand, 'model', 5), xyz(hand, 'model', 10)) * 1000
        machine_gap = float(cmd['feedback_mm'])
        require(math.isfinite(hand_gap) and math.isfinite(machine_gap), 'nonfinite response')
        data.append([frame, src['time'], err*1000, hand_gap, machine_gap, cmd['mode']])
    # Independent metrics: skeleton tip distance and surface proxy gap have different zeroes.
    span = [max(a[i] for a in data)-min(a[i] for a in data) for i in (3, 4)]
    require(min(span) > 5, 'no appreciable movement')
    with (folder / 'shared-alignment.csv').open('w', newline='', encoding='utf-8') as out:
        w = csv.writer(out)
        w.writerow(['frame','seconds','source_delta_mm','hand_tip_span_mm','g2_pad_gap_mm','mode'])
        w.writerows(data)
    return dict(source='SYNTHETIC_CONTACT', trial='shared-240', paired=len(data),
                worst_source_delta_mm=max(a[2] for a in data), hand_span_range_mm=span[0],
                g2_gap_range_mm=span[1], actual_B=sum(a[-1]=='B' for a in data))


if __name__ == '__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('folder', type=Path)
    print(json.dumps(compare(ap.parse_args().folder), indent=2))
