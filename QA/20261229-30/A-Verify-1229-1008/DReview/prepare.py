"""Read-only source review; write selected copies and reports only under DReview."""
import csv,hashlib,subprocess,re,json,uuid
from pathlib import Path
here=Path(__file__).resolve().parent
opt=here.parents[1]/'Opt'
d=opt.parent/'GooseD'
bare='Assets/VirtualHand/Experiments/BareHandFreedom/'
base='71da17f29f2a0d90ef6614ad9d1637a9a5cf5ef6'
def git(root,*args): return subprocess.check_output(['git','--no-optional-locks','-c','core.quotepath=false',*args],cwd=root)
def sha(payload):return hashlib.sha256(payload).hexdigest()
def read(p):return (d/(bare+p+'.cs')).read_text(encoding='utf-8-sig')
def between(s,start,end):
 i=s.index(start)
 return s[i:s.index(end,i)]
def guid(blob):
 m=re.search(rb'(?m)^guid:\s*([a-f0-9]{32})',blob)
 return m[1].decode() if m else ''
def inspect():
 revision=git(d,'rev-parse','HEAD').decode().strip()
 selected={}
 for name in (here.parent/'pathsD.txt').read_text().splitlines():
  assert name.startswith(('Assets/GooseCove/','Tools/GooseCove/')) or name=='Assets/GooseCove.meta'
  selected[name]=(d/name).read_bytes()
 for name in ['Assets/GooseCove/Breakfast.meta',*('Tools/GooseCove/'+s for s in [
    'ClassicAdapter.md','Docking.md','breakfast_report.py','tests/BreakfastChecks.cs','tests/DockChecks.cs','tests/check-desktop.ps1','tests/test_breakfast_report.py'])]:
  if (d/name).is_file():selected[name]=(d/name).read_bytes()
 for path in (d/'Assets/GooseCove/Breakfast').rglob('*'):
  name=path.relative_to(d).as_posix()
  if path.is_file() and path.suffix in ['.cs','.asmdef','.shader','.meta'] and not name.endswith('.unity.meta'):
   selected[name]=path.read_bytes()
 assert all(p.endswith('.meta') or p+'.meta' in selected for p in selected if p.startswith('Assets/')), [p for p in selected if not p.endswith('.meta') and p+'.meta' not in selected and p.startswith('Assets/')]
 source=bare+'BareHandTrackingSource.cs'
 a=(opt/source).read_bytes()
 tracking=a.decode().replace('        const double MaxFrameAgeS','        internal const double MaxFrameAgeS').replace('        bool _reportedLeft;', '''        // Unity callback receipt time, never the device capture time.
        internal double DynamicAt { get; private set; } = -1;
        bool _reportedLeft;''').replace('            LeftFresh=RightFresh=false;', '            LeftFresh=RightFresh=false;\n            DynamicAt=-1;').replace('            double now = Time.realtimeSinceStartupAsDouble;\n            ReadHand(', '            double now = DynamicAt = Time.realtimeSinceStartupAsDouble;\n            ReadHand(')
 assert tracking.replace('\r','')==read('BareHandTrackingSource').replace('\r','')
 selected[source]=(d/source).read_bytes()
 # Isolate only the geometry-only W02 host. The D branch's daily suite, global XR, input routing and display are not imported.
 host=read('TrackedDesk')
 prop=read('TrackedTaskRules')
 display=read('HandDisplayContacts')
 frame=read('BareHandContactCheck')
 proxy=read('W02SphereGrip')
 pocket=between(host,'        internal sealed class Contact','        readonly List<Contact> objects=')
 desk=between(host,'        internal float TablePush','        internal float NearestGap')
 recent=between(host,'        internal static bool Recent','        public void Step')
 size=between(display,'        static readonly float[] Radii','        struct Capsule')
 box=between(display,'        internal static float BoxGap','        // Solve in tracking space')
 model=between(prop,'    internal class BilateralProp','    /// <summary>The five-task')
 code='''// W02 contact subset for the standalone Goose Cove sensor. No D task suite or XR routing.
using System;
using UnityEngine;
using UnityEngine.UI;
using Neuralife.VirtualHand.Interaction;
using Neuralife.VirtualHand.Interaction.Grasp;
using Neuralife.VirtualHand.Interaction.Grasp.Physics;

namespace Neuralife.VirtualHand.TrackedTasks
{
    internal enum SeatedHandSide { Left,Right }
'''+model+'''    internal static class SphereGeometry
    {
'''+size+box+'''    }

    internal sealed class TrackedDesk
    {
        readonly BoxCollider desk;
        internal TrackedDesk(BoxCollider table) => desk=table;
'''+desk+recent+pocket+'''    }
}
'''
 code=code.replace('HandDisplayContacts.', 'SphereGeometry.')
 defs=between(frame,'        internal static void ReadPhalanges','        Vector3 rest;')+between(frame,'        internal static bool Timely','        void Probe(')
 proxy=proxy.replace('        public W02SphereGrip(BoxCollider table)',defs.replace('HandDisplayContacts.','SphereGeometry.')+'\n        public W02SphereGrip(BoxCollider table)').replace('BareHandContactCheck.','').replace('            desk.Dispose();\n','')
 proxy=proxy.replace('Center(', 'PadCenter(')
 assert 'TrackedTasks.SeatedHandSide' in proxy
 fixture=read('Tests/W02SphereGripTests').replace('HandDisplayContacts.PadRadius','TrackedTasks.SphereGeometry.PadRadius')
 for name,s in [('TrackedDesk',code),('W02SphereGrip',proxy),('Tests/W02SphereGripTests',fixture)]:
  path=bare+name+'.cs'
  selected[path]=('\n'.join(x.rstrip() for x in s.splitlines()).strip()+'\n').encode()
  selected[path+'.meta']=(d/(path+'.meta')).read_bytes()
 existing={}
 for path in (opt/'Assets').rglob('*.meta'):
  if path.is_file():
   value=guid(path.read_bytes())
   if value:existing[value]=path.relative_to(opt).as_posix()
 remap=[]
 for name,data in selected.items():
  if not name.endswith('.meta'):continue
  old=guid(data)
  assert old,name
  if old in existing:
   for other,content in selected.items():
    if other!=name: assert old.encode() not in content,(name,other)
   # No serialized reference to this GUID in selected game files. Map only the imported meta.
   new=uuid.uuid5(uuid.NAMESPACE_URL,'neuralife/opt/goose/'+name+'/'+old).hex
   assert new not in existing
   selected[name]=data.replace(old.encode(),new.encode())
   remap.append((name,existing[old],old,new))
   old=new
  existing[old]=name
 print('Source',revision,'files',len(selected),'remap',remap)
 (here/'remap.json').write_text(json.dumps(remap,indent=2))
 rows=[]
 for name,data in sorted(selected.items()):
  if name.endswith('.meta'):data=re.sub(rb'(?m)[ \t]+(?=\r?$)',b'',data)
  dest=here/'candidate'/name
  dest.parent.mkdir(parents=True,exist_ok=True)
  dest.write_bytes(data)
  before=sha(a) if name==source else ''
  assert name==source or not (opt/name).exists(),name
  src=sha((d/name).read_bytes())
  rows.append([name,before,src,sha(data)])
 with (here/'manifest.csv').open('w',encoding='utf-8',newline='') as out:
  writer=csv.writer(out);writer.writerow(['path','optBefore','gooseSource','candidate']);writer.writerows(rows)
 (here/'paths.txt').write_text('\n'.join(r[0] for r in rows)+'\n',encoding='utf8')
 (here/'source.txt').write_bytes(revision.encode()+b'\n'+git(d,'status','--short','--branch','--untracked-files=all','--','Assets/GooseCove','Tools/GooseCove',bare))
if __name__=='__main__':inspect()
