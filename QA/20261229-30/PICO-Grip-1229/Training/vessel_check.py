"""Off-device check. Pinned C# and actual test methods, console entry + Vector3 shim."""
from build_patch import *
import os,re,shutil,sys
out=here/('vessel-'+datetime.now().strftime('%H%M%S-%f'));out.mkdir()
print(out,flush=True)
files=[p for p in original if p.startswith(interaction)]
net=Path(os.environ['WINDIR'])/'Microsoft.NET/Framework64/v4.0.30319'
sdk=Path(os.environ['ProgramFiles'])/'dotnet/sdk'
compiler=max(sdk.glob('*/Roslyn/bincore/csc.dll'),key=lambda x:tuple(map(int,x.parents[2].name.split('.'))))
cmd=['dotnet',str(compiler),'/noconfig','/nostdlib','/nologo','/langversion:latest','/target:exe','/out:check.exe']+['/reference:'+str(net/(dll+'.dll')) for dll in ('mscorlib','System','System.Core')]
nunit=next((qa/'Library/PackageCache').glob('com.unity.ext.nunit@*/net35/unity-custom/nunit.framework.dll'))
def block(s,start):
 i=s.index(start);j=s.index('{',i);d=0
 for k in range(j,len(s)):
  d+=(s[k]=='{')-(s[k]=='}')
  if d==0:return s[i:k+1]
 raise ValueError(start)
def save(name,code):
 (work/name).write_text(code,encoding='utf8',newline='\n')
def check(work):
 shutil.copyfile(nunit,work/nunit.name)
 srcs=[p.name for p in sorted(work.glob('*.cs'))]
 build=sp.run(cmd+['/reference:'+nunit.name]+srcs,cwd=work,stdout=sp.PIPE,stderr=sp.STDOUT)
 (work/'compile.log').write_bytes(build.stdout)
 if build.returncode: print(build.stdout.decode('utf8','replace')[:2500]);sys.exit(2)
 run=sp.run([work/'check.exe'],cwd=work,stdout=sp.PIPE,stderr=sp.STDOUT)
 (work/'run.log').write_bytes(run.stdout)
 print(run.stdout.decode('utf8','replace')[-1900:])
 if run.returncode:sys.exit(3)
shim=(here/'Shim.cs').read_text(encoding='utf-8-sig')
for key,sources in [('before',original),('after',changed)]:
 work=out/key
 work.mkdir()
 for p in files:save(Path(p).name,sources[p])
 save('Shim.cs','using System;\n'+shim[shim.index('namespace UnityEngine'):shim.index('namespace Training')])
 host=sources[runtime+'Integration/VirtualHandHost.cs']
 disp=block(host,'public void ConfigureVesselContinuation(') if key=='after' else ''
 host='\n'.join(next(x for x in host.splitlines() if token in x) for token in ['readonly BimanualGraspCoordinator _grasps','readonly FingerContactStateMachine _contacts'])+'\n'+block(host,'internal void UseColliderSurfaceContacts(')+'\n'+disp
 use='ConfigureVesselContinuation(true);' if key=='after' else ''
 assert_owner='true' if key=='after' else 'false'
 save('AProbe.cs',r'''using System;
using System.Linq;
using System.IO;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Tests;
using UnityEngine;
using NUnit.Framework;
class Probe {
object AttachedTrackedSource=>null;
@HOST@
int step;
bool Sample(int id,int mask,FingerContactHand h,StreamWriter log){
 step++;
 for(int j=0;j<5;j++){
  var s=new FingerContactSample{
   Time=step*.01,Hand=h,Finger=(FingerContactFinger)j,ObjectId=id,
   Normal=j==0?Vector3.right:Vector3.right*(-1),Valid=true,
   SignedDistance=(mask&(1<<j))==0?.004f:0f,
   TruthSource=FingerContactTruthSource.InferredContact
  };
  _contacts.Step(s);
 }
 var evts=_contacts.DrainEvents();
 var edges=_grasps.ConsumeAuthorizedFrame(evts);
 bool held=_grasps.TryGetOwner(id,out var owner) && owner==h;
 log.WriteLine(string.Join(",",id,h,step,mask,string.Join("+",evts.Select(x=>x.Type)),string.Join("+",edges.Select(x=>x.Type)),held));
 return held;
}
int Switch(int id,FingerContactHand h,int finger,bool overlap, StreamWriter log){
 UseColliderSurfaceContacts();
 @ENABLE@
 int mask=1|(1<<finger);
 Assert.IsFalse(Sample(id,3,h,log));
 Assert.IsTrue(Sample(id,3,h,log));
 if(overlap){Assert.IsTrue(Sample(id,mask|2,h,log));Assert.IsTrue(Sample(id,mask|2,h,log));}
 Assert.IsTrue(Sample(id,mask,h,log));
 bool held=Sample(id,mask,h,log);
 Assert.AreEqual(@EXPECTED@,held);
 Sample(id,0,h,log);Assert.IsFalse(Sample(id,0,h,log));
 return held?1:0;
}
static void Test(Type t){
 int count=0,bad=0;
 var methods=t.GetMethods();
 foreach(var m in methods){
  var args=m.GetCustomAttributes(typeof(TestCaseAttribute),true).Cast<TestCaseAttribute>().Select(c=>c.Arguments).ToList();
  if(m.IsDefined(typeof(TestAttribute),true))args.Add(new object[0]);
  foreach(var a in args){
   count++;
   var obj=Activator.CreateInstance(t);
   var n=m.Name+"("+string.Join("+",a)+")";
   try{
    foreach(var s in methods.Where(x=>x.IsDefined(typeof(SetUpAttribute),true)))s.Invoke(obj,null);
    m.Invoke(obj,a);
    Console.WriteLine("PASS "+n);
   }catch(Exception e){Console.WriteLine("FAIL "+n+": "+(e.InnerException??e));bad++;}
  }
 }
 Console.WriteLine(t.Name+" checked "+count+" failures "+bad);
 if(count==0||bad!=0)Environment.ExitCode=4;
}
static void Main(){
 int n=0,held=0;
 using(var log=new StreamWriter("ownership.csv")){
  log.WriteLine("id,hand,step,mask,events,edges,held");
  foreach(int id in new[]{1,2})
  foreach(var h in new[]{FingerContactHand.Left,FingerContactHand.Right})
  foreach(int f in new[]{2,3,4})
  foreach(bool overlap in new[]{false,true}){
   n++;
   held+=new Probe().Switch(id,h,f,overlap,log);
  }
 }
 Console.WriteLine("Continuation after transfer "+held+"/"+n);
 Test(typeof(FingerContactStateMachineTests));
 @NEWTESTS@
}
}'''.replace('@HOST@',host).replace('@ENABLE@',use).replace('@EXPECTED@',assert_owner).replace('@NEWTESTS@','Test(typeof(VesselContinuationTests));' if key=='after' else ''))
 save('FingerContactStateMachineTests.cs',read('Assets/VirtualHand/Tests/FingerContactStateMachineTests.cs'))
 if key=='after':save('VesselContinuationTests.cs',changed[test])
 save('manifest.json',json.dumps({'base':a,'source':{p.name:hashlib.sha256(p.read_bytes()).hexdigest() for p in work.glob('*.cs')}},indent=2))
 check(work)

