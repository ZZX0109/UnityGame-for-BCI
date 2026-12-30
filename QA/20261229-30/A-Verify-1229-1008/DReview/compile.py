"""Compiler-only read-only Opt references; no editor invocation or generated source writes into Opt."""
from prepare import *
root=here/'candidate'
bee=opt/'Library/Bee/artifacts/1900b0aE.dag'
unity=Path('D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Data')
out=here/'compiler'
out.mkdir(exist_ok=True)
name='Neuralife.VirtualHand.BareHandFreedom'
goose='Neuralife.GooseCove'
def compile(assembly,raw,src,extra):
 rsp=bee/(raw+'.rsp')
 lines=[]
 for line in rsp.read_text(encoding='utf-8-sig').splitlines():
  if line.startswith(('-out:', '-refout:', '-analyzer:', '/additionalfile:', '"Assets/', '"Packages/')):continue
  if line.startswith('-r:"'):
   path=Path(line[4:-1])
   if not path.is_absolute(): path=opt/path
   if path.name==name+'.ref.dll': continue
   line='-r:"'+path.as_posix()+'"'
  assert line.startswith(('-','/')),line
  lines.append(line)
 lines+=['-out:"'+assembly+'.dll"']
 lines+=['-r:"'+a+'.dll"'for a in extra]
 lines+=['"'+p.as_posix()+'"'for p in src]
 (out/(assembly+'.rsp')).write_text('\n'.join(lines))
 c=subprocess.run([unity/'NetCoreRuntime/dotnet.exe',unity/'DotNetSdkRoslyn/csc.dll','@'+assembly+'.rsp'],cwd=out,stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
 (out/(assembly+'.txt')).write_bytes(c.stdout)
 print(assembly,c.returncode,c.stdout.decode(errors='replace')[:1800])
 return c.returncode
def changed(path):
 return {p.name:p for p in (opt/path).glob('*.cs')}|{p.name:p for p in (root/path).glob('*.cs')}
if __name__=='__main__':
 e=compile(name,name,changed(bare).values(),[])
 e+=compile(name+'.Tests',name+'.Tests',changed(bare+'Tests').values(),[name])
 for path,a,raw,add in [('Runtime',goose,name,[name]),('Editor',goose+'.Editor',name+'.Editor',[name,goose]),('Tests',goose+'.PlayMode',name+'.Tests',[name,goose]),('Breakfast/Runtime',goose+'.Breakfast',name,[]),('Breakfast/Tests',goose+'.Breakfast.PlayMode',name+'.Tests',[goose+'.Breakfast']),('Breakfast/Editor',goose+'.Breakfast.Editor',name+'.Editor',[goose+'.Breakfast'])]:
  e+=compile(a,raw,(root/'Assets/GooseCove'/path).glob('*.cs'),add)
 raise SystemExit(e)
