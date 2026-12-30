from pathlib import Path
import subprocess, csv, hashlib, datetime
here=Path(__file__).resolve().parent
root=here.parents[1]
opt=root/'Opt'
src=root/'E50'
base='3d60510de42f127a434c796092aea009914dd78c'
rev='c44286101e4cb3db3f7aa78d3b2ebaf77d024a01'
wheel='Assets/Neuralife/Wheelchair/'
design='Design/Wheelchair/E50/'
def git(repo,*args):
 return subprocess.check_output(['git','--no-optional-locks','-C',str(repo),*args])
def txt(repo,*args): return git(repo,*args).decode('utf8').strip()
def digest(data):return hashlib.sha256(data).hexdigest()
def norm(p,data):return data if p.endswith('.bytes') else data.replace(b'\r\n',b'\n')
def write(dest,data):
 dest.parent.mkdir(parents=True,exist_ok=True)
 with dest.open('xb')as stream:stream.write(data)
def main():
 assert __debug__ and txt(src,'branch','--show-current')=='feature/e50-sim-20261228'
 git(src,'merge-base','--is-ancestor',rev,'HEAD')
 head=txt(src,'rev-parse','HEAD')
 basefiles=set(txt(src,'ls-tree','-r','--name-only',base,'--',wheel,design).splitlines())
 files=set(txt(src,'diff','--name-only',base,rev,'--',wheel,design).splitlines())
 wip={wheel+x for x in ['Runtime/CupPadContact.cs','Runtime/E50Series.cs','Runtime/PhysicalCup.cs','Runtime/TrialRecorder.cs','Runtime/TrialReplay.cs','Runtime/WheelchairIndoor.cs','Tests/Play/IndoorTests.cs']}
 wip.update(wheel+x+'.cs'+ext for x in ['Runtime/E50Station','Tests/Editor/E50CalibrationTests','Tests/Play/E50ApproachTests','Tests/Play/E50BodyAuditTests','Tests/Play/E50InputModeTests','Tests/Play/E50ParkingTests','Tests/Play/E50StationTests']for ext in ['','.meta'])
 source={p:(src/p).read_bytes() for p in wip}
 before={p:(opt/p).read_bytes() for p in files|wip if (opt/p).is_file()}
 for p in sorted(files):
  source[p]=git(src,'cat-file','blob',rev+':'+p)
 for p in sorted(source):
  assert norm(p,source[p])==norm(p,(src/p).read_bytes()),p
  assert p.startswith((wheel,design)) and '..' not in p
  write(here/'source'/p,source[p])
  if p in basefiles:
   blob=git(src,'cat-file','blob',base+':'+p)
   write(here/'base'/p,blob)
   if p not in before or norm(p,before[p])!=blob:print('A DIVERGENCE',p)
   if p in before:write(here/'before'/p,before[p])
  elif p in before:print('A EXTRA',p)
 with (here/'sources.csv').open('x',encoding='utf8',newline='')as f:
  w=csv.writer(f);w.writerow(['path','origin','sha256','before'])
  for p in sorted(source):w.writerow([p,rev if p in files else 'local',digest(source[p]),digest(before[p]) if p in before else ''])
 write(here/'revisions.txt',f'captured={datetime.datetime.now().isoformat()}\nC_base={base}\nC_pin={rev}\nC_head_read={head}\nA_head={txt(opt,"rev-parse","HEAD")}\n'.encode('utf8'))
 print(len(files),len(wip),len(before))
if __name__=='__main__':main()
