"""Run only once on the smoke-verified Opt candidate. Preserve previous local traces."""
from pathlib import Path
import subprocess, sys, hashlib, csv, xml.etree.ElementTree as ET
ev=Path(__file__).resolve().parent
opt=ev.parent/'Opt'
suite=ev/'playFinal5'
def read(p):return p.read_text(encoding='utf-8-sig').strip()
def git(*args):
 return subprocess.check_output(['git','-C',str(opt),*args]).decode('utf8').strip()
def digest(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def python(script,*args,verify=True):
 return subprocess.run([sys.executable,'-B','-X','utf8',str(ev/script),*args],cwd=ev.parent,check=verify)
def idle():
 assert not (opt/'Temp/UnityLockfile').exists()
 assert git('branch','--show-current')=='optimization/hands-unified-1228'
 assert git('rev-parse','HEAD')==sha and not git('diff','--name-only','--cached')
def protect():
 files={}
 for item in csv.DictReader((ev/'local-before-full.csv').open(encoding='utf-8-sig')):
  old=Path(item['Path'])
  rel=old.relative_to(ev/'local-before-full')
  assert digest(old)==item['Hash'].lower()==digest(opt/rel),rel
  files[rel.as_posix()]=item['Hash']
 assert len(files)==15
 for rel in git('diff','--name-only','-z','HEAD').split('\0'):
  if rel:assert rel in files,rel
 return files
if __name__=='__main__':
 assert not suite.exists()
 sha=read(ev/'win5/base.txt')
 assert read(ev/'win5/smoke-exit.txt')=='0' and sha in read(ev/'win5/smoke.log')
 assert read(ev/'editFinal4/base.txt')==sha and read(ev/'editFinal4/exit.txt')=='0'
 idle()
 files=protect()
 process=subprocess.run(['powershell.exe','-NoProfile','-ExecutionPolicy','Bypass','-File',str(ev/'verify.ps1'),'playFinal5','PlayMode'],cwd=ev.parent)
 idle()
 assert read(suite/'base.txt')==sha
 assert int(read(suite/'exit.txt'))==process.returncode
 xml=ET.parse(suite/'tests.xml').getroot()
 assert len(list(xml.iter('test-case')))==int(xml.attrib['total'])
 assert '-testFilter' not in read(suite/'args.txt')
 python('archive_play.py','playFinal5')
 assert protect()==files
 python('Compare/native.py','playFinal5')
 python('Compare/adl_steps.py','playFinal5')
 python('Compare/check_index.py','playFinal5',verify=False)
 python('Compare/compare.py',str(ev/'playFull'),str(suite),'两次统一候选全量')
 python('report.py')
 print('Finished',sha,'Unity exit',process.returncode,'local trace inputs preserved')
 sys.exit(process.returncode)
