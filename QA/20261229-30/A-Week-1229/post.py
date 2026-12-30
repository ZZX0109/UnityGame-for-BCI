"""Index the frozen A3 XML and logs once; never replace a failure with a rerun."""
from pathlib import Path
import sys,subprocess as sp,xml.etree.ElementTree as ET,csv,json,hashlib
w=Path(__file__).resolve().parent
p=w/'playA3'
e=w.parent/'A-Verify-1229-1008'
assert (p/'exit.txt').exists() and (p/'tests.xml').exists()
assert (p/'base.txt').read_bytes()==(w/'WinA3/base.txt').read_bytes()
assert not (p/'tracked.patch').stat().st_size and '-testFilter' not in (p/'args.txt').read_text(encoding='utf-8-sig')
dest=p/'audit'
dest.mkdir()
cmds=[
 ('native','Compare/native.py','playA3'),
 ('summary','report.py','WinA3'),
 ('comparison','Compare/compare.py',e/'playFinal5',p,'周演示运行对比'),
 ('exchange',w.parent/'A-Sim-1229/Tools/Integration/verify_exchange.py',p/'pinch'),
 ('chord','Compare/convex_witness.py','playA3'),
 ('contact','Compare/hold_windows.py','playA3'),
 ('first','Compare/hoi_first.py','playA3'),
 ('adl','Compare/adl_steps.py','playA3'),
 ('release','Compare/release_matrix.py','../A-Verify-1229-1008/playFinal5','playA3'),
 ('audit','BReview/frozen_hand.py','playA3','--build','WinA3','--edit','editA3'),
 ('integrity','integrity.py','WinA3','--final')]
runs={}
for key,cmd,*args in cmds:
 r=sp.run([sys.executable,'-B','-X','utf8',w/cmd,*args],cwd=w,stdout=sp.PIPE,stderr=sp.STDOUT)
 (dest/(key+'.txt')).write_bytes(r.stdout)
 runs[key]=r.returncode
 print(key,r.returncode,r.stdout.decode('utf8','replace')[:175 if r.returncode==0 else 650])
(dest/'checks.json').write_text(json.dumps(runs,indent=2))
for batch in ['editA3','playA3']:
 xml=ET.parse(w/batch/'tests.xml')
 groups={}
 for n in xml.iter('test-case'):
  full=n.get('fullname')
  if not any(x in full for x in ('BreakfastPermissionTests.','IndoorTests.LinkedBreakfast','HoiGeometryTests.','HoiDeskPlayTests.','KitchenHullCheck.','AdlPresetChecks.','BPracticeTests.','TrayRelease','InvalidSurfaceStopsWrist','FixedAndFreeWristSameLanding')):continue
  group=n.get('classname',full.rsplit('.',1)[0]).split('.')[-1]
  count=groups.setdefault(group,dict(Passed=0,Failed=0,Skipped=0,Inconclusive=0))
  count[n.get('result')]+=1
 print(batch,groups)
 (dest/(batch+'-groups.json')).write_text(json.dumps(groups,indent=2))
sys.exit(2 if any(runs.values()) else 0)
