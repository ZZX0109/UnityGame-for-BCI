from pathlib import Path
import sys, shutil, subprocess, hashlib
ev=Path(__file__).resolve().parent
opt=ev.parent/'Opt'
assert not (opt/'Temp/UnityLockfile').exists()
batch=ev/sys.argv[1]
assert (batch/'tests.xml').exists()
dest=batch/'generated'
assert not dest.exists()
before=(batch/'status.txt').read_text(encoding='utf-8-sig')
assert subprocess.check_output(['git','rev-parse','HEAD'],cwd=opt).decode().strip()==(batch/'base.txt').read_text(encoding='utf-8-sig').strip()
mod=subprocess.check_output(['git','diff','--name-only','-z','HEAD'],cwd=opt).decode().split('\x00')
for name in mod:
 if not (name.startswith(('Assets/VirtualHand/Exports/ElenaSkeleton/','Assets/VirtualHand/evidence/GLM-H05-020-')) or name in ('Assets/VirtualHand/Scenes/Diagnostics/HandJointLab.unity','evidence/CODEX-H12-005/Keyboard-metrics-example.synthetic.json')):continue
 assert name not in before and name in (batch/'after.txt').read_text(encoding='utf-8-sig')
 p=opt/name
 assert (batch/'status.txt').stat().st_mtime-1 <= p.stat().st_mtime <= (batch/'after.txt').stat().st_mtime+1
 q=dest/name
 q.parent.mkdir(exist_ok=True,parents=True)
 shutil.copy2(p,q)
 assert q.read_bytes()==p.read_bytes()
 data=subprocess.check_output(['git','cat-file','blob','HEAD:'+name],cwd=opt)
 assert data and not data.startswith(b'version https://git-lfs.')
 p.write_bytes(data)
 print(name,hashlib.sha256(q.read_bytes()).hexdigest())
