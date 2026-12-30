from pathlib import Path
import uuid,subprocess
ev=Path(__file__).resolve().parents[1]
opt=ev.parent/'Opt'
assert (ev/'shapeBase/tests.xml').exists() and (ev/'shapeBase/exit.txt').exists() and not (opt/'Temp/UnityLockfile').exists()
assert subprocess.check_output(['git','branch','--show-current'],cwd=opt).strip()==b'optimization/hands-unified-1228'
subprocess.check_call(['git','merge-base','--is-ancestor','9ab250a301fdb479af8dbe2d14fbcef601740790','HEAD'],cwd=opt)
p=opt/'Assets/VirtualHand/Tests/PlayMode/TallVesselChecks.cs'
assert p.parent.is_dir() and not p.exists() and not Path(str(p)+'.meta').exists()
p.write_bytes((ev/'Pending/TallCheck.cs.txt').read_bytes())
Path(str(p)+'.meta').write_text('fileFormatVersion: 2\nguid: '+uuid.uuid4().hex+'\n',encoding='utf8',newline='\n')
