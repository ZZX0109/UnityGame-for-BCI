"""Promote an explicitly selected local engineering candidate after Unity and Player checks."""
from pathlib import Path
import sys, csv, shutil, subprocess, re, hashlib, xml.etree.ElementTree as ET
base=Path(__file__).resolve().parent
ws=base.parent
build=base/sys.argv[1]
assert build.name=='win5' and build.parent==base
read=lambda p:p.read_text(encoding='utf-8-sig').strip()
sha=read(build/'base.txt')
old=read(base/'win3/base.txt')
def git(*args):return subprocess.check_output(['git','-C',str(ws/'Opt'),*args]).decode('utf8').strip()
assert git('branch','--show-current')=='optimization/hands-unified-1228'
assert git('rev-parse','HEAD')==sha and re.fullmatch(r'[a-f0-9]{40}',sha)
assert read(build/'smoke-exit.txt')=='0'
assert (build/'Windows/Neuralife.exe').is_file()
log=read(build/'smoke.log')
assert sha in log and '[Unified] smoke scenes=34 errors=0' in log
for step in (base/'editFinal4',base/'preWin5',build):
 assert read(step/'base.txt')==sha and read(step/'exit.txt')=='0' and (step/'tracked.patch').stat().st_size==0
assert ET.parse(base/'editFinal4/tests.xml').getroot().get('failed')=='0'
csvfile=ws/'Neuralife_ManualQA/功能入口.csv'
qa=read(csvfile).splitlines()
prior=read(base/'win3/qa-before-rollforward.csv').splitlines()
assert len(prior)==11 and all(qa.count(line)==1 for line in prior)
assert len(list(csv.reader(qa))[0])==15
previous=base/'win3/交接快照'
previous.mkdir(exist_ok=True)
files=['cards.py','publishNext.py','启动与验收.md','人工测试卡.csv','构建清单.csv','回归对比.csv','未合入与回退.md','回归核查.md']
for source in [base/f for f in files]+[csvfile,ws/'Neuralife_ManualQA/人工测试索引.md',ws/'Neuralife-Handoff-1229/A-CURRENT.md']:
 target=previous/source.name
 if not target.exists():shutil.copyfile(source,target)
 assert target.read_bytes()==source.read_bytes(),source
for f in ('cards.py','publishNext.py'):
 shutil.copyfile(base/'Pending'/('four-'+f),base/f)
doc=read(base/'Pending/four-启动与验收.md')
intro,rest=doc.split('| 要测的内容',1)
assert '| 要测的内容' not in intro
intro=intro.replace('win3/','win5/').replace(old,sha).replace(old[:8],sha[:8])
assert sha in intro and 'win5/Windows' in intro
status=read(base/'Pending/four-results.md')
rest=rest.replace('## 软件证据与限制','## 软件证据与限制\n\n'+status)
rest=rest.replace('B [离线](B-all2.txt) 75/75。','B 旧版 [离线](B-all2.txt) 75/75，本版 [离线](B602-local.txt) 89/89。')
(base/'启动与验收.md').write_text(intro+'| 要测的内容'+rest+'\n',encoding='utf8')
def run(*args):subprocess.run([sys.executable,'-B','-X','utf8',*args],cwd=base,check=True)
run('cards.py')
run('quickcard.py',build.name)
run('report.py')
run('publishNext.py',build.name)
print(sha,'local handoff written')
