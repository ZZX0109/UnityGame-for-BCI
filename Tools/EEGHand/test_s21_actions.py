"""Integration negative tests using the exact exported replay and tick files.
Run python Tools/EEGHand/test_s21_actions.py EVIDENCE TICK_DIR
"""
import subprocess
from pathlib import Path
import sys
import tempfile
import shutil

def verify_ticks(root,source):
    with tempfile.TemporaryDirectory() as work:
        dest=Path(work)
        shutil.copyfile(source/'R10.ndjson',dest/'R10.ndjson')
        r09=(source/'R09.ndjson').read_bytes().splitlines(keepends=True)
        for case,rows,success in [('clean',r09,True),('extra',r09[:2]+r09[1:],False),
                         ('missing',r09[:1]+r09[2:],False),('duplicate',r09[:2]+[r09[1]]+r09[3:],False),
                         ('out of order',r09[:1]+r09[2:3]+r09[1:2]+r09[3:],False)]:
            (dest/'R09.ndjson').write_bytes(b''.join(rows))
            result=subprocess.run([sys.executable,str(Path(__file__).with_name('s21_actions.py')),
                                   str(root),str(dest)],capture_output=True)
            if success:
                if result.returncode:raise RuntimeError(result.stderr)
                good=(dest/'causal.csv').read_bytes()
            elif not result.returncode or b'ValueError: R09:' not in result.stderr:
                raise ValueError(case,result.stderr)
            if (dest/'causal.csv').read_bytes()!=good:raise ValueError('prior result changed')
            print('PASS',case)

if __name__=='__main__':verify_ticks(*map(Path,sys.argv[1:]))
