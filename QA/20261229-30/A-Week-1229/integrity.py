"""Independent integrity check of a local rehearsal directory."""
from pathlib import Path
import sys,csv,json,hashlib,subprocess,re
r=Path(__file__).resolve().parent
b=r/sys.argv[1]
def sha(p):
 h=hashlib.sha256()
 with p.open('rb') as f:
  for chunk in iter(lambda:f.read(1<<20),b''):h.update(chunk)
 return h.hexdigest()
def load(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def read(p):return p.read_text(encoding='utf-8-sig').strip()
def rows(p):
 with p.open(encoding='utf-8-sig',newline='') as h:return list(csv.reader(h))[1:]
rev=read(b/'base.txt')
assert re.fullmatch(r'[0-9a-f]{40}',rev)
data=rows(b/'Windows文件.csv')
assert len(data)==len(set(x[0] for x in data)) and len(data)>0
actual=set(x.relative_to(b).as_posix() for x in (b/'Windows').rglob('*') if x.is_file())
assert actual==set(x[0] for x in data),actual.symmetric_difference(set(x[0] for x in data))
for name,size,digest in data:
 p=b/name
 assert p.stat().st_size==int(size) and sha(p)==digest,name
assert (b/'tracked.patch').stat().st_size==0
assert (r/('pre'+b.name)/'tracked.patch').stat().st_size==0
print('files',len(data),'index',sha(b/'Windows文件.csv'))
if '--check-only' in sys.argv:sys.exit(0)
entry=load(b/'entry.json')
shortcut=load(b/'shortcut.json')
assert entry['build']==shortcut['SHA']==rev and entry['errors']==0 and len(entry['entries'])==7
assert Path(shortcut['Target'])==(b/'Windows/Neuralife.exe') and Path(shortcut['Folder'])==b/'Windows'
assert Path(shortcut['Shortcut']).is_file() and shortcut['Manifest'].lower()==sha(b/'Windows文件.csv')
assert shortcut['Arguments']=='-screen-fullscreen 0 -screen-width 1440 -screen-height 900'
assert entry['entries']['EX05']['level']=='manual_planned_seven_axes'
outcomes=rows(b/'录像核对.csv')
assert len(outcomes)==len(rows(b/'recordings.csv')) and set(x[0] for x in outcomes)==set(x[0] for x in rows(b/'recordings.csv'))
for name,revision,result,*rest in outcomes:
 assert revision==rev
 if result=='通过':assert sha(b/name/(name+'.mp4'))==rest[-1]
print('verified shortcut, smoke and',len(outcomes),'attempts')
if '--final' in sys.argv:
 import xml.etree.ElementTree as ET
 for mode in ['Edit','Play']:
  p=r/(mode.lower()+b.name[3:])
  args=read(p/'args.txt')
  assert mode+'Mode' in args and '-testFilter' not in args
  assert read(p/'base.txt')==rev and (p/'tracked.patch').stat().st_size==0
  xml=ET.parse(p/'tests.xml').getroot()
  assert len(list(xml.iter('test-case')))==int(xml.get('total'))
  assert int(read(p/'exit.txt'))==(2 if int(xml.get('failed')) else 0)
  print(mode,xml.get('passed'),xml.get('failed'),xml.get('skipped'))
print('SHA',rev)
