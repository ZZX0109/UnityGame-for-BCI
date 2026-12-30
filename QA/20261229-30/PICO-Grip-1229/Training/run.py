"""Compile pinned Neuralife methods on Windows .NET Framework. No Unity, XR runtime or devices."""
from pathlib import Path
from datetime import datetime,timezone
import os,sys,subprocess as sp,hashlib,csv,json,re
here=Path(__file__).resolve().parent
root=here.parents[1]
qa=root/'A-Sim-1229'
r='a9814bb930c7aa88d89f58fe5ff11315ec6c12a9'
a='3be97272829c2432a6ebb1cf743b332bb61661af'
out=here/('check-'+datetime.now().strftime('%H%M%S-%f'));out.mkdir()
print(out,flush=True)
module='Assets/VirtualHand/Experiments/BareHandFreedom/'
core='Assets/VirtualHand/Scripts/Runtime/Interaction/'
refs=[]
def git(*args):return sp.check_output(['git','-C',qa,*args])
def read(rev,name):
 src=git('show',rev+':'+name)
 refs.append(dict(sha=rev,path=name,sha256=hashlib.sha256(src).hexdigest()))
 return src.decode('utf-8-sig').replace('\r\n','\n')
def take(s,start,end):
 i=s.index(start)
 return s[i:s.index(end,i+len(start))]
def block(s,start):
 i=s.index(start)
 j=s.index('{',i)
 d=0
 for k in range(j,len(s)):
  d+=(s[k]=='{')-(s[k]=='}')
  if d==0:return s[i:k+1]
 raise ValueError(start)
def save(name,s):
 (out/name).write_text(s,encoding='utf8',newline='\n')
def unit(s):return re.sub(r'///.*','',s).strip()
def xr(project,version):
 f=root/project/'Library/PackageCache'/('com.unity.xr.hands@'+version)/'Runtime/Enums.cs'
 if not f.is_file():
  f=next(root.glob('*/Library/PackageCache/com.unity.xr.hands@'+version+'/Runtime/Enums.cs'))
 s=f.read_text(encoding='utf-8-sig')
 refs.append(dict(sha='Unity.XR.Hands '+version,path='Runtime/Enums.cs',sha256=hashlib.sha256(f.read_bytes()).hexdigest()))
 return unit(block(s,'public enum XRHandJointID'))+'\npublic static class XRHandJointIDUtility {\n'+\
   next(line for line in s.splitlines() if 'public static int ToIndex(this XRHandJointID' in line)+'\n'+\
   next(line for line in s.splitlines() if 'public static XRHandJointID FromIndex(int' in line)+'\n}'
x1=xr('GooseD','1.4.3');x2=xr('A-Sim-1229','1.4.0')
assert re.sub(r'\s','',x1)==re.sub(r'\s','',x2)
save('XR.cs',x1)
for name in ('FingerContactEvent.cs','FingerContactStateMachine.cs','Grasp/BimanualGraspCoordinator.cs'):
 save(Path(name).name,read(r,core+name))
common='using System.Linq;\nusing TrackedTasks=Training;\nusing System;\nusing UnityEngine;\nusing Neuralife.VirtualHand.Interaction;\nusing Neuralife.VirtualHand.Interaction.Grasp;\n'
for rev,ns in ((r,'Training'),(a,'Adl')):
 f=read(rev,module+'BareHandJointFrame.cs')
 t=read(rev,module+'BareHandTrackingSource.cs')
 snippet=take(f,'internal sealed class BareHandJointFrame','internal FingerAngles GetFingerAngles')+take(f,'internal float PinchDistanceM','internal HandGestureType Classify')+f[f.index('static bool IsFinite(Vector3 v)'):]
 head=common+'namespace '+ns+' {\n'
 body=take(t,'internal const double MaxFrameAgeS','internal bool LoaderActive')
 src='internal sealed class BareHandTrackingSource {\n'+body+block(t,'void ReadHands(')+'\n'+block(t,'internal static void ReadHand(')+'''
 internal void Inject(XRHand left,XRHand right,double time,XRHandSubsystem.UpdateSuccessFlags flags=XRHandSubsystem.UpdateSuccessFlags.Both, XRHandSubsystem.UpdateType update=XRHandSubsystem.UpdateType.Dynamic) {
   if (_subsystem==null) _subsystem=new XRHandSubsystem();
   _subsystem.leftHand=left; _subsystem.rightHand=right; Time.frameCount++; Time.realtimeSinceStartupAsDouble=time;
   ReadHands(_subsystem,flags,update);
 }
}'''
 if ns=='Adl':
  inp=read(a,module+'DailyInput.cs')
  src+='\n'+take(inp,'internal sealed class DailyInput','internal static bool ReadPair')+'}\n'
 else:
  b=read(r,module+'BareHandContactCheck.cs')
  g=read(r,module+'TrackedDesk.cs')
  src+='\ninternal static class Admission {\n'+block(b,'internal sealed class Gate')+'\n'+block(b,'internal static bool Timely(')+'\n'+take(g,'internal static bool Recent(','public void Step(int step')+'\n}\n'
  obs=block(b,'void ContactStep()')
  save('ContactStep.cs',common+'namespace Training {\ninternal sealed partial class Entry {\n'+obs+'\n'+block(b,'internal static bool Timely(')+'\n}\ninternal sealed partial class TrackedDesk {\n'+take(g,'internal static bool Recent(','public void Step(int step')+'\n}\n}')
  partial=take(g,'readonly FingerContactStateMachine fsm=', 'internal bool CrossedSolid(')+take(g,'static bool HasPair(','// One immutable sample')+take(g,'Vector3 load;','readonly bool[,,] outside=')+'readonly bool[,,] outside=new bool[2,5,Probes];\n'
  partial+=block(g,'static float Span(')+'\n'+block(g,'bool Recover(')+'\n'+block(g,'public void ExpireRecovery(')+'\n'+block(g,'public void Resolve(')
  invalid=take(g,'observationTime=time;','bool nearPair=false;')
  fsm=take(g,'for(int j=0;j<5;j++)\n                {\n                    if(transfer','public void Resolve(bool tray)')
  observed=take(g,'double prior=lastObservation[h];','palms[h]=palm;')
  unblock=take(g,'if(min>.006f && min<float.MaxValue)','if(!vessel && min<-.002f)')
  save('Contact.cs',common+'namespace Training {\ninternal sealed partial class Contact {\n'+partial+'\n'+(here/'Sample.fixture').read_text(encoding='utf-8-sig').replace('@OBS@',observed).replace('@INVALID@',invalid).replace('@UNBLOCK@',unblock).replace('@FSM@',fsm)+'\n}\n}')
 save(ns+'.cs',head+src+'\n'+snippet)
save('manifest.json',json.dumps(refs,indent=2))
net=Path(os.environ['WINDIR'])/'Microsoft.NET/Framework64/v4.0.30319'
sdk=Path(os.environ['ProgramFiles'])/'dotnet/sdk'
compiler=max(sdk.glob('*/Roslyn/bincore/csc.dll'),key=lambda x:tuple(map(int,x.parents[2].name.split('.'))))
cmd=['dotnet',str(compiler),'/noconfig','/nostdlib','/nologo','/langversion:latest','/target:exe','/out:check.exe']+['/reference:'+str(net/(dll+'.dll')) for dll in ('mscorlib','System','System.Core')]+[p.name for p in sorted(out.glob('*.cs'))]+[str(here/'Shim.cs'),str(here/'Program.cs')]
build=sp.run(cmd,cwd=out,stdout=sp.PIPE,stderr=sp.STDOUT)
(out/'compile.log').write_bytes(build.stdout)
if build.returncode:print(build.stdout.decode('utf8','replace')[:2800]);sys.exit(2)
run=sp.run([out/'check.exe'],cwd=out,stdout=sp.PIPE,stderr=sp.STDOUT)
(out/'run.log').write_bytes(run.stdout)
print(run.stdout.decode('utf8','replace')[:1800])
if run.returncode:sys.exit(3)
for filename in ['cases.csv','boundaries.csv']:
 with (out/filename).open(encoding='utf-8-sig') as f:rows=list(csv.DictReader(f))
 assert all(x['ok']=='True' for x in rows) and len(rows)>0
 print(filename,len(rows))

sub=out/'AdlOwnership';sub.mkdir()
for name in ('FingerContactEvent.cs','FingerContactStateMachine.cs','Grasp/BimanualGraspCoordinator.cs'):
 save('AdlOwnership/'+Path(name).name,read(a,core+name))
src=read(a,module+'DailyInteraction.cs')
host=read(a,'Assets/VirtualHand/Scripts/Runtime/Integration/VirtualHandHost.cs')
bench=(here/'Adl.fixture').read_text(encoding='utf-8-sig')
for key,code in {
 'HOST':next(x for x in host.splitlines() if 'readonly BimanualGraspCoordinator _grasps' in x),
 'CONTACT':next(x for x in host.splitlines() if 'readonly FingerContactStateMachine _contacts' in x),
 'CONFIG':block(host,'internal void UseColliderSurfaceContacts('),
 'SUPPORTED':block(src,'internal bool Supported('),
 'OPPOSED':next(x for x in src.splitlines() if 'static bool Opposed(' in x)
}.items():bench=bench.replace('@'+key+'@',code)
save('AdlOwnership/Fixture.cs',bench)
shim=(here/'Shim.cs').read_text(encoding='utf-8-sig')
save('AdlOwnership/Shim.cs','using System;\n'+take(shim,'namespace UnityEngine','namespace Training'))
save('manifest.json',json.dumps(refs,indent=2))
cmd2=cmd[:cmd.index('/out:check.exe')+4]+[p.name for p in sorted(sub.glob('*.cs'))]
build=sp.run(cmd2,cwd=sub,stdout=sp.PIPE,stderr=sp.STDOUT)
(sub/'compile.log').write_bytes(build.stdout)
if build.returncode:print(build.stdout.decode('utf8','replace')[:1500]);sys.exit(2)
run=sp.run([sub/'check.exe'],cwd=sub,stdout=sp.PIPE,stderr=sp.STDOUT)
(sub/'run.log').write_bytes(run.stdout)
print(run.stdout.decode('utf8','replace')[:1800])
if run.returncode:sys.exit(3)
print('complete',out.name)

