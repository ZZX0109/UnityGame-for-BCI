"""Verify pinned B→A choices, publish a manifest without modifying any worktree."""
from pathlib import Path
# Use review's exact projections, without touching the staged patches.
p=Path(__file__).resolve().with_name('review.py')
code=p.read_text(encoding='utf8')
write="    (out/(name+'.patch')).write_bytes(''.join(body).encode())"
assert code.count(write)==1
exec(compile(code.replace(write,"    assert (out/(name+'.patch')).read_bytes()==''.join(body).encode(),name"),str(p),'exec'))
advice={
'DesktopHandCollision':'保留 A。B 的双键碰撞处理已在 A。',
'KeyboardSurfaceContact':'保留 A。双键分键判定已在 A。',
'R24KeyboardSurfacePlayModeTests':'保留 A。键盘回归用例已在 A。',
'Bench':'01，加入自由腕显式开关。',
'BenchView':'01，仅补搬运腕姿和指腹显示姿态。保留本机授权几何校验与加载，不引入另一加载器。',
'CarryPanel':'01，提供 73 mm 和回零以及切换重置。保留旧固定腕默认，显式开启自由腕时单列。',
'ContactOverlay':'01，接触标记使用与腕相同的姿态。',
'Transport':'01，托底松手后有限速地搜索 25° 内的避让腕姿。对七轴、非包握或已有偏航不启用。',
'WrapReturnTests':'01，新增自由腕 73、100 mm 条件。固定腕阻塞测试保留。',
'CarrySceneTests':'01，新增固定、自由、固定顺序复验。原单参数测试仍走固定腕。',
'BilateralTaskMenu':'03b 取 B f870c765 的副手脱离参考连续性，增加 A 代次、手别和来源隔离。B 今日窄柄修正只在 !ServingTray，A 默认宽盘路径不套用。',
'DeskRollingContact':'保留 A。ManualGraspDesk.GuardFallingRim 及 DeskCylinderRollingResistance 已处理，无需增加第二组件。',
'PhysicalGraspLabDriver':'保留 A。现有 ObserveGrasps 会进行被动接触与自由圆柱处理，不增加重复冲量。',
'InHandOperatorRuntime':'保留 A。翻骰和移笔原有回归已过，A 有最深指节与邻指约束。B 依赖另外一套 TrackBarrelSurface。',
'ElenaSkinContactSampler':'保留 A。ClosestPassiveCylinderPoint 已相同，保留原切菜撤手保护及凸面失败拒绝。',
'HoiGeometryTests':'保留 A。已有联合滚阻、边缘摩擦反例。B 的指间调节用例依赖未采用控制器。',
'HoiAdlInputTests':'保留 A 正式布局。B 的重录前置为 BeginClassicTask，当前 A 为 BeginTask。不能以旧杯代替。',
'HoiControlMovieTests':'保留原例和拒绝证据。B 改变同名重放输入，旧轨迹无双手同时意图，独立用 02 分析。',
'CURRENT':'B 专项验收说明，供对照，不计 A 版本通过。',
'HOURLY_PROGRESS':'B 时序和失败试验留在原处。',
'b_compare':'02，按 comparison_basis.json 明示不同测试条件。',
'b_pour':'02，按原始输入与任务行审计双手意图、连续性及液量。',
'test_b_pour':'02，补拒绝错帧、截断及原成绩不能证明双手同时意图等验证。'
}
assert len(advice)==len(paths)
with (out/'逐文件审查.csv').open('w',encoding='utf-8-sig',newline='') as f:
 w=csv.writer(f)
 w.writerow(['文件','A 对 B 最新','处理建议','A 4a197817 SHA256','B edfc1169 SHA256','B 0e32622a SHA256'])
 for fn in paths:
  k=Path(fn).stem
  relation='完全相同' if a[k]==b[k] else 'A 同路径缺失' if not a[k] else 'A 等于 B 旧版' if a[k]==old[k] else '差异需要逐段审查'
  w.writerow([fn,relation,advice[k],sha(a[k]),sha(old[k]),sha(b[k])])
def method(s,label):
 index=s.index(label)
 i=s.index('{',index); n=0
 for j in range(i,len(s)):
  if s[j]=='{':n+=1
  elif s[j]=='}':
   n-=1
   if n==0:return s[i:j+1]
 raise RuntimeError(label)
checks=[]
pg='Assets/VirtualHand/Experiments/PhysicalGrasp/'
for af,bf,label in [('BilateralTaskSuite','BilateralTaskSuite','void TickUnscrewLid()'),
 ('ElenaSkinContactSampler','ElenaSkinContactSampler','internal void ClosestPassiveCylinderPoint('),
 ('ManualGraspDesk','DeskRollingContact','void GuardFallingRim('),
 ('ManualGraspDesk','DeskRollingContact','static Vector3 SlidingImpulse('),
 ('ManualGraspDesk','DeskRollingContact','static float RollingDrag(')]:
 sa=method(text(A,BASE,cases.get(af,pg+af+'.cs')),label)
 sb=method(text(B,NEW,cases.get(bf,pg+bf+'.cs')),label)
 assert sa.replace('DeskCylinderRollingResistance.Apply(', 'Apply(')==sb,label
 checks.append(dict(A=af,B=bf,method=label,identical=sa==sb,shaA=sha(sa),shaB=sha(sb)))
with (out/'manifest.json').open('w',encoding='utf8') as f:
 json.dump(dict(candidate=A.name,source=B.name,sourceBase=OLD,sourceFinal=NEW,base=BASE,
   patches=modules,methodChecks=checks,revision='only the reviewed files, no full-worktree update'),f,indent=2)
print(len(paths),'reviewed,',len(checks),'matched method bodies,',len(modules),'verified patches')
