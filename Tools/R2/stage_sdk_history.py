"""Copy verified historical display assets only. No raw data or Unity project merge."""
import hashlib
import json
from pathlib import Path
import sys


def stage(root, dest):
    dest.mkdir(exist_ok=False)
    for n in (9, 10):
        base = root/f'run{n}'
        proof = json.loads((base/'reconcile.json').read_text())
        if proof.get('status') != 'PASS' or proof.get('unity_matches') != 18:
            raise ValueError('Incomplete source-clock reconciliation')
        folder = base/'export'
        data = (folder/'PRED/PourMilk.csv').read_bytes()
        m = json.loads((folder/'provenance.json').read_text())
        if m['subject'] != 'S02' or int(m['run']) != n or len(m['decisions']) != 18:
            raise ValueError('Wrong subject or run')
        valid = {(int(t), c) for _,t,c in (line.split(',') for line in data.decode('ascii').splitlines()[1:])}
        if any((d['playback_ms'], d['command']) not in valid for d in m['decisions']):
            raise ValueError('Missing source event')
        m['timeline_sha256'] = hashlib.sha256(data).hexdigest()
        (dest/f'R{n:02}.csv').write_bytes(data)
        (dest/f'R{n:02}.json').write_text(json.dumps(m, indent=2),encoding='utf-8')


if __name__=='__main__':
    stage(*map(Path,sys.argv[1:]))
