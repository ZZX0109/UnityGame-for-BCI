import csv,xml.etree.ElementTree as ET,sys,hashlib,re
from pathlib import Path
ev=Path(__file__).resolve().parent
def load(p):
 with p.open(encoding="utf-8-sig",newline="") as f:return list(csv.reader(f))
def save(name,rows):
 assert all(len(row)==len(rows[0])for row in rows)
 with (ev/name).open('w',encoding='utf-8-sig',newline='') as f:csv.writer(f).writerows(rows)
def line(p):
 return p.read_text(encoding="utf-8-sig").strip() if p.exists() else ''
def xml(folder):
 p=ev/folder/'tests.xml'
 if not p.is_file():return {}
 cases=list(ET.parse(p).iter('test-case'))
 assert len(cases)==len(set(c.get("fullname") for c in cases)),f"ambiguous test: {p}"
 return {c.get('fullname'):c for c in cases}
rows=[['对照类型','基线','候选','全名含参数','结果分类','基线原结果','候选原结果','基线种子','候选种子','基线耗时秒','候选耗时秒','失败或跳过首因','候选代码起点','未提交清单','XML']]
done=set()
for left,right in [('baselinePour','dual2'),('dual2','dual3'),('linked1','linked2'),('linked2','linked3'),('linked3','linked4'),('baseline12','repeat12'),('baseline12','playFull'),('games1','playFull'),('linked4','playFull'),('station1','playFull'),('','index1'),('','games1'),('','station1'),('','chair1'),('','preWin2'),('','editFull'),('','wrist1'),('wrist1','wrist2'),('wrist2','wrist3'),('editFull','editFull2'),('','editFull2'),('','bench1'),('','playFull'),('repeat12','playFull'),('','shapeBase'),('shapeBase','shapeFirst'),('shapeFirst','shapeSecond'),('','shapeSecond'),('','editFirst'),('editFirst','editSecond'),('','cookTest'),('repeat12','new12'),('','trayA'),('trayA','trayB'),('trayB','trayC'),('','postCut'),('editSecond','editThird'),('shapeSecond','shapeThird'),('shapeThird','postCut'),('postCut','cutFourth'),('shapeThird','cutFourth'),('shapeThird','tallPair'),('','tallPair'),('new12','new12B'),('','cutFourth'),('','approach1'),('approach1','approach2'),('editThird','editStation4'),('linked4','station4'),('','station4'),('new12B','review12'),('','approach2'),('approach2','approach3'),('','approach3'),('','station5'),('editFull2','editFinal4'),('playFull','playFinal5'),('','freeCheck'),('freeCheck','yawCheck'),('yawCheck','planeCheck'),('approach3','planeCheck'),('editStation4','editPlane'),('','planeCheck'),('planeCheck','plane2'),('plane2','tilt'),('','poseSurvey'),('','grip7'),('tilt','grip7'),('','fold'),('','cutStable'),('review12','boxesRepeat'),('','tips'),('','short9'),('','seat10'),('','adhoc'),('','finalCut'),('seat10','cutStable'),('editPlane','editSecondary'),('cutStable','secondary'),('','secondary'),('','final12'),('review12','final12'),('','repeatFinal12'),('','adlFinal4'),('cutStable','adlFinal4'),('playFull','adlFinal4'),('secondary','support13'),('support13','boxesRepeat'),('support13','adlFinal4'),('','support13'),('','boxesRepeat'),('boxesRepeat','box14a'),('box14a','box14b'),('','box14a'),('','box14b'),('','cupReset4'),('final12','repeatFinal12'),('editSecondary','editSides'),('box14b','box15'),('repeatFinal12','sides12'),('','box15'),('','sides12'),('adlFinal4','sliceRest'),('','sliceRest'),('','sliceRest2'),('sliceRest','sliceRest2'),('sliceRest2','sliceFaces'),('sliceFaces','sliceSpin'),('sliceSpin','cutConfirm'),('sliceRest','cutConfirm'),('','cutConfirm'),('sliceSpin','sliceRoll'),('sliceRoll','cutConfirm'),('','sliceRoll'),('sliceRoll','sliceStack'),('sliceStack','sliceSolve'),('sliceSolve','cutConfirm'),('sliceRoll','slicePlank'),('slicePlank','cutConfirm'),('playFull','practiceBase'),('practiceBase','practiceCheck'),('','practiceCheck'),('','sliceSolve'),('','editFinal4'),('','playFinal5'),('','armCheck2'),('','armJoint'),('armCheck2','armJoint'),('armJoint','armJointR2'),('armJointR2','armJointFinal'),('','armJointFinal'),('','armReplay'),
        ('','sliceChord'),('','convexOriginBase'),('','convexOriginFix'),
        ('convexOriginBase','convexOriginFix'),('','convexPlay'),('sliceChord','convexPlay'),
        ('','convexTwelve'),('sides12','convexTwelve'),
        ('','wristApproachBase'),('','wristApproachRefine'),('wristApproachBase','wristApproachRefine')]:
 b=xml(right)
 if not b:continue
 a=xml(left) if left else {}
 for name in sorted(a.keys()|b.keys()):
  x=a.get(name,{});y=b.get(name,{})
  r=x.get('result','');s=y.get('result','')
  if not s:label='未运行'
  elif s=='Failed':label='仍失败' if r=='Failed' else '新增失败' if r=='Passed' else '失败·无同名已通过基线'
  elif s=='Passed':label='恢复' if r=='Failed' else '保持通过' if r=='Passed' else '通过·无同名基线'
  else:label=s
  err=(y.findtext('failure/message') or y.findtext('reason/message') or '').strip()[:520] if s else ''
  rows.append(['同批清单对照' if left else '单批原始结果',left,right,name,label,r,s,x.get('seed',''),y.get('seed',''),x.get('duration',''),y.get('duration',''),err,line(ev/right/'base.txt'),right+'/status.txt',right+'/tests.xml'])
save('回归对比.csv',rows)
data=load(ev/'PicoReview'/'构建清单.csv')
for build in [ev/'armWin',*sorted(ev.glob('win*'))]:
 if not (build/'base.txt').exists():continue
 exe=build/'Windows'/'Neuralife.exe'
 sha=line(build/'base.txt')
 scene=re.search(r'\[UnifiedBuild\] \w+ (\d+) scenes',line(build/'unity.log'))
 ok=exe.is_file() and line(build/'exit.txt')=='0'
 smoke=line(build/'smoke-exit.txt')
 title='armWin 仅核验 RH5 与七轴臂增量' if build.name=='armWin' else build.name+' 统一桌面候选'
 data.insert(1,['A 四模块','Win64',title,str(exe),'不适用','1.0+'+sha,'',sha,build.name+'/status.txt、tracked.patch'+('、armCheck2/tracked.patch' if build.name=='armWin' else '、local-before-full.csv'),scene[1]+' 个场景' if scene else '待核对','成功' if ok else '未通过或未结束','免安装','启动检查通过' if smoke=='0' and ' errors=0' in line(build/'smoke.log') else '失败' if smoke else '待验证','待测',hashlib.sha256(exe.read_bytes()).hexdigest() if ok else '',build.name+'/unity.log、smoke.log'])
save('构建清单.csv',data)
print(len(rows)-1,'result rows,',len(data)-1,'build rows')
