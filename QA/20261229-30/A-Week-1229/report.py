"""Summarize actual Unity processes for a single frozen build, no best-of aggregation."""
from pathlib import Path
import csv,hashlib,sys,json,xml.etree.ElementTree as ET,re,collections
r=Path(__file__).resolve().parent
def read(p):return p.read_text(encoding="utf-8-sig",errors="replace").strip()
def digest(p):
 h=hashlib.sha256()
 with p.open('rb') as f:
  for b in iter(lambda:f.read(1024*1024),b''): h.update(b)
 return h.hexdigest()
def save(path,rows):
 with path.open("w",encoding="utf-8-sig",newline="") as f:
  csv.writer(f).writerows(rows)
def inspect(batch):
 casefile=batch/'tests.xml'
 root=ET.parse(casefile).getroot()
 cases={c.get('fullname'):c for c in root.iter('test-case')}
 assert len(cases)==int(root.get('total')),(batch,len(cases),root.get('total'))
 results=collections.Counter(c.get('result') for c in cases.values())
 assert len(cases)>0 and results['Passed']==int(root.get('passed')) and results['Failed']==int(root.get('failed'))
 return root,cases
def summary(build):
 sha=read(build/'base.txt')
 assert len(sha)==40 and read(build/'exit.txt')=='0'
 assert f"[UnifiedBuild] {sha} 34 scenes" in read(build/'unity.log')
 entries=[]
 rows=[['批次','提交','产品差异字节','退出','通过','失败','跳过','总数','耗时秒','XML SHA256','筛选','日志异常行数']]
 detail=[['批次','提交','测试全名','种子','结果','耗时秒','首个断言或跳过原因','现场原文件']]
 for b in sorted([x for x in r.iterdir() if (x/'tests.xml').exists() and (x/'exit.txt').exists()],key=lambda d:(d/'tests.xml').stat().st_mtime):
  root,cases=inspect(b)
  src=read(b/'base.txt')
  args=read(b/'args.txt').splitlines()
  filter=args[args.index('-testFilter')+1] if '-testFilter' in args else '全量'
  diff=(b/'tracked.patch').stat().st_size
  log=read(b/'unity.log')
  issues=re.findall(r'^(?:\S*Exception:|Error:|Assertion failed|.*error CS\d{4}:|Fatal error|Crash!!!|Couldn.t create a Convex Mesh).*$',log,re.M)
  (b/'console-check.txt').write_text('\n'.join(issues),encoding='utf8')
  rows.append([b.name,src,diff,read(b/'exit.txt'),*[root.get(k) for k in ['passed','failed','skipped','total','duration']],digest(b/'tests.xml'),filter,len(issues)])
  for name,c in cases.items():
   reason=' '.join((c.findtext('failure/message') or c.findtext('reason/message') or '').strip().split())[:360]
   detail.append([b.name,src,name,c.get('seed'),c.get('result'),c.get('duration'),reason,b.name+'/tests.xml'])
  if src==sha and not diff:entries.append(b.name)
 save(r/'批次核对.csv',rows)
 save(r/'回归明细.csv',detail)
 manifest=build/'Windows文件.csv'
 if not manifest.exists():
  files=[['相对路径','字节数','SHA256']]
  for p in sorted((build/'Windows').rglob('*')):
   if p.is_file():files.append([p.relative_to(build).as_posix(),p.stat().st_size,digest(p)])
  save(manifest,files)
 print(sha, entries, 'files_sha256', digest(manifest))
 for row in rows[1:]:print(row[0],row[3:8],row[-1])
if __name__=='__main__':summary(r/sys.argv[1])
