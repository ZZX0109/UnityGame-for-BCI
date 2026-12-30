from pathlib import Path
from subprocess import check_output
here=Path(__file__).resolve().parent
dual=here.parent/'Dual'
opt=here.parent/'Opt'
def git(*a):
 return check_output(['git',*a],cwd=dual)
sha=git('rev-parse','790bd024').decode().strip()
paths=git('diff','--name-only','2bba391b',sha,'--','Assets/VirtualHand/Experiments/R6').decode().splitlines()
assert not (opt/'Temp/UnityLockfile').exists()
for p in paths:
 dest=opt/p
 if p.endswith('DualPanel.cs'):assert dest.read_bytes().replace(b'\r\n',b'\n')==git('show','2bba391b:'+p).replace(b'\r\n',b'\n')
 else:assert not dest.exists() and '/B' in p
for p in paths:(opt/p).write_bytes(git('show',sha+':'+p))
(here/'pathsN.txt').write_text('\n'.join(paths)+'\n')
print(sha,len(paths))
