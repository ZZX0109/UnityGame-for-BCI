from pathlib import Path
import csv, re, hashlib
from urllib.parse import unquote
root=Path(__file__).resolve().parent
def read(p):return p.read_text(encoding='utf-8-sig')
def rows(p):
 with p.open(encoding='utf-8-sig',newline='') as stream:
  allrows=list(csv.reader(stream))
 assert all(len(x)==len(allrows[0]) for x in allrows),p
 return allrows
build='win5'
app=root/build/'Windows/Neuralife.exe'
sha=read(root/build/'base.txt').strip()
assert len(sha)==40 and sha in read(root/'启动与验收.md')
for p in [root/'启动与验收.md',root/'回归核查.md',root/'未合入与回退.md',root/'PicoReview/PICO首轮.md',root/'桌面首轮操作卡.html',root/'联调演示-station4.html']:
 s=read(p)
 links=re.findall(r'\]\(([^)]+)\)',s) if p.suffix=='.md' else re.findall(r'(?:href|src)="([^"]+)"',s)
 missing=[v for v in links if not v.startswith(('http:','https:','#','data:')) and not (p.parent/unquote(v.split('#')[0])).exists()]
 print(p.name,len(links),'links',len(missing),'broken',missing[:10])
 assert not missing
builds=rows(root/'构建清单.csv')
checks=rows(root/'回归对比.csv')
cards=rows(root/'人工测试卡.csv')
entries=rows(root.parent/'Neuralife_ManualQA/功能入口.csv')
assert len(cards)==24
assert sum(r[-1]=='待测' for r in cards[1:])==21
assert {r[0]:r[-1] for r in cards[1:] if r[-1]!='待测'}=={'P32':'BLOCKED 待确认来源','PG':'BLOCKED 缺独立 APK'}
assert any(str(app) in r and sha in r and hashlib.sha256(app.read_bytes()).hexdigest() in r for r in builds)
assert len([r for r in entries if sha in r and app.as_posix() in r])==11
assert all(sha in read(p) for p in [root.parent/'Neuralife_ManualQA/人工测试索引.md',root.parent/'Neuralife-Handoff-1229/A-CURRENT.md'])
print('builds',len(builds)-1,'checks',len(checks)-1,'cards',len(cards)-1,'sha',sha)
