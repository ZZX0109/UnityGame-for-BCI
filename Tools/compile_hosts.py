"""Optional, read-only compile check against individual already-built Unity hosts."""
from pathlib import Path
import subprocess,sys,hashlib
root=Path(__file__).resolve().parents[1]
project=Path(sys.argv[1]).resolve()
hosts=Path(sys.argv[2]).resolve()
csc=Path(sys.argv[3])/'Data/DotNetSdkRoslyn/csc.dll'
temp=root/'.local/hosts'
temp.mkdir(parents=True,exist_ok=True)
rsp=next((project/'Library/Bee/artifacts').glob('*/Assembly-CSharp.rsp'))
lines=[s for s in rsp.read_text(encoding='utf-8-sig').splitlines() if s.startswith(('-r:','-define:','-langversion:','-nostdlib','-target:'))]
out=[]
for folder,symbol,names in [
    ('r2h','GLOVE',['UpperLimb.Core','VirtualHand.RehabGlove','VirtualHand.Runtime']),
    ('eye1214','GAZE',['EyeTracking']),
    ('r2e','EEG',['VirtualHand.Runtime']),
    ('r2d','GRASP',['VirtualHand.Runtime']),
    ('r2r','FEEDBACK',[]),
]:
    host=hosts/folder/'UnityGame-for-BCI'
    deps=[host/'Library/ScriptAssemblies'/('Neuralife.'+n+'.dll') for n in names]
    args=lines+[f'-define:SDK04_{symbol}',f'-out:"{temp/symbol}.dll"','-nologo',
                *[f'-r:"{d}"' for d in deps],f'"{root}/Examples/HostBindings.cs"']
    response=temp/(symbol+'.rsp')
    response.write_text('\n'.join(args),encoding='utf8')
    run=subprocess.run(['dotnet','--roll-forward','Major',csc,'@'+str(response)],cwd=project)
    hashes=[d.name+'='+hashlib.sha256(d.read_bytes()).hexdigest() for d in deps]
    out.append(('FAIL ' if run.returncode else 'PASS ')+symbol+' '+' '.join(hashes))
(root/'Evidence/hosts.txt').write_text('\n'.join(s.rstrip() for s in out)+'\n',encoding='utf8')
print('\n'.join(s.split('=')[0] for s in out))
if any(s.startswith('FAIL') for s in out): raise SystemExit(1)
