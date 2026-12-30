from pathlib import Path
import csv
here=Path(__file__).resolve().parent
def load(name):
 with (here/'PicoReview'/name).open(encoding="utf-8-sig",newline="") as f:return list(csv.reader(f))
def save(name,rows):
 assert all(len(r)==len(rows[0]) for r in rows)
 with (here/name).open("w",encoding="utf-8-sig",newline="") as f:csv.writer(f).writerows(rows)
qa="人工测试卡.csv"
cards=load(qa)
data="""U01|0–2 分|桌面模拟 → 双臂与手指|桌面模拟|先回中立，左右手依次开合，单指屈伸，再双向转腕|掌面无明显穿入，手侧、转向正确，其他手指不跟着动|握拳时单独收拇指，观察食指和掌面|复位中立|Unity Console 及手测记录.csv
U02|2–4 分|桌面抓握 → 手动 自由持杯|手动腕位和手指|F10 开记录，检查当前手抓握开关，合指提起放下，张开并取消抓握，再按 F10|抬起有真实接触，释放后落稳，无弹飞或二次绑定|隔空合指和提前松手均不能算成功|复位桌面，停播返回再进|persistentDataPath/HOI/时间目录/events.ndjson、index.ndjson
U03|4–6 分|桌面抓握 → 06 蓝球交接，选左右两向|手动双手|给手托球，接手合指形成稳定支撑，再松给手，接手放稳|只交接一次且只有一个拥有者|给手先松，不能补记一次交接|复位桌面，换反向|F10 开关记录，同 U02
U04|6–8 分|桌面抓握 → 11 双手倒奶|手动，另测预设回放|手动分别点立掌、绕外侧、靠近、围指、对掌，每步等手停稳。接触杯壶后分别勾选抓握，提壶倾倒，回正落稳再取消并张开。F11 留证。无辅助另测|双侧无意外掉权，稳定入杯，手不穿壶壁|让另一手挡住壶口，不应继续正常计量|停止回放并复位桌面|同 U02，加 captures
U05|8–9 分|桌面抓握 → 15 端托盘|手动|接触两把手，勾选左手抓握和右手抓握，端起落稳后取消并张开|双手支撑与落稳状态相符|撤去单侧支撑不能计成双手完成|复位桌面|同 U02
U06|9–11 分|外骨骼与遥操作 → EX03 → EX06 → EX07|本机桌面仿真与已核验回放|EX03 标定后操作并结束记录重算，EX06 载入同一记录，EX07 在两路有效的离桌帧暂停，选失去动力，注入独立副本|复算核对输入摘要，副本零新请求且不计完成，原始对照可恢复|首帧、原始摘要不匹配或已发生故障时拒绝，失焦后无旧指令|恢复原始对照，停止后 F5|persistentDataPath/NeuralifeDual/B、Unity Console
U07|11–13 分|桌面模拟 → 鹅湾经典，随后早餐订单|独立鼠标练习|点选三个同类目标，再进早餐，按住蓝盒向右推开，按住杯子等抬起再移至杯垫松开|放稳后计一次，重开无残留|蓝盒未开或提前松手不能得分|R 重开早餐，Windows F1 返回|persistentDataPath/GooseBreakfast、Unity Console
U08|13–15 分|桌面模拟 → E50 轮椅预览，再选 Orbit 对照|桌面鼠标|核对车型，握住回中杆后轻推，松手制动，空格驻车|两车型分别显示预览与对照，停车锁定|未到桌旁按 B、K、L 均应拒绝|Windows F1 或停止 Play|persistentDataPath/Wheelchair
L01|另测正常局|E50 预览 → 过门右转 → 靠桌松杆驻车 → 显示 DOCKED 后按 K|桌面鼠标练习|向右推开蓝盒，按住杯子至抬起，在圆垫松开。放稳后回中重握再倒车。另测 B 单杯和 L 先杯后吐司，第一件完成时仍须锁车|停车期间车体不漂，订单结束一次，重握前无驾驶权限|未停稳、手未空或等待落稳时尝试行车均不生效|Esc 中止，重新停稳再按 K|Wheelchair/会话/station-index.ndjson 与 GooseBreakfast 同 runId
L02|另测故障局|与 L01 相同|桌面鼠标练习|提杯途中切走焦点再回来|当前订单中止，计分为零，驾驶仍锁定|旧输入和重复松手均不能补分|重新停稳再进，核对新代次|同 L01
U09|专项|桌面抓握 → 12 切土豆、13 拧瓶盖|先手动，再独立播放预设|12 左手稳住土豆左端，右手持圆柄切三片。13 左手扶瓶，右手逆时针转三圈上提 40 mm。逐手取消抓握并张开，侧视复查。另测桌面切片练习的方形工具|松手后无穿模、弹飞或无故再抓。正式任务恢复圆柄，练习不计入正式成绩|中途停播，检查无旧指令续发|每项分别停止并复位|F10，F11，同 U02"""
rows=[]
for line in data.splitlines():
 a,b,*rest=line.split('|')
 rows.append([a,"Unity / Windows",b,*rest,"待测"])
save(qa,[cards[0],*rows,*cards[1:]])
print("cards",len(rows),len(cards)-1)
