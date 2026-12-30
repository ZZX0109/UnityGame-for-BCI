from pathlib import Path
import csv,json,hashlib,re
y=Path(__file__).resolve().parent
p=y.parent
root=p.parent
qa=root/'Neuralife_ManualQA'
pack=p/'Pack/Candidate8'
expected='df67beeeb68dedf63f0adcae677686088d35defc'
def read(f):
 with f.open(encoding='utf-8-sig',newline='') as stream:return list(csv.reader(stream))
def digest(f):
 h=hashlib.sha256()
 with f.open('rb')as stream:
  for chunk in iter(lambda:stream.read(1<<20),b''):h.update(chunk)
 return h.hexdigest()
def load(f):return json.loads(f.read_text(encoding='utf-8-sig'))
m=load(pack/'manifest.json')
assert m['source_revision']==expected and digest(pack/'Neuralife-ADL5.apk')==m['sha256']
for name,key in [('APK',m['sha256']),('工作树',expected),('核验',digest(pack/'manifest.json')),('同步',expected),('功能入口','P0-GRIP-1229-V8')]:
 table=read(qa/(name+'.csv'))
 subset=[row for row in table if any(key in x for x in row)]
 assert subset and all(len(x)==len(table[0])for x in subset),(name,len(subset))
 print(name,len(subset),len(table[0]))
for card in [y/'松手实机待测.csv',y/'掌面实机待测.csv']:
 data=read(card);columns=data[0];rows=data[1:]
 assert len(columns)==91 and len(rows)==276 and all(len(x)==len(columns)for x in rows)
 assert len(set(x[0]for x in rows))==len(rows)
 assert all(x[0].startswith('ADL5V8') and '1.0.8 (9)' in x[7] and 'dailyFirmVessels=false' in x[7] for x in rows)
 assert all(not v for row in rows for v in row[13:])
 for row in rows:
  enabled=row[12]=='B'
  assert ('dailyPreserveReleasePose=true' in row[7])==(enabled and card.name.startswith('松手'))
  assert ('dailyProtectVesselPalm=true' in row[7])==(enabled and card.name.startswith('掌面'))
 print(card.name,len(rows))
doc=y/'交付与复核.md'
for f in (doc,qa/'人工测试索引.md',p/'交付与验收.md'):
 text=f.read_text(encoding='utf-8-sig')
 if f==doc:assert m['sha256'] in text and expected in text
 elif f.parent==qa:
  text=text.split('### P0-GRIP-1229-V8')[1].split('### P0-GRIP-1229-V7')[0]
  assert m['sha256'] in text and expected in text
 else:text=text.split('\n')[0]
 assert '1.0.8 (9)' in text and 'PICO 未复测' in text
 for url in re.findall(r'\]\(([^)]+)\)',text):assert (f.parent/url).is_file(),url
refs=set([pack/'manifest.json',pack/'source.json',pack/'Neuralife-ADL5.apk',doc,y/'指尖对照.html',*y.glob('*.csv'),*y.glob('*.py'),*y.glob('*.ps1'),*y.glob('*.txt')])
for name in ('edge8Prod3','edge8Prod10','guard8Prod3','guard8Prod10','retire8Prod3','visualV8','editV8Sync','band8Pair','editV8','tip8Stage','roll8Ten','roll8Stage','finite8Stage'):
 folder=p/name
 refs.update(folder/f for f in ('tests.xml','base.txt','tracked.patch','exit.txt'))
 refs.update(folder.glob('*.csv'))
for url in re.findall('src="([^"]+)"',(y/'指尖对照.html').read_text(encoding='utf8')):refs.add((y/url).resolve())
assert all(f.exists()for f in refs)
items=''.join(digest(f)+'  '+f.relative_to(p).as_posix()+'\n'for f in sorted(refs))
dest=y/'复核摘要.sha256'
if dest.is_file():assert dest.read_text(encoding='utf8')==items
else:dest.write_text(items,encoding='utf8',newline='\n')
print('evidence',len(refs),digest(dest))