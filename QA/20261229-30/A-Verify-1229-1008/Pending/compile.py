"""Roslyn feedback for draft patches. Read only the editor build's references; write exclusively under this folder."""
from pathlib import Path
import subprocess,sys
d=Path(__file__).resolve().parent
opt=d.parents[1]/'Opt'
stage=d/sys.argv[1];stage.mkdir(exist_ok=False)
cmd=Path("D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Data")
source=opt/'Library/Bee/artifacts/1900b0aE.dag'
dll='Neuralife.VirtualHand.PhysicalGrasp'
contactDll='Neuralife.VirtualHand.ContactGrasp'
runtime='Neuralife.VirtualHand.Runtime'
for name in (runtime,contactDll,dll,'Neuralife.VirtualHand.Tests','Neuralife.VirtualHand.PlayTests'):
 a=[];patches=0
 for line in (source/(name+'.rsp')).read_text(encoding='utf-8-sig').splitlines():
  if line.startswith(('-refout:','-out:')):
   line=line[:line.index('"')+1]+stage.as_posix()+'/'+line.split('/')[-1]
  elif line.startswith('"Assets/') and line.endswith('.cs"'):
   for module in ('sliceRest',):
    repl=d/module/line[1:-1]
    if repl.is_file():
     line='"'+repl.as_posix()+'"'
     patches+=1
     break
  elif line.startswith('-r:') and runtime+'.ref.dll' in line:
   line='-r:"'+(stage/(runtime+'.ref.dll')).as_posix()+'"'
  elif line.startswith('-r:') and contactDll+'.ref.dll' in line:
   line='-r:"'+(stage/(contactDll+'.ref.dll')).as_posix()+'"'
  elif line.startswith('-r:') and dll+'.ref.dll' in line:
   line='-r:"'+(stage/(dll+'.ref.dll')).as_posix()+'"'
  a.append(line)
 if name.endswith('PlayTests') and not (opt/'Assets/VirtualHand/Tests/PlayMode/KitchenHullCheck.cs').exists():a+=['"'+(d/'ReplayChecks.cs.txt').as_posix()+'"']+['"'+(d.parent/'Kitchen/HullCheck.cs.txt').as_posix()+'"']
 if name.endswith('PlayTests') and not any('TallVesselChecks.cs' in l for l in a):a.append(chr(34)+(d/'TallCheck.cs.txt').as_posix()+chr(34))
 rsp=stage/(name+'.rsp')
 assert any(l.startswith('-out:"'+stage.as_posix()) for l in a)
 assert all('Library/Bee' not in l for l in a if l.startswith(('-out:','-refout:')))
 rsp.write_text('\n'.join(a),encoding='utf8')
 r=subprocess.run([cmd/'NetCoreRuntime/dotnet.exe',cmd/'DotNetSdkRoslyn/csc.dll','@'+str(rsp)],cwd=opt,stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
 (stage/(name+'.log')).write_bytes(r.stdout)
 print(name,patches,r.returncode)
 if r.returncode:
  print('\n'.join(x for x in r.stdout.decode('utf8','replace').splitlines()if 'error' in x)[:900])
  sys.exit(r.returncode)
