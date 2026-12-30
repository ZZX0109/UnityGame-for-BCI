from pathlib import Path
import uuid,subprocess
ev=Path(__file__).resolve().parents[1]
opt=ev.parent/'Opt'
assert (ev/'playFull/tests.xml').exists() and (ev/'playFull/exit.txt').exists() and not (opt/'Temp/UnityLockfile').exists()
assert subprocess.check_output(['git','branch','--show-current'],cwd=opt).strip()==b'optimization/hands-unified-1228'
assert subprocess.check_output(['git','rev-parse','HEAD'],cwd=opt).strip()==b'9ab250a301fdb479af8dbe2d14fbcef601740790'
helper=opt/'Tools/Integration/prepare_exchange.py'
assert not helper.exists()
items={opt/'Assets/VirtualHand/Tests/PlayMode/R19/ExchangeReplayChecks.cs':ev/'Pending/ReplayChecks.cs.txt',
       opt/'Assets/VirtualHand/Tests/PlayMode/KitchenHullCheck.cs':ev/'Kitchen/HullCheck.cs.txt'}
for p in items:
 assert p.parent.is_dir() and not p.exists() and not Path(str(p)+'.meta').exists()
helper.write_bytes((ev/'Pending/prepare_exchange.py').read_bytes())
for p,src in items.items():
 p.write_bytes(src.read_bytes())
 Path(str(p)+'.meta').write_text('fileFormatVersion: 2\nguid: '+uuid.uuid4().hex+'\n',encoding='utf8',newline='\n')
 print(p)
