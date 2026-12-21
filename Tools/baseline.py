"""Read only the named source trees. No firmware, private data or SDK needed."""
import json, os, subprocess, sys, pathlib, hashlib
P=pathlib.Path
root=P(__file__).resolve().parents[1]
work=P(sys.argv[1])
dest=root/'.local'/'baseline'
dest.mkdir(parents=True,exist_ok=True)
names=['eye1214','r2p','r2d','r2e','r2r','r2h','r2v']
def git(d,*args):
    return subprocess.check_output(['git','-C',d,*args],text=True,encoding="utf-8").strip()
info=[]
for name in names:
    d=work/name/'UnityGame-for-BCI'
    status=git(d,'status','--porcelain')
    files=git(d,'ls-files').splitlines()
    info.append(dict(branch=git(d,'branch','--show-current'),sha=git(d,'rev-parse','HEAD'),
        changes=len(status.splitlines()),onlyUntrackedEvidence=bool(status) and all(s.startswith('?? evidence/') for s in status.splitlines()),
        testFiles=sum('test' in s.lower() and s.endswith(('.cs','.py')) for s in files),
        sdkManifests=[s for s in files if s.endswith('package.json') and 'neuralife' in s.lower()]))
desktop=work/'r2d/UnityGame-for-BCI'
ref=desktop/'Assets/VirtualHand/Scripts/Runtime/R2Replay.cs'
(dest/'old.csproj').write_text(f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><TargetFramework>net10.0</TargetFramework><OutputType>Exe</OutputType></PropertyGroup>
  <ItemGroup><Compile Include="{ref}" Link="R2Replay.cs"/></ItemGroup>
</Project>""")
(dest/'Main.cs').write_text("""
using System;
using Neuralife.VirtualHand;
class Program {
 static void Main(string[] args) {
  foreach(var file in args) {
   var reader=new R2Replay();
   reader.Begin(-1,0,file);
   foreach(var t in new double[]{0,.101,.201,.301,.401}){
    var closed=reader.Advance(t);
    Console.WriteLine($"sample {reader.Source},{reader.Command},{closed}");
   }
  }
 }
}
// The supplied absolute fixture never uses the streaming-assets fallback.
namespace UnityEngine { static class Application { public static string streamingAssetsPath => throw new Exception(); } }
""")
fixture=root/'Examples/intent.csv'
bad=dest/'duplicate.csv'
bad.write_text(fixture.read_text().replace('2,200','1,200'))
stdout=subprocess.check_output(['dotnet','run','--project',str(dest/'old.csproj'),'--',str(fixture),str(bad)],text=True)
rows=[s[7:] for s in stdout.splitlines() if s.startswith("sample ")]
assert len(rows)==10 and rows[1]=='PRED,CLOSE,True' and rows[5]=='PRED,STOP,False',rows
result=dict(trees=info,fixtureSha256=hashlib.sha256(fixture.read_bytes()).hexdigest(),legacyValid=rows[:5],legacyDuplicate=rows[5:],provider='R2Replay.Begin/Advance',unityReferencesInReplay='UnityEngine.Application.streamingAssetsPath')
(root/'Evidence/baseline.json').write_text(json.dumps(result,indent=2)+'\n')
print(rows)
